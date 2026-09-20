using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public readonly struct AoiPoint
    {
        public readonly int Id, Region;
        public readonly uint Generation;
        public readonly float2 Position;
        public readonly float Height;
        public AoiPoint(int id, uint generation, float2 position, int region = 0, float height = 0)
        { Id = id; Generation = generation; Position = position; Region = region; Height = height; }
    }

    public sealed class AoiQuadtree
    {
        private readonly float2 minimum, maximum;
        private readonly int depth;
        private readonly int[] heads, next;
        private readonly AoiPoint[] points;
        private readonly Dictionary<int, int> indices;
        public int Count { get; private set; }

        public AoiQuadtree(float2 minimum, float2 maximum, int capacity = 1024, int depth = 5)
        {
            if (!math.all(math.isfinite(minimum)) || !math.all(math.isfinite(maximum))
                || math.any(maximum <= minimum) || math.any(math.abs(minimum) > 1000000)
                || math.any(math.abs(maximum) > 1000000) || capacity < 1 || capacity > 65536
                || depth < 1 || depth > 7) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.minimum = minimum; this.maximum = maximum; this.depth = depth;
            heads = new int[((1 << (2 * (depth + 1))) - 1) / 3];
            next = new int[capacity]; points = new AoiPoint[capacity];
            indices = new Dictionary<int, int>(capacity);
            Clear();
        }

        public void Clear()
        {
            Array.Fill(heads, -1);
            indices.Clear();
            Count = 0;
        }

        public void Add(AoiPoint point)
        {
            if (point.Id <= 0 || point.Generation == 0 || !math.all(math.isfinite(point.Position))
                || !math.isfinite(point.Height) || math.any(point.Position < minimum)
                || math.any(point.Position > maximum)) throw new ArgumentException("Invalid AOI point.");
            if (indices.ContainsKey(point.Id)) throw new ArgumentException("Duplicate AOI identity.");
            if (Count == points.Length) throw new InvalidOperationException("AOI index capacity exceeded.");
            int node = 0;
            float2 low = minimum, high = maximum;
            for (int level = 0; level < depth; level++)
            {
                float2 middle = (low + high) * 0.5f;
                bool right = point.Position.x >= middle.x, top = point.Position.y >= middle.y;
                node = node * 4 + 1 + (right ? 1 : 0) + (top ? 2 : 0);
                low = new float2(right ? middle.x : low.x, top ? middle.y : low.y);
                high = new float2(right ? high.x : middle.x, top ? high.y : middle.y);
            }
            indices.Add(point.Id, Count);
            points[Count] = point;
            next[Count] = heads[node];
            heads[node] = Count++;
        }

        public bool TryGet(int id, out AoiPoint point)
        {
            bool found = indices.TryGetValue(id, out int index);
            point = found ? points[index] : default;
            return found;
        }

        public void Query(float2 center, float radius, List<AoiPoint> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            if (!math.all(math.isfinite(center)) || math.any(math.abs(center) > 1000000)
                || !math.isfinite(radius) || radius < 0 || radius > 1000000)
                throw new ArgumentOutOfRangeException(nameof(radius));
            results.Clear();
            QueryNode(0, 0, minimum, maximum, center, radius * radius, results);
        }

        private void QueryNode(int node, int level, float2 low, float2 high,
            float2 center, float radiusSquared, List<AoiPoint> results)
        {
            if (math.distancesq(center, math.clamp(center, low, high)) > radiusSquared) return;
            if (level == depth)
            {
                for (int index = heads[node]; index >= 0; index = next[index])
                    if (math.distancesq(center, points[index].Position) <= radiusSquared) results.Add(points[index]);
                return;
            }
            float2 middle = (low + high) * 0.5f;
            for (int child = 0; child < 4; child++)
            {
                bool right = (child & 1) != 0, top = (child & 2) != 0;
                QueryNode(node * 4 + child + 1, level + 1,
                    new float2(right ? middle.x : low.x, top ? middle.y : low.y),
                    new float2(right ? high.x : middle.x, top ? high.y : middle.y), center, radiusSquared, results);
            }
        }
    }
}
