using System;
using System.Collections.Generic;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(SessionServerHandshakeSystem))]
    [UpdateAfter(typeof(SessionCleanupSystem))]
    [UpdateBefore(typeof(EndSimulationEntityCommandBufferSystem))]
    public partial class CombatServerSystem : SystemBase
    {
        private EntityQuery prefab, sessions, networkTime, joined, players, status, collection;
        private DotsCombatWorld combat;
        private readonly CombatNetworkClock clock = new CombatNetworkClock();
        private readonly List<Entity> ghosts = new List<Entity>();
        private readonly Dictionary<int, CombatPlayerConnection> owners = new Dictionary<int, CombatPlayerConnection>();
        private readonly Dictionary<int, CombatInputBuffer> inputs = new Dictionary<int, CombatInputBuffer>();
        private readonly List<CombatCommand> commands = new List<CombatCommand>(32);
        private int acceptedInputs, rejectedInputs;

        protected override void OnCreate()
        {
            prefab = GetEntityQuery(typeof(CombatGhostPrefab));
            sessions = GetEntityQuery(typeof(SessionStatus));
            networkTime = GetEntityQuery(typeof(NetworkTime));
            status = GetEntityQuery(typeof(CombatServerStatus));
            collection = GetEntityQuery(typeof(GhostCollection));
            players = GetEntityQuery(typeof(CombatPlayerConnection));
            joined = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SessionConnection>(), ComponentType.ReadOnly<NetworkId>(),
                    ComponentType.ReadOnly<NetworkStreamConnection>(), ComponentType.ReadOnly<NetworkStreamInGame>() },
                None = new[] { ComponentType.ReadOnly<CombatPlayerConnection>(),
                    ComponentType.ReadOnly<NetworkStreamRequestDisconnect>(), ComponentType.ReadOnly<SessionJoinRejected>() }
            });
            RequireForUpdate(prefab);
            RequireForUpdate(sessions);
            RequireForUpdate(networkTime);
            RequireForUpdate(status);
        }

        protected override void OnUpdate()
        {
            var time = networkTime.GetSingleton<NetworkTime>();
            if (!time.ServerTick.IsValid) return;
            int steps = clock.Advance(time.ServerTick, time.SimulationStepBatchSize);
            if (steps == 0) return;
            if (combat == null)
            {
                combat = new DotsCombatWorld(64);
                for (int index = 0; index < 9; index++)
                    combat.SpawnActor(index == 8 ? ActorKind.Elite : ActorKind.Enemy,
                        new float2(56 + index * 2, 74));
            }
            ReconcilePlayers();
            BeginEventBatch(time.ServerTick);
            ReceiveInputs();
            ReceiveEventAcks();
            for (int step = 0; step < steps; step++)
            {
                commands.Clear();
                var inputTick = time.ServerTick;
                inputTick.Subtract((uint)(steps - step - 1));
                foreach (var actor in combat.Actors)
                    if (!actor.Retired && inputs.TryGetValue(actor.Id, out var input))
                    {
                        if (TryConsumeTickInput(actor, inputTick, combat.Tick + 1, out var command)) commands.Add(command);
                        else if (!tickInputs.ContainsKey(actor.Id)) commands.Add(input.Consume(actor, combat.Tick + 1));
                    }
                combat.Step(combat.Tick + 1, commands);
                CaptureEvents();
            }
            Publish(time.ServerTick);
            EntityManager.SetComponentData(status.GetSingletonEntity(), new CombatServerStatus
            {
                Tick = combat.Tick, ActivePlayers = owners.Count, AllocatedSlots = combat.ActorCount,
                GhostCount = CountGhosts(), AcceptedInputs = acceptedInputs, RejectedInputs = rejectedInputs,
                SentEvents = sentEvents, AcknowledgedEvents = acknowledgedEvents,
                PendingEvents = PendingEventCount(), EventDisconnects = eventDisconnects
            });
            RouteEvents();
        }

        private bool Connected(Entity entity)
            => EntityManager.HasComponent<NetworkId>(entity)
                && EntityManager.HasComponent<NetworkStreamConnection>(entity)
                && EntityManager.HasComponent<NetworkStreamInGame>(entity)
                && EntityManager.HasComponent<SessionConnection>(entity)
                && !EntityManager.HasComponent<NetworkStreamRequestDisconnect>(entity)
                && !EntityManager.HasComponent<SessionJoinRejected>(entity);

        private void ReconcilePlayers()
        {
            using (var current = players.ToEntityArray(Allocator.Temp))
                foreach (var connection in current)
                {
                    var owner = EntityManager.GetComponentData<CombatPlayerConnection>(connection);
                    var actor = combat.GetActor(owner.ActorId);
                    bool valid = Connected(connection)
                        && EntityManager.GetComponentData<SessionConnection>(connection).ConnectionEpoch == owner.Epoch
                        && EntityManager.GetComponentData<NetworkId>(connection).Value == owner.NetworkId;
                    if (!valid)
                    {
                        combat.RetireActor(actor.Id, actor.Generation);
                        owners.Remove(actor.Id);
                        inputs.Remove(actor.Id);
                        tickInputs.Remove(actor.Id);
                        rpcPlayers.Remove(actor.Id);
                        eventStreams.Remove(connection);
                        EntityManager.RemoveComponent<CombatPlayerConnection>(connection);
                        continue;
                    }
                    owner.Generation = actor.Generation;
                    owners[actor.Id] = owner;
                    EntityManager.SetComponentData(connection, owner);
                }
            using var arrivals = joined.ToEntityArray(Allocator.Temp);
            foreach (var connection in arrivals)
            {
                if (owners.Count >= 32) throw new InvalidOperationException("Joined player capacity exceeded.");
                int id = combat.SpawnActor(ActorKind.Player, new float2(64, 62 + owners.Count * 0.5f));
                var owner = new CombatPlayerConnection
                {
                    ActorId = id, Generation = combat.GetActor(id).Generation,
                    NetworkId = EntityManager.GetComponentData<NetworkId>(connection).Value,
                    Epoch = EntityManager.GetComponentData<SessionConnection>(connection).ConnectionEpoch
                };
                EntityManager.AddComponentData(connection, owner);
                owners.Add(id, owner);
                inputs.Add(id, new CombatInputBuffer(sessions.GetSingleton<SessionStatus>().SessionId, owner.Epoch, combat.GetActor(id)));
                eventStreams.Add(connection, new CombatEventOutbox());
            }
        }

        private void Publish(NetworkTick networkTick)
        {
            while (ghosts.Count < combat.ActorCount) ghosts.Add(Entity.Null);
            bool ready = !collection.IsEmptyIgnoreFilter && collection.GetSingleton<GhostCollection>().NumLoadedPrefabs > 0;
            var template = prefab.GetSingleton<CombatGhostPrefab>().Value;
            ulong sessionId = sessions.GetSingleton<SessionStatus>().SessionId;
            foreach (var actor in combat.Actors)
            {
                int index = actor.Id - 1;
                var ghost = ghosts[index];
                if (actor.Retired)
                {
                    if (ghost != Entity.Null && EntityManager.Exists(ghost)) EntityManager.DestroyEntity(ghost);
                    ghosts[index] = Entity.Null;
                    continue;
                }
                if (!ready) continue;
                if (ghost == Entity.Null || !EntityManager.Exists(ghost))
                    ghosts[index] = ghost = EntityManager.Instantiate(template);
                owners.TryGetValue(actor.Id, out var owner);
                ReadInputConfirmation(actor, out ulong inputSequence, out ulong inputTick);
                EntityManager.SetComponentData(ghost, new CombatGhostState
                {
                    State = actor, SimulationTick = combat.Tick, SessionId = sessionId, OwnerEpoch = owner.Epoch,
                    SnapshotNetworkTick = networkTick.SerializedData,
                    LastInputSequence = inputSequence, LastInputTick = inputTick
                });
                EntityManager.SetComponentData(ghost, new GhostOwner { NetworkId = owner.NetworkId > 0 ? owner.NetworkId : -1 });
                tickInputs.TryGetValue(actor.Id, out var predictionInput);
                CombatTickInputResolver.RefreshLife(actor, ref predictionInput);
                EntityManager.SetComponentData(ghost, new CombatPredictedState
                {
                    State = actor, SimulationTick = combat.Tick, NetworkTick = networkTick.SerializedData,
                    Input = predictionInput, CommandDriven = owners.ContainsKey(actor.Id) && !rpcPlayers.Contains(actor.Id)
                });
            }
            BindCommandTargets();
        }

        private int CountGhosts()
        {
            int count = 0;
            foreach (var ghost in ghosts)
                if (ghost != Entity.Null && EntityManager.Exists(ghost)) count++;
            return count;
        }

        protected override void OnDestroy() => combat?.Dispose();
    }
}
