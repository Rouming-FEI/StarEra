using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Mathematics;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct NetworkActorSnapshot
    {
        public ActorState State;
        public ulong Tick;
        public ulong LastInputSequence, LastInputTick;
        public uint SnapshotNetworkTick;
        public bool IsLocal;
        public RemotePose Presentation;
        public bool HasPrediction;
        public ActorState LocalPrediction;
        public ulong PredictionTick;
    }

    public sealed class NetworkCombatClient
    {
        private readonly NetworkSession session;
        private readonly List<NetworkActorSnapshot> scratch = new List<NetworkActorSnapshot>(64);
        private bool disposed;

        public NetworkCombatClient(NetworkSession session)
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            if (!session.World.IsClient()) throw new ArgumentException("A client world is required.", nameof(session));
        }

        public bool Read(List<NetworkActorSnapshot> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (!TryConnection(out var status, out _)) return false;
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            using var actors = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
            using var owners = query.ToComponentDataArray<GhostOwner>(Allocator.Temp);
            var smoothing = session.World.GetExistingSystemManaged<RemoteSmoothingSystem>();
            for (int index = 0; index < actors.Length; index++)
            {
                var actor = actors[index];
                if (actor.State.Id <= 0 || actor.State.Retired || actor.State.Generation == 0
                    || actor.SessionId != status.SessionId || actor.SimulationTick == 0) continue;
                bool local = owners[index].NetworkId == status.NetworkId && actor.OwnerEpoch == status.ConnectionEpoch;
                RemotePose pose = default;
                if (!local && smoothing != null) smoothing.TryGetPose(entities[index], actor.State.Id, actor.State.Generation, out pose);
                CombatPredictedState predicted = default;
                bool hasPrediction = local && manager.HasComponent<CombatPredictedState>(entities[index]);
                if (hasPrediction)
                {
                    predicted = manager.GetComponentData<CombatPredictedState>(entities[index]);
                    hasPrediction = predicted.CommandDriven && predicted.State.Id == actor.State.Id
                        && predicted.State.Generation == actor.State.Generation && !predicted.State.Retired
                        && predicted.SimulationTick >= actor.SimulationTick;
                }
                destination.Add(new NetworkActorSnapshot
                {
                    State = actor.State, Tick = actor.SimulationTick,
                    SnapshotNetworkTick = actor.SnapshotNetworkTick,
                    IsLocal = local, Presentation = pose,
                    LastInputSequence = local ? actor.LastInputSequence : 0,
                    LastInputTick = local ? actor.LastInputTick : 0,
                    HasPrediction = hasPrediction, LocalPrediction = hasPrediction ? predicted.State : default,
                    PredictionTick = hasPrediction ? predicted.SimulationTick : 0
                });
            }
            return true;
        }

        public bool TrySend(float2 move, float2 aim, CommandButtons buttons)
        {
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            if (session.InputSequence == ulong.MaxValue || !math.all(math.isfinite(move)) || !math.all(math.isfinite(aim))
                || math.any(math.abs(move) > 1) || math.any(math.abs(aim) > 1) || (buttons & ~valid) != 0
                || !Read(scratch) || !TryConnection(out var status, out var connection)) return false;
            foreach (var actor in scratch)
            {
                if (!actor.IsLocal || actor.State.Kind != ActorKind.Player) continue;
                var collector = session.World.GetExistingSystemManaged<CombatTickInputSystem>();
                if (collector == null || !collector.Submit(new CombatTickInput
                {
                    SessionId = status.SessionId, Epoch = status.ConnectionEpoch, ActorId = actor.State.Id,
                    Generation = actor.State.Generation, Sequence = session.InputSequence + 1, ObservedTick = actor.Tick,
                    Move = move, Aim = aim, Buttons = buttons
                })) return false;
                session.InputSequence++;
                return true;
            }
            return false;
        }

        public bool DrainEvents(List<CombatEventDelivery> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (!TryConnection(out _, out _)) return false;
            return session.World.GetExistingSystemManaged<CombatEventClientSystem>().Drain(destination);
        }

        private bool TryConnection(out SessionStatus status, out Entity connection)
        {
            status = default;
            connection = Entity.Null;
            if (disposed || !session.World.IsCreated) { disposed = true; return false; }
            try { status = session.Status; }
            catch (ObjectDisposedException) { disposed = true; return false; }
            if (status.ActiveConnections != 1 || status.NetworkId <= 0) return false;
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame), typeof(SessionConnection));
            using var connections = query.ToEntityArray(Allocator.Temp);
            foreach (var candidate in connections)
                if (!manager.HasComponent<NetworkStreamRequestDisconnect>(candidate)
                    && manager.GetComponentData<NetworkId>(candidate).Value == status.NetworkId)
                { connection = candidate; return true; }
            return false;
        }
    }
}
