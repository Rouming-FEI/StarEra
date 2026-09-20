using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public sealed class AoiObserver
    {
        private struct Retained { public AoiPoint Point; public ulong Since; public bool Outside; }
        private readonly float enterRadius, exitSquared, maxHeight;
        private readonly uint delay;
        private readonly int capacity;
        private readonly Dictionary<int, Retained> retained;
        private readonly List<int> ids;
        private readonly List<AoiPoint> candidates, current;
        private bool initialized;
        private ulong lastTick;
        private AoiPoint previous;
        public IReadOnlyList<AoiPoint> Current => current;
        public AoiObserver(float enterRadius, float exitRadius, uint exitDelayTicks, float maxHeight, int capacity)
        {
            if (!math.isfinite(enterRadius) || !math.isfinite(exitRadius) || !math.isfinite(maxHeight)
                || enterRadius < 0 || exitRadius <= enterRadius || exitRadius > 1000000 || maxHeight < 0
                || capacity < 1 || capacity > 65536) throw new ArgumentOutOfRangeException(nameof(enterRadius));
            this.enterRadius = enterRadius; exitSquared = exitRadius * exitRadius;
            delay = exitDelayTicks; this.maxHeight = maxHeight; this.capacity = capacity;
            retained = new Dictionary<int, Retained>(capacity); ids = new List<int>(capacity);
            candidates = new List<AoiPoint>(capacity); current = new List<AoiPoint>(capacity);
        }

        public void Update(ulong tick, AoiPoint observer, AoiQuadtree tree)
        {
            if (tree == null) throw new ArgumentNullException(nameof(tree));
            if (observer.Id <= 0 || observer.Generation == 0 || !math.all(math.isfinite(observer.Position))
                || !math.isfinite(observer.Height)) throw new ArgumentException("Invalid AOI observer.");
            if (initialized && tick < lastTick) throw new ArgumentOutOfRangeException(nameof(tick));
            if (initialized && (observer.Id != previous.Id || observer.Generation != previous.Generation
                || observer.Region != previous.Region || math.abs(observer.Height - previous.Height) > maxHeight
                || math.distancesq(observer.Position, previous.Position) > exitSquared)) retained.Clear();
            initialized = true; lastTick = tick; previous = observer;
            ids.Clear();
            foreach (var pair in retained) ids.Add(pair.Key);
            foreach (int id in ids)
            {
                var entry = retained[id];
                if (!tree.TryGet(id, out var point) || point.Generation != entry.Point.Generation || !SameSpace(observer, point))
                { retained.Remove(id); continue; }
                bool outside = math.distancesq(observer.Position, point.Position) > exitSquared;
                if (outside && !entry.Outside) entry.Since = tick;
                entry.Outside = outside;
                entry.Point = point;
                if (outside && tick - entry.Since >= delay) retained.Remove(id);
                else retained[id] = entry;
            }
            tree.Query(observer.Position, enterRadius, candidates);
            foreach (var point in candidates)
            {
                if (!SameSpace(observer, point) || retained.ContainsKey(point.Id)) continue;
                if (retained.Count == capacity) throw new InvalidOperationException("AOI subscription capacity exceeded.");
                retained.Add(point.Id, new Retained { Point = point });
            }
            ids.Clear();
            foreach (var pair in retained) ids.Add(pair.Key);
            ids.Sort();
            current.Clear();
            foreach (int id in ids) current.Add(retained[id].Point);
        }

        private bool SameSpace(AoiPoint observer, AoiPoint point)
            => observer.Region == point.Region && math.abs(observer.Height - point.Height) <= maxHeight;
    }
}
