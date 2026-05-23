using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.NetCode.LowLevel;
using Unity.Transforms;

namespace StarEra.NetcodeProbe
{
    [DisableAutoCreation]
    public partial class SnapshotProbe : SystemBase
    {
        public int ValidSampleCount;
        public int DistinctPositions;
        public bool InterpolationPassed;
        private SnapshotDataLookupHelper helper;

        protected override void OnCreate()
        {
            using var collection = EntityManager.CreateEntityQuery(typeof(GhostCollection));
            using var spawnMap = EntityManager.CreateEntityQuery(typeof(SpawnedGhostEntityMap));
            helper = new SnapshotDataLookupHelper(ref CheckedStateRef,
                collection.GetSingletonEntity(), spawnMap.GetSingletonEntity());
        }

        protected override void OnUpdate()
        {
            helper.Update(ref CheckedStateRef);
            var lookup = helper.CreateSnapshotBufferLookup();
            using var query = EntityManager.CreateEntityQuery(typeof(SnapshotData), typeof(GhostInstance));
            using var entities = query.ToEntityArray(Allocator.Temp);
            if (entities.Length != 1) throw new InvalidOperationException("Expected one client ghost.");
            var entity = entities[0];
            var header = EntityManager.GetComponentData<SnapshotData>(entity);
            var ghost = EntityManager.GetComponentData<GhostInstance>(entity);
            var buffer = EntityManager.GetBuffer<SnapshotDataBuffer>(entity, true);
            if (header.SnapshotSize <= 0 || header.SnapshotSize % 4 != 0
                || buffer.Length % header.SnapshotSize != 0)
                throw new InvalidOperationException("Unexpected snapshot layout for Netcode 1.14.3.");
            if (!BitConverter.IsLittleEndian)
                throw new PlatformNotSupportedException("This probe targets Windows little-endian storage.");
            var samples = new List<(NetworkTick tick, float3 position)>();
            var unique = new HashSet<float>();
            for (int slot = 0; slot < buffer.Length / header.SnapshotSize; slot++)
            {
                // Version-pinned, read-only adapter; slot timestamps have no public accessor.
                int offset = slot * header.SnapshotSize;
                uint rawTick = buffer[offset].Value | ((uint)buffer[offset + 1].Value << 8)
                    | ((uint)buffer[offset + 2].Value << 16) | ((uint)buffer[offset + 3].Value << 24);
                var tick = new NetworkTick { SerializedData = rawTick };
                if (!tick.IsValid) continue;
                if (!lookup.TryGetComponentDataFromSnapshotHistory(ghost.ghostType, buffer,
                    out LocalTransform pose, slot)) throw new InvalidOperationException("Pose unavailable.");
                samples.Add((tick, pose.Position));
                unique.Add(pose.Position.x);
            }
            samples.Sort((a, b) => a.tick.TicksSince(b.tick));
            ValidSampleCount = samples.Count;
            DistinctPositions = unique.Count;
            if (samples.Count < 4) return;
            var p = new float3[4];
            var t = new float[4];
            for (int i = 0; i < 4; i++)
            {
                var sample = samples[samples.Count - 4 + i];
                p[i] = sample.position;
                t[i] = sample.tick.TicksSince(samples[samples.Count - 4].tick);
                if (i > 0 && t[i] <= t[i - 1]) throw new InvalidOperationException("Duplicate snapshot tick.");
            }
            var mid = Catmull(p, t, (t[1] + t[2]) * 0.5f);
            InterpolationPassed = math.all(math.isfinite(mid))
                && math.distance(Catmull(p, t, t[1]), p[1]) < 0.001f
                && math.distance(Catmull(p, t, t[2]), p[2]) < 0.001f;
            float[] uneven = { -3, 0, 2, 7 };
            for (int i = 0; i < 4; i++) p[i] = new float3(3 * uneven[i] + 4, 0, 0);
            InterpolationPassed &= math.distance(Catmull(p, uneven, 1), new float3(7, 0, 0)) < 0.001f;
        }

        private static float3 At(float3 a, float3 b, float ta, float tb, float time)
            => ((tb - time) * a + (time - ta) * b) / (tb - ta);

        private static float3 Catmull(float3[] p, float[] t, float time)
        {
            var a = At(p[0], p[1], t[0], t[1], time);
            var b = At(p[1], p[2], t[1], t[2], time);
            var c = At(p[2], p[3], t[2], t[3], time);
            return At(At(a, b, t[0], t[2], time), At(b, c, t[1], t[3], time), t[1], t[2], time);
        }
    }
}
