namespace StarEra.Simulation
{
    public static class ActionTiming
    {
        public static bool IsActive(ulong start, ulong now, uint windup, uint active)
        {
            if (now < start) return false;
            ulong elapsed = now - start;
            return elapsed >= windup && elapsed < (ulong)windup + active;
        }
    }
}
