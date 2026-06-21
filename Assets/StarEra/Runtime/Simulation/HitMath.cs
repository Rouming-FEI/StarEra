using Unity.Mathematics;

namespace StarEra.Simulation
{
    public static class HitMath
    {
        public static bool InArc(float2 origin, float2 forward, float2 target, float range, float cosHalfAngle)
        {
            float2 delta = target - origin;
            float squared = math.lengthsq(delta);
            if (squared > range * range) return false;
            if (cosHalfAngle <= -1) return true;
            if (squared < 0.000001f) return true;
            return math.dot(math.normalizesafe(forward, new float2(0, 1)), delta * math.rsqrt(squared)) >= cosHalfAngle;
        }

        public static bool InSweep(float2 from, float2 to, float2 target, float radius)
        {
            float2 segment = to - from;
            float squared = math.lengthsq(segment);
            float fraction = squared > 0.000001f ? math.saturate(math.dot(target - from, segment) / squared) : 0;
            return math.distancesq(from + segment * fraction, target) <= radius * radius;
        }
    }
}
