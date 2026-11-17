using System.Collections.Generic;
using StarEra.Simulation;

namespace StarEra.Networking
{
    public sealed class CombatEventPresentation
    {
        private struct Pending { public CombatEvent Value; public ulong Received; }
        private readonly Queue<Pending> pending = new Queue<Pending>(128);
        private ulong lastSequence;
        public int Count => pending.Count;
        public int Ignored { get; private set; }

        public void Enqueue(CombatEventDelivery value, ulong observedTick)
        {
            if (value.Sequence == 0 || value.Sequence <= lastSequence) return;
            lastSequence = value.Sequence;
            if (pending.Count == 128 || !CombatEventDelivery.Valid(value.Event)) { Ignore(); return; }
            pending.Enqueue(new Pending { Value = value.Event, Received = observedTick });
        }

        public void Collect(IReadOnlyList<NetworkActorSnapshot> actors, ulong tick, List<CombatEvent> output)
        {
            output.Clear();
            int count = pending.Count;
            for (int index = 0; index < count; index++)
            {
                var item = pending.Dequeue();
                bool applied = false, obsolete = false;
                foreach (var actor in actors)
                {
                    if (actor.State.Id != item.Value.Target) continue;
                    obsolete = actor.State.Retired || actor.State.Generation > item.Value.TargetGeneration;
                    if (!obsolete && actor.State.Generation == item.Value.TargetGeneration && actor.Tick >= item.Value.Tick)
                    { output.Add(item.Value); applied = true; }
                    break;
                }
                if (applied) continue;
                if (obsolete || tick >= item.Received && tick - item.Received >= 120) { Ignore(); continue; }
                pending.Enqueue(item);
            }
        }

        public void Clear() { pending.Clear(); lastSequence = 0; }
        private void Ignore() { if (Ignored < int.MaxValue) Ignored++; }
    }
}
