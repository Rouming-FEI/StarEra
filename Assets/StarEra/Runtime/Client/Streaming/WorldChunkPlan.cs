using System;
using Unity.Mathematics;

namespace StarEra.Client.Streaming
{
    public sealed class WorldChunkPlan
    {
        public const int Axis = 8, Count = 64;
        public const float Size = 128, Extent = 1024;
        private readonly string[] addresses = new string[Count];
        private readonly bool[] wanted = new bool[Count];
        private readonly float[] priorities = new float[Count];
        private readonly double[] outside = new double[Count];
        private readonly float loadRadius, keepRadius;
        private readonly double exitDelay;
        private double lastTime = double.NegativeInfinity;
        private float2 previous;
        public WorldChunkPlan(string version = "v1", float loadRadius = 144, float keepRadius = 192, double exitDelay = 2)
        {
            if (string.IsNullOrEmpty(version) || version.Length > 32) throw new ArgumentException("Invalid content version.", nameof(version));
            foreach (char value in version)
                if (!(value >= 'a' && value <= 'z' || value >= 'A' && value <= 'Z'
                    || value >= '0' && value <= '9' || value == '-' || value == '_'))
                    throw new ArgumentException("Invalid content version.", nameof(version));
            if (!math.isfinite(loadRadius) || !math.isfinite(keepRadius) || loadRadius < 0
                || keepRadius <= loadRadius || keepRadius > Extent || double.IsNaN(exitDelay)
                || double.IsInfinity(exitDelay) || exitDelay < 0 || exitDelay > 60)
                throw new ArgumentOutOfRangeException(nameof(loadRadius));
            this.loadRadius = loadRadius; this.keepRadius = keepRadius; this.exitDelay = exitDelay;
            for (int index = 0; index < Count; index++)
            { addresses[index] = $"starera/{version}/world/chunk-{index % Axis}-{index / Axis}"; outside[index] = double.NaN; }
        }
        public static int Locate(float2 position)
        {
            Validate(position);
            if (math.any(position < 0) || math.any(position > Extent)) return -1;
            int2 cell = math.min((int2)math.floor(position / Size), new int2(Axis - 1));
            return cell.y * Axis + cell.x;
        }
        public static float2 Origin(int index)
        { CheckIndex(index); return new float2(index % Axis, index / Axis) * Size; }
        public string Address(int index) { CheckIndex(index); return addresses[index]; }
        public bool Wanted(int index) { CheckIndex(index); return wanted[index]; }
        public float Priority(int index) { CheckIndex(index); return priorities[index]; }
        private static void CheckIndex(int index)
        { if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index)); }
        private static void Validate(float2 value)
        { if (!math.all(math.isfinite(value))) throw new ArgumentOutOfRangeException(nameof(value)); }
        private static float Distance(float2 position, int index)
        {
            float2 minimum = Origin(index);
            return math.length(position - math.clamp(position, minimum, minimum + Size));
        }
        public void Evaluate(float2 position, float2 velocity, double now)
        {
            Validate(position); Validate(velocity);
            if (double.IsNaN(now) || double.IsInfinity(now) || now < lastTime)
                throw new ArgumentOutOfRangeException(nameof(now));
            bool teleport = !double.IsNegativeInfinity(lastTime) && math.distance(position, previous) > 256;
            // Clamp before squaring to keep even extreme finite network velocities bounded.
            float2 lead = math.clamp(velocity, -128, 128) * 2;
            float length = math.length(lead);
            if (length > Size) lead *= Size / length;
            float2 forecast = math.clamp(position + lead, 0, Extent);
            int current = Locate(position);
            for (int index = 0; index < Count; index++)
            {
                float distance = Distance(position, index), predicted = Distance(forecast, index);
                priorities[index] = index == current ? 1000000 : -math.min(distance, predicted + 32);
                if (distance <= loadRadius || predicted <= loadRadius)
                { wanted[index] = true; outside[index] = double.NaN; continue; }
                if (!wanted[index]) continue;
                if (distance <= keepRadius || predicted <= keepRadius) { outside[index] = double.NaN; continue; }
                if (double.IsNaN(outside[index])) outside[index] = now;
                if (teleport || now - outside[index] >= exitDelay)
                { wanted[index] = false; outside[index] = double.NaN; }
            }
            previous = position; lastTime = now;
        }
    }
}
