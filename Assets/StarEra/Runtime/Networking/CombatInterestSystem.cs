using System;
using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(CombatAoiSystem))]
    [UpdateBefore(typeof(GhostSendSystem))]
    public partial class CombatInterestSystem : SystemBase
    {
        private const int Capacity = 1024;
        private readonly Dictionary<Entity, InterestGroupState> groups = new Dictionary<Entity, InterestGroupState>(Capacity);
        private readonly Dictionary<int, Entity> byId = new Dictionary<int, Entity>(Capacity);
        private readonly HashSet<Entity> live = new HashSet<Entity>();
        private readonly List<Entity> removed = new List<Entity>(Capacity);
        private readonly CombatNetworkClock clock = new CombatNetworkClock();
        private EntityQuery actors, connections, times, sessions, sending;
        private Entity configuration;
        private int regrouped;

        protected override void OnCreate()
        {
            actors = GetEntityQuery(typeof(CombatGhostState), typeof(GhostInstance));
            connections = GetEntityQuery(typeof(CombatPlayerConnection), typeof(SessionConnection),
                typeof(NetworkId), typeof(NetworkStreamConnection), typeof(NetworkStreamInGame));
            times = GetEntityQuery(typeof(NetworkTime)); sessions = GetEntityQuery(typeof(SessionStatus));
            sending = GetEntityQuery(typeof(GhostSendSystemData));
            using var existing = EntityManager.CreateEntityQuery(typeof(GhostImportance));
            if (!existing.IsEmptyIgnoreFilter) throw new InvalidOperationException("Ghost importance already configured.");
            configuration = EntityManager.CreateEntity(typeof(CombatInterestSettings), typeof(CombatInterestStatus), typeof(GhostImportance));
            EntityManager.SetComponentData(configuration, CombatInterestSettings.Default);
            EntityManager.SetComponentData(configuration, new GhostImportance
            {
                BatchScaleImportanceFunction = CombatInterestPriority.Function,
                GhostConnectionComponentType = ComponentType.ReadOnly<CombatInterestConnection>(),
                GhostImportanceDataType = ComponentType.ReadOnly<CombatInterestSettings>(),
                GhostImportancePerChunkDataType = ComponentType.ReadOnly<CombatInterestGroup>()
            });
            RequireForUpdate(times); RequireForUpdate(sessions); RequireForUpdate(sending);
        }

        protected override void OnUpdate()
        {
            var time = times.GetSingleton<NetworkTime>();
            if (!time.ServerTick.IsValid || clock.Advance(time.ServerTick, time.SimulationStepBatchSize) == 0) return;
            var settings = EntityManager.GetComponentData<CombatInterestSettings>(configuration);
            settings.Validate();
            EntityManager.CompleteAllTrackedJobs();
            var send = sending.GetSingleton<GhostSendSystemData>();
            send.MinDistanceScaledSendImportance = settings.Enabled ? 60 * send.ImportanceScalingMultiplier : 0;
            EntityManager.SetComponentData(sending.GetSingletonEntity(), send);
            ulong sessionId = sessions.GetSingleton<SessionStatus>().SessionId;
            live.Clear(); byId.Clear();
            using (var current = actors.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in current)
                {
                    var value = EntityManager.GetComponentData<CombatGhostState>(entity);
                    if (!value.State.Retired && value.SessionId == sessionId) live.Add(entity);
                }
                removed.Clear();
                foreach (var pair in groups) if (!live.Contains(pair.Key)) removed.Add(pair.Key);
                foreach (var entity in removed) groups.Remove(entity);
                foreach (var entity in current)
                {
                    if (!live.Contains(entity)) continue;
                    var value = EntityManager.GetComponentData<CombatGhostState>(entity);
                    byId.Add(value.State.Id, entity);
                    bool found = groups.TryGetValue(entity, out var group);
                    if (!found && groups.Count >= Capacity) throw new InvalidOperationException("Interest group capacity exceeded.");
                    settings.Policy.UpdateGroup(value.State, clock.Tick, ref group);
                    var shared = new CombatInterestGroup { Tile = group.Tile, Activity = group.Activity };
                    if (!EntityManager.HasComponent<CombatInterestGroup>(entity))
                    { EntityManager.AddSharedComponent(entity, shared); IncrementRegrouped(); }
                    else if (!EntityManager.GetSharedComponent<CombatInterestGroup>(entity).Equals(shared))
                    { EntityManager.SetSharedComponent(entity, shared); IncrementRegrouped(); }
                    groups[entity] = group;
                }
            }
            int count = 0;
            using (var current = connections.ToEntityArray(Allocator.Temp))
                foreach (var connection in current)
                {
                    if (EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                        || EntityManager.HasComponent<SessionJoinRejected>(connection)) continue;
                    var owner = EntityManager.GetComponentData<CombatPlayerConnection>(connection);
                    var identity = EntityManager.GetComponentData<SessionConnection>(connection);
                    int networkId = EntityManager.GetComponentData<NetworkId>(connection).Value;
                    if (owner.Epoch != identity.ConnectionEpoch || networkId != owner.NetworkId
                        || !byId.TryGetValue(owner.ActorId, out var actor)) continue;
                    var published = EntityManager.GetComponentData<CombatGhostState>(actor);
                    if (published.OwnerEpoch != owner.Epoch || published.State.Kind != ActorKind.Player
                        || !EntityManager.HasComponent<GhostOwner>(actor)
                        || EntityManager.GetComponentData<GhostOwner>(actor).NetworkId != networkId) continue;
                    var observation = new CombatInterestConnection
                        { Position = published.State.Position, Forward = published.State.Forward };
                    if (EntityManager.HasComponent<CombatInterestConnection>(connection)) EntityManager.SetComponentData(connection, observation);
                    else EntityManager.AddComponentData(connection, observation);
                    var budget = new NetworkStreamSnapshotTargetSize { Value = settings.SnapshotTargetBytes };
                    if (EntityManager.HasComponent<NetworkStreamSnapshotTargetSize>(connection)) EntityManager.SetComponentData(connection, budget);
                    else EntityManager.AddComponentData(connection, budget);
                    count++;
                }
            EntityManager.SetComponentData(configuration, new CombatInterestStatus
                { Tick = clock.Tick, Actors = groups.Count, Connections = count, RegroupedTotal = regrouped });
        }
        private void IncrementRegrouped() { if (regrouped < int.MaxValue) regrouped++; }
    }
}
