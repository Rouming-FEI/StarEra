using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct CombatPredictionStatus : IComponentData
    {
        public int Steps, RepeatedSteps;
        public uint LatestTick;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    public partial class CombatPredictionSystem : SystemBase
    {
        private EntityQuery actors;
        private Entity status;
        private NetworkTick latest;
        protected override void OnCreate()
        {
            actors = GetEntityQuery(typeof(CombatPredictedState), typeof(CombatGhostState), typeof(CombatTickInput),
                typeof(GhostOwner), typeof(PredictedGhost), typeof(Simulate));
            status = EntityManager.CreateEntity(typeof(CombatPredictionStatus));
            RequireForUpdate<SessionStatus>();
            RequireForUpdate<NetworkTime>();
        }
        protected override void OnUpdate()
        {
            var time = SystemAPI.GetSingleton<NetworkTime>();
            var session = SystemAPI.GetSingleton<SessionStatus>();
            if (session.ActiveConnections != 1 || time.IsPartialTick || !time.ServerTick.IsValid) return;
            var statistics = EntityManager.GetComponentData<CombatPredictionStatus>(status);
            using var entities = actors.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var authoritative = EntityManager.GetComponentData<CombatGhostState>(entity);
                if (EntityManager.GetComponentData<GhostOwner>(entity).NetworkId != session.NetworkId
                    || authoritative.SessionId != session.SessionId || authoritative.OwnerEpoch != session.ConnectionEpoch) continue;
                var value = EntityManager.GetComponentData<CombatPredictedState>(entity);
                if (value.State.Id != authoritative.State.Id || value.State.Generation != authoritative.State.Generation) continue;
                if (!CombatActorPrediction.TryAdvance(ref value, time.ServerTick,
                    EntityManager.GetBuffer<CombatTickInput>(entity, true), session.SessionId, session.ConnectionEpoch)) continue;
                EntityManager.SetComponentData(entity, value);
                if (statistics.Steps < int.MaxValue) statistics.Steps++;
                if (latest.IsValid && !time.ServerTick.IsNewerThan(latest) && statistics.RepeatedSteps < int.MaxValue)
                    statistics.RepeatedSteps++;
                if (!latest.IsValid || time.ServerTick.IsNewerThan(latest)) latest = time.ServerTick;
            }
            statistics.LatestTick = latest.SerializedData;
            EntityManager.SetComponentData(status, statistics);
        }
    }
}
