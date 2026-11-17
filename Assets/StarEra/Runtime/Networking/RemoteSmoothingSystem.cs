using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.NetCode.LowLevel;

namespace StarEra.Networking
{
    public struct RemoteSmoothingStatus : IComponentData
    {
        public int Histories, MaxSamples, CatmullFrames, LinearFrames, HeldFrames, ExtrapolatedFrames;
        public int Discontinuities, RejectedHistories;
        public uint RenderTick;
        public float RenderFraction;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    [CreateAfter(typeof(GhostCollectionSystem))]
    [CreateAfter(typeof(GhostReceiveSystem))]
    public partial class RemoteSmoothingSystem : SystemBase
    {
        private struct CachedPose { public int Id; public uint Generation; public RemotePose Pose; }
        private readonly Dictionary<Entity, CachedPose> poses = new Dictionary<Entity, CachedPose>();
        private readonly List<RemotePoseSample> samples = new List<RemotePoseSample>(64);
        private EntityQuery actors, sessions, times, collections, maps;
        private Entity statusEntity;
        private SnapshotDataLookupHelper helper;
        private bool initialized;

        protected override void OnCreate()
        {
            actors = GetEntityQuery(typeof(CombatGhostState), typeof(GhostOwner), typeof(SnapshotData),
                typeof(GhostInstance), typeof(SnapshotDataBuffer));
            sessions = GetEntityQuery(typeof(SessionStatus));
            times = GetEntityQuery(typeof(NetworkTime));
            collections = GetEntityQuery(typeof(GhostCollection));
            maps = GetEntityQuery(typeof(SpawnedGhostEntityMap));
            statusEntity = EntityManager.CreateEntity(typeof(RemoteSmoothingStatus));
            RequireForUpdate(sessions);
            RequireForUpdate(times);
            RequireForUpdate(collections);
            RequireForUpdate(maps);
        }

        protected override void OnUpdate()
        {
            poses.Clear();
            var status = EntityManager.GetComponentData<RemoteSmoothingStatus>(statusEntity);
            status.Histories = 0;
            var session = sessions.GetSingleton<SessionStatus>();
            var time = times.GetSingleton<NetworkTime>();
            if (session.ActiveConnections != 1 || !time.InterpolationTick.IsValid)
            { EntityManager.SetComponentData(statusEntity, status); return; }
            if (!initialized)
            {
                helper = new SnapshotDataLookupHelper(ref CheckedStateRef, collections.GetSingletonEntity(), maps.GetSingletonEntity());
                initialized = true;
            }
            Dependency.Complete();
            actors.CompleteDependency();
            helper.Update(ref CheckedStateRef);
            var lookup = helper.CreateSnapshotBufferLookup();
            using var entities = actors.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var current = EntityManager.GetComponentData<CombatGhostState>(entity);
                if (EntityManager.GetComponentData<GhostOwner>(entity).NetworkId == session.NetworkId
                    || current.SessionId != session.SessionId || current.State.Id <= 0 || current.State.Retired) continue;
                var header = EntityManager.GetComponentData<SnapshotData>(entity);
                var buffer = EntityManager.GetBuffer<SnapshotDataBuffer>(entity, true);
                if (!Netcode143SnapshotHistory.TryGetTick(header, buffer, header.LatestIndex, out var anchor))
                { Increment(ref status.RejectedHistories); continue; }
                double render = Netcode143SnapshotHistory.RelativeRenderTime(time.InterpolationTick, time.InterpolationTickFraction, anchor);
                samples.Clear();
                int type = EntityManager.GetComponentData<GhostInstance>(entity).ghostType;
                for (int slot = 0; slot < buffer.Length / header.SnapshotSize; slot++)
                {
                    if (!Netcode143SnapshotHistory.TryGetTick(header, buffer, slot, out var tick)) continue;
                    int relative = tick.TicksSince(anchor);
                    if (relative > 0 || relative < -4096 || !lookup.TryGetComponentDataFromSnapshotHistory(type, buffer,
                        out CombatGhostState value, slot) || value.SessionId != session.SessionId
                        || value.State.Id != current.State.Id || value.State.Generation != current.State.Generation
                        || value.State.Retired || value.SimulationTick == 0) continue;
                    samples.Add(new RemotePoseSample { ActorId = value.State.Id, Generation = value.State.Generation,
                        Time = relative, Position = value.State.Position, Forward = value.State.Forward });
                }
                samples.Sort((one, two) => one.Time.CompareTo(two.Time));
                for (int index = samples.Count - 1; index > 0; index--)
                    if (samples[index].Time == samples[index - 1].Time) samples.RemoveAt(index);
                var pose = RemotePoseInterpolation.Evaluate(samples, render);
                if (!pose.IsValid) { Increment(ref status.RejectedHistories); continue; }
                poses[entity] = new CachedPose { Id = current.State.Id, Generation = current.State.Generation, Pose = pose };
                status.Histories++;
                if (samples.Count > status.MaxSamples) status.MaxSamples = samples.Count;
                switch (pose.Mode)
                {
                    case RemotePoseMode.CatmullRom: Increment(ref status.CatmullFrames); break;
                    case RemotePoseMode.Linear: Increment(ref status.LinearFrames); break;
                    case RemotePoseMode.Extrapolated: Increment(ref status.ExtrapolatedFrames); break;
                    case RemotePoseMode.Discontinuity: Increment(ref status.Discontinuities); break;
                    default: Increment(ref status.HeldFrames); break;
                }
            }
            status.RenderTick = time.InterpolationTick.SerializedData;
            status.RenderFraction = time.InterpolationTickFraction;
            EntityManager.SetComponentData(statusEntity, status);
        }

        public bool TryGetPose(Entity entity, int actorId, uint generation, out RemotePose pose)
        {
            pose = default;
            if (!poses.TryGetValue(entity, out var value) || value.Id != actorId || value.Generation != generation) return false;
            pose = value.Pose;
            return true;
        }
        private static void Increment(ref int value) { if (value < int.MaxValue) value++; }
    }
}
