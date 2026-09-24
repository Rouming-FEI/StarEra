using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public sealed class CombatThreatCache
    {
        private struct Entry { public AoiPoint Point; public ulong LastHit; }
        private readonly List<Entry> entries;
        private readonly List<AoiPoint> current;
        private readonly uint duration;
        private readonly float radiusSquared, maxHeight, teleportSquared;
        private readonly int capacity;
        private AoiPoint previous;
        private ulong lastTick;
        private bool initialized;
        public IReadOnlyList<AoiPoint> Current => current;
        public CombatThreatCache(uint duration, float radius, float maxHeight, float teleportRadius, int capacity = 32)
        {
            if (duration == 0 || !math.isfinite(radius) || radius <= 0 || radius > 1000000
                || !math.isfinite(maxHeight) || maxHeight < 0 || !math.isfinite(teleportRadius)
                || teleportRadius <= 0 || teleportRadius > 1000000 || capacity < 1 || capacity > 1024)
                throw new ArgumentOutOfRangeException(nameof(duration));
            this.duration = duration; radiusSquared = radius * radius; this.maxHeight = maxHeight;
            teleportSquared = teleportRadius * teleportRadius; this.capacity = capacity;
            entries = new List<Entry>(capacity); current = new List<AoiPoint>(capacity);
        }
        public void Update(ulong tick, AoiPoint observer, AoiQuadtree tree, IReadOnlyList<CombatEvent> events)
        {
            if (tree == null || events == null) throw new ArgumentNullException(nameof(tree));
            if (observer.Id <= 0 || observer.Generation == 0 || !math.all(math.isfinite(observer.Position))
                || !math.isfinite(observer.Height)) throw new ArgumentException("Invalid threat observer.");
            if (initialized && tick < lastTick) throw new ArgumentOutOfRangeException(nameof(tick));
            if (initialized && (observer.Id != previous.Id || observer.Generation != previous.Generation
                || observer.Region != previous.Region || math.abs(observer.Height - previous.Height) > maxHeight
                || math.distancesq(observer.Position, previous.Position) > teleportSquared)) entries.Clear();
            initialized = true; previous = observer; lastTick = tick;
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                var entry = entries[index];
                if (tick - entry.LastHit >= duration || !tree.TryGet(entry.Point.Id, out var point)
                    || point.Generation != entry.Point.Generation || !Compatible(observer, point)) entries.RemoveAt(index);
                else { entry.Point = point; entries[index] = entry; }
            }
            foreach (var value in events)
            {
                if (value.Kind != CombatEventKind.Hit || value.Amount <= 0) continue;
                int id; uint generation;
                if (value.Target == observer.Id && value.TargetGeneration == observer.Generation)
                { id = value.Source; generation = value.SourceGeneration; }
                else if (value.Source == observer.Id && value.SourceGeneration == observer.Generation)
                { id = value.Target; generation = value.TargetGeneration; }
                else continue;
                if (id == observer.Id || !tree.TryGet(id, out var point) || point.Generation != generation
                    || !Compatible(observer, point)) continue;
                int found = entries.FindIndex(entry => entry.Point.Id == id);
                if (found < 0 && entries.Count == capacity)
                {
                    int oldest = 0;
                    for (int index = 1; index < entries.Count; index++)
                        if (entries[index].LastHit < entries[oldest].LastHit
                            || entries[index].LastHit == entries[oldest].LastHit && entries[index].Point.Id < entries[oldest].Point.Id)
                            oldest = index;
                    entries.RemoveAt(oldest);
                }
                var updated = new Entry { Point = point, LastHit = tick };
                if (found >= 0) entries[found] = updated; else entries.Add(updated);
            }
            entries.Sort((one, two) => one.Point.Id.CompareTo(two.Point.Id));
            current.Clear();
            foreach (var entry in entries) current.Add(entry.Point);
        }
        private bool Compatible(AoiPoint observer, AoiPoint point)
            => observer.Region == point.Region && math.abs(observer.Height - point.Height) <= maxHeight
                && math.distancesq(observer.Position, point.Position) <= radiusSquared;
    }
}
