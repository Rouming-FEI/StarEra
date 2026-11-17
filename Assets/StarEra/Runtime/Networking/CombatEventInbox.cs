using System.Collections.Generic;
using System;

namespace StarEra.Networking
{
    public sealed class CombatEventInbox
    {
        private readonly ulong sessionId, epoch;
        private readonly Queue<CombatEventDelivery> values = new Queue<CombatEventDelivery>(512);
        public ulong LastSequence { get; private set; }
        public int Count => values.Count;
        public CombatEventInbox(ulong sessionId, ulong epoch)
        {
            if (sessionId == 0 || epoch == 0) throw new ArgumentException("A current connection scope is required.");
            this.sessionId = sessionId;
            this.epoch = epoch;
        }

        public bool TryReceive(ulong sessionId, ulong epoch, CombatEventDelivery value)
        {
            if (sessionId != this.sessionId || epoch != this.epoch || value.Sequence == 0
                || !CombatEventDelivery.Valid(value.Event)) return false;
            if (value.Sequence <= LastSequence) return true;
            if (LastSequence == ulong.MaxValue || value.Sequence != LastSequence + 1 || values.Count == 512) return false;
            values.Enqueue(value);
            LastSequence = value.Sequence;
            return true;
        }

        public void Drain(List<CombatEventDelivery> destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            while (values.Count > 0) destination.Add(values.Dequeue());
        }
    }
}
