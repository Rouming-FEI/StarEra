using StarEra.Simulation;

namespace StarEra.Networking
{
    public sealed class CombatEventOutbox
    {
        private readonly CombatEventDelivery[] values = new CombatEventDelivery[512];
        private int head, count, sent;
        private ulong next, lastSent;
        public int Count => count;
        public ulong LastAcknowledged { get; private set; }

        public bool TryAppend(CombatEvent value)
        {
            if (count == values.Length || next == ulong.MaxValue || !CombatEventDelivery.Valid(value)) return false;
            values[(head + count) % values.Length] = new CombatEventDelivery { Sequence = ++next, Event = value };
            count++;
            return true;
        }

        public bool TrySend(out CombatEventDelivery value)
        {
            value = default;
            if (sent == count || sent >= 32) return false;
            value = values[(head + sent) % values.Length];
            sent++;
            lastSent = value.Sequence;
            return true;
        }

        public bool Acknowledge(ulong sequence)
        {
            if (sequence == 0 || sequence > lastSent) return false;
            if (sequence <= LastAcknowledged) return true;
            while (count > 0 && values[head].Sequence <= sequence)
            {
                values[head] = default;
                head = (head + 1) % values.Length;
                count--;
                sent--;
            }
            LastAcknowledged = sequence;
            return true;
        }

        public bool IsTimedOut(ulong tick) => count > 0 && tick > values[head].Event.Tick
            && tick - values[head].Event.Tick > 600;
    }
}
