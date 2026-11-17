using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(GhostInputSystemGroup))]
    public partial class CombatTickInputSystem : SystemBase
    {
        private readonly Queue<CombatTickInput> pending = new Queue<CombatTickInput>(8);
        private CombatTickInput current;
        private NetworkTick last;
        private ulong sessionId, epoch;
        private int actorId;
        private uint generation;
        protected override void OnCreate() { RequireForUpdate<SessionStatus>(); RequireForUpdate<NetworkTime>(); }

        public bool Submit(CombatTickInput input)
        {
            if (input.SessionId != sessionId || input.Epoch != epoch || input.ActorId != actorId || input.Generation != generation)
            {
                Clear();
                sessionId = input.SessionId; epoch = input.Epoch; actorId = input.ActorId; generation = input.Generation;
            }
            if (pending.Count >= 8) return false;
            pending.Enqueue(input);
            return true;
        }
        protected override void OnUpdate()
        {
            var status = SystemAPI.GetSingleton<SessionStatus>();
            if (status.ActiveConnections != 1 || status.SessionId != sessionId || status.ConnectionEpoch != epoch)
            { Clear(); return; }
            var tick = SystemAPI.GetSingleton<NetworkTime>().InputTargetTick;
            if (!tick.IsValid || last.IsValid && !tick.IsNewerThan(last)) return;
            using var connections = EntityManager.CreateEntityQuery(typeof(NetworkId), typeof(SessionConnection), typeof(NetworkStreamInGame));
            using var candidates = EntityManager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner), typeof(CombatTickInput));
            using var entities = candidates.ToEntityArray(Allocator.Temp);
            if (connections.CalculateEntityCount() != 1) { Clear(); return; }
            var connection = connections.GetSingletonEntity();
            if (EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)) { Clear(); return; }
            foreach (var entity in entities)
            {
                var actor = EntityManager.GetComponentData<CombatGhostState>(entity);
                if (EntityManager.GetComponentData<GhostOwner>(entity).NetworkId != status.NetworkId) continue;
                if (actor.SessionId != sessionId || actor.OwnerEpoch != epoch || actor.State.Id != actorId
                    || actor.State.Generation != generation || actor.State.Retired) { Clear(); return; }
                if (pending.Count > 0)
                {
                    current = pending.Dequeue();
                    current.OriginTick = tick;
                }
                if (current.Sequence == 0) return;
                current.Tick = tick;
                EntityManager.SetComponentData(connection, new CommandTarget { targetEntity = entity });
                EntityManager.GetBuffer<CombatTickInput>(entity).AddCommandData(current);
                last = tick;
                return;
            }
        }
        private void Clear() { pending.Clear(); current = default; last = default; }
    }
}
