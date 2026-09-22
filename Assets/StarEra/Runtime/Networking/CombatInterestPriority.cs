using System;
using StarEra.Simulation;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.NetCode.LowLevel.Unsafe;

namespace StarEra.Networking
{
    public struct CombatInterestSettings : IComponentData
    {
        public InterestPolicy Policy;
        public int SnapshotTargetBytes;
        public bool Enabled;
        public static CombatInterestSettings Default => new CombatInterestSettings
            { Policy = InterestPolicy.Default, SnapshotTargetBytes = 1200, Enabled = true };
        public void Validate()
        {
            Policy.Validate();
            if (SnapshotTargetBytes < 256 || SnapshotTargetBytes > 1400)
                throw new ArgumentOutOfRangeException(nameof(SnapshotTargetBytes));
        }
    }
    public struct CombatInterestConnection : IComponentData { public float2 Position, Forward; }
    public struct CombatInterestGroup : ISharedComponentData, IEquatable<CombatInterestGroup>
    {
        public int2 Tile;
        public InterestActivity Activity;
        public bool Equals(CombatInterestGroup other) => Tile.Equals(other.Tile) && Activity == other.Activity;
        public override bool Equals(object obj) => obj is CombatInterestGroup other && Equals(other);
        public override int GetHashCode() => unchecked((int)math.hash(new int3(Tile, (int)Activity)));
    }
    public struct CombatInterestStatus : IComponentData
    {
        public ulong Tick;
        public int Actors, Connections, RegroupedTotal;
    }

    [BurstCompile]
    internal static class CombatInterestPriority
    {
        public static readonly PortableFunctionPointer<GhostImportance.BatchScaleImportanceDelegate> Function =
            new PortableFunctionPointer<GhostImportance.BatchScaleImportanceDelegate>(Scale);

        [BurstCompile(DisableDirectCall = true)]
        [AOT.MonoPInvokeCallback(typeof(GhostImportance.BatchScaleImportanceDelegate))]
        private static unsafe void Scale(IntPtr connectionData, IntPtr settingsData, IntPtr sharedTypeData,
            ref UnsafeList<PrioChunk> chunks)
        {
            if (connectionData == IntPtr.Zero || settingsData == IntPtr.Zero) return;
            var settings = GhostComponentSerializer.TypeCast<CombatInterestSettings>(settingsData);
            if (!settings.Enabled) return;
            var connection = GhostComponentSerializer.TypeCast<CombatInterestConnection>(connectionData);
            var sharedType = GhostComponentSerializer.TypeCast<DynamicSharedComponentTypeHandle>(sharedTypeData);
            for (int index = 0; index < chunks.Length; index++)
            {
                ref var chunk = ref chunks.ElementAt(index);
                if (!chunk.chunk.Has(ref sharedType)) continue;
                var group = (CombatInterestGroup*)chunk.chunk.GetDynamicSharedComponentDataAddress(ref sharedType);
                int interval = settings.Policy.Interval(group->Tile, group->Activity, connection.Position, connection.Forward);
                chunk.priority = InterestPolicy.ScalePriority(chunk.priority, interval);
                // Leave chunk.isRelevant to the AOI system and Netcode's per-ghost map.
            }
        }
    }
}
