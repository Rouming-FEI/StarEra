using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;

namespace StarEra.Tests
{
    public class CombatEventStreamTests
    {
        [Test]
        public void OutboxRetainsUntilAcknowledgedAndBoundsItsSendWindow()
        {
            var box = new CombatEventOutbox();
            for (int index = 0; index < 40; index++) Assert.That(box.TryAppend(Hit()), Is.True);
            for (ulong sequence = 1; sequence <= 32; sequence++)
            {
                Assert.That(box.TrySend(out var value), Is.True);
                Assert.That(value.Sequence, Is.EqualTo(sequence));
                Assert.That(value.Event.TargetGeneration, Is.EqualTo(2));
            }
            Assert.That(box.TrySend(out _), Is.False);
            Assert.That(box.Count, Is.EqualTo(40));
            Assert.That(box.Acknowledge(33), Is.False, "An unsent event cannot be acknowledged.");
            Assert.That(box.Acknowledge(16), Is.True);
            Assert.That(box.LastAcknowledged, Is.EqualTo(16));
            Assert.That(box.Acknowledge(16), Is.True);
            Assert.That(box.Acknowledge(15), Is.True);
            Assert.That(box.Count, Is.EqualTo(24));
            for (int index = 0; index < 8; index++) Assert.That(box.TrySend(out _), Is.True);
            Assert.That(box.Acknowledge(40), Is.True);
            Assert.That(box.Count, Is.Zero);
            Assert.That(box.TryAppend(Hit()), Is.True);
            Assert.That(box.TrySend(out var next), Is.True);
            Assert.That(next.Sequence, Is.EqualTo(41));
        }

        [Test]
        public void OutboxCapacityAndTimeoutAreExplicitWithoutSequenceConsumption()
        {
            var box = new CombatEventOutbox();
            Assert.That(box.Acknowledge(1), Is.False);
            Assert.That(box.Acknowledge(0), Is.False);
            Assert.That(box.IsTimedOut(1000), Is.False);
            for (int index = 0; index < 512; index++) Assert.That(box.TryAppend(Hit()), Is.True);
            Assert.That(box.TryAppend(Hit()), Is.False);
            Assert.That(box.IsTimedOut(700), Is.False);
            Assert.That(box.IsTimedOut(701), Is.True);
            Assert.That(box.TrySend(out var first), Is.True);
            Assert.That(first.Sequence, Is.EqualTo(1));
            Assert.That(box.Acknowledge(1), Is.True);
            Assert.That(box.TryAppend(Hit()), Is.True);
            Assert.That(box.Count, Is.EqualTo(512));
        }

        [Test]
        public void InboxChecksScopeOrdersDeliveryAndNeverReplaysDuplicates()
        {
            var box = new CombatEventInbox(11, 9);
            var output = new List<CombatEventDelivery>();
            Assert.That(box.TryReceive(12, 9, Delivery(1)), Is.False);
            Assert.That(box.TryReceive(11, 10, Delivery(1)), Is.False);
            Assert.That(box.TryReceive(11, 9, Delivery(0)), Is.False);
            Assert.That(box.TryReceive(11, 9, Delivery(2)), Is.False);
            Assert.That(box.Count, Is.Zero);
            Assert.That(box.TryReceive(11, 9, Delivery(1)), Is.True);
            Assert.That(box.TryReceive(11, 9, Delivery(1)), Is.True);
            Assert.That(box.TryReceive(11, 9, Delivery(2)), Is.True);
            Assert.That(box.LastSequence, Is.EqualTo(2));
            box.Drain(output);
            Assert.That(output.Count, Is.EqualTo(2));
            Assert.That(output[0].Sequence, Is.EqualTo(1));
            Assert.That(output[1].Sequence, Is.EqualTo(2));
            box.Drain(output);
            Assert.That(output, Is.Empty);
            Assert.That(box.TryReceive(11, 9, Delivery(2)), Is.True);
            box.Drain(output);
            Assert.That(output, Is.Empty);
        }

        [Test]
        public void InboxCannotAcknowledgePastItsCapacityUntilConsumerDrains()
        {
            var box = new CombatEventInbox(11, 9);
            for (ulong sequence = 1; sequence <= 512; sequence++)
                Assert.That(box.TryReceive(11, 9, Delivery(sequence)), Is.True);
            Assert.That(box.TryReceive(11, 9, Delivery(513)), Is.False);
            Assert.That(box.LastSequence, Is.EqualTo(512));
            box.Drain(new List<CombatEventDelivery>());
            Assert.That(box.TryReceive(11, 9, Delivery(513)), Is.True);
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
        public void MalformedEventsCannotConsumeASequence(int failure)
        {
            var value = Delivery(1);
            if (failure == 0) value.Event.SourceGeneration = 0;
            if (failure == 1) value.Event.TargetGeneration = 0;
            if (failure == 2) value.Event.Tick = 0;
            if (failure == 3) value.Event.Amount = 0;
            if (failure == 4) value.Event.Kind = (CombatEventKind)99;
            var box = new CombatEventInbox(11, 9);
            Assert.That(box.TryReceive(11, 9, value), Is.False);
            Assert.That(box.TryReceive(11, 9, Delivery(1)), Is.True);
        }

        private static CombatEventDelivery Delivery(ulong sequence)
            => new CombatEventDelivery { Sequence = sequence, Event = Hit() };
        private static CombatEvent Hit() => new CombatEvent { Tick = 100, Source = 1, Target = 2,
            SourceGeneration = 1, TargetGeneration = 2, Amount = 20, Kind = CombatEventKind.Hit };
    }
}
