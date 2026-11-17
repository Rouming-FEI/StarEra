using System;
using Unity.NetCode;

namespace StarEra.Networking
{
    public sealed class CombatNetworkClock
    {
        public ulong Tick { get; private set; }
        private NetworkTick last;

        public int Advance(NetworkTick end, int batch)
        {
            if (batch < 1 || batch > 4) throw new ArgumentOutOfRangeException(nameof(batch));
            if (!end.IsValid) throw new ArgumentException("A valid server tick is required.", nameof(end));
            if (last.IsValid)
            {
                int delta = end.TicksSince(last);
                if (delta == 0) return 0;
                if (delta != batch) throw new InvalidOperationException("Server combat ticks must be consecutive.");
            }
            if (Tick > ulong.MaxValue - (ulong)batch) throw new InvalidOperationException("Combat clock exhausted.");
            Tick += (ulong)batch;
            last = end;
            return batch;
        }
    }
}
