using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;

namespace StarEra.Tests
{
    public class CombatEventPresentationTests
    {
        [Test]
        public void WaitsForSnapshotTickAndLifeThenEmitsOnlyOnce()
        {
            var buffer = new CombatEventPresentation();
            var output = new List<CombatEvent>();
            var actors = new List<NetworkActorSnapshot>();
            buffer.Enqueue(Hit(1), 90);
            buffer.Enqueue(Hit(1), 90);
            buffer.Collect(actors, 90, output);
            Assert.That(output, Is.Empty);
            Assert.That(buffer.Count, Is.EqualTo(1));
            actors.Add(Target(1, 99));
            buffer.Collect(actors, 100, output);
            Assert.That(output, Is.Empty, "An event cannot use a snapshot before its tick or life.");
            actors[0] = Target(2, 100);
            buffer.Collect(actors, 101, output);
            Assert.That(output.Count, Is.EqualTo(1));
            Assert.That(output[0].TargetGeneration, Is.EqualTo(2));
            buffer.Enqueue(Hit(1), 101);
            buffer.Collect(actors, 101, output);
            Assert.That(output, Is.Empty);
        }

        [Test]
        public void OldLifeAndExpiredMissingActorsAreIgnoredWithBoundedCapacity()
        {
            var buffer = new CombatEventPresentation();
            var output = new List<CombatEvent>();
            buffer.Enqueue(Hit(1), 100);
            buffer.Collect(new[] { Target(3, 100) }, 100, output);
            Assert.That(output, Is.Empty);
            Assert.That(buffer.Ignored, Is.EqualTo(1));
            for (ulong sequence = 2; sequence <= 130; sequence++) buffer.Enqueue(Hit(sequence), 100);
            Assert.That(buffer.Count, Is.EqualTo(128));
            Assert.That(buffer.Ignored, Is.EqualTo(2));
            buffer.Collect(System.Array.Empty<NetworkActorSnapshot>(), 219, output);
            Assert.That(buffer.Count, Is.EqualTo(128));
            buffer.Collect(System.Array.Empty<NetworkActorSnapshot>(), 220, output);
            Assert.That(buffer.Count, Is.Zero);
            Assert.That(buffer.Ignored, Is.EqualTo(130));
            buffer.Enqueue(Hit(131), 220);
            buffer.Clear();
            Assert.That(buffer.Count, Is.Zero);
            buffer.Enqueue(Hit(1), 221);
            Assert.That(buffer.Count, Is.EqualTo(1), "A new connection may start at sequence one after Clear.");
        }

        private static NetworkActorSnapshot Target(uint generation, ulong tick) => new NetworkActorSnapshot
        {
            State = new ActorState { Id = 2, Generation = generation }, Tick = tick
        };
        private static CombatEventDelivery Hit(ulong sequence) => new CombatEventDelivery { Sequence = sequence,
            Event = new CombatEvent { Tick = 100, Source = 1, Target = 2, SourceGeneration = 1,
                TargetGeneration = 2, Kind = CombatEventKind.Hit, Amount = 20 } };
    }
}
