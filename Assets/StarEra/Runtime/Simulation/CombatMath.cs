using Unity.Mathematics;

namespace StarEra.Simulation
{
    public static class CombatMath
    {
        public static float2 LimitMovement(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum > 1) value /= maximum;
            float squared = math.lengthsq(value);
            return squared > 1 ? value * math.rsqrt(squared) : value;
        }

        public static float2 NormalizeDirection(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum == 0) return new float2(0, 1);
            value /= maximum;
            return value * math.rsqrt(math.lengthsq(value));
        }
    }
}
