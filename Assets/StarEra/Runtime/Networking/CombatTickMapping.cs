using Unity.NetCode;

namespace StarEra.Networking
{
    public static class CombatTickMapping
    {
        public static bool TryMap(ulong simulationAnchor, NetworkTick networkAnchor, NetworkTick target, out ulong tick)
        {
            tick = 0;
            if (simulationAnchor == 0 || !networkAnchor.IsValid || !target.IsValid) return false;
            int delta = target.TicksSince(networkAnchor);
            if (delta < -256 || delta > 256) return false;
            if (delta < 0)
            {
                ulong distance = (ulong)-delta;
                if (simulationAnchor <= distance) return false;
                tick = simulationAnchor - distance;
            }
            else
            {
                if (simulationAnchor > ulong.MaxValue - (ulong)delta) return false;
                tick = simulationAnchor + (ulong)delta;
            }
            return true;
        }
    }
}
