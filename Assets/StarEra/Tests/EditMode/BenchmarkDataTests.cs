using System;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkDataTests
    {
        [TestCase(0)]
        [TestCase(-1)]
        public void BufferRejectsNonPositiveCapacity(int capacity)
            => Assert.Throws<ArgumentOutOfRangeException>(() => new RawBuffer<int>(capacity));

        [Test]
        public void BufferStartsEmptyWithItsFixedCapacity()
        {
            var buffer = new RawBuffer<int>(3);
            Assert.That(buffer.Items.Length, Is.EqualTo(3));
            Assert.That(buffer.Count, Is.Zero);
            Assert.That(buffer.Overflow, Is.False);
        }

        [Test]
        public void BufferAppendsStructValuesInArrivalOrder()
        {
            var buffer = new RawBuffer<Sample>(3);
            Assert.That(buffer.TryAdd(new Sample(8, 80)), Is.True);
            Assert.That(buffer.TryAdd(new Sample(3, 30)), Is.True);
            Assert.That(buffer.Count, Is.EqualTo(2));
            Assert.That(buffer.Get(0).Sequence, Is.EqualTo(8));
            Assert.That(buffer.Get(1).Sequence, Is.EqualTo(3));
            Assert.That(buffer.Items[0].Timestamp, Is.EqualTo(80));
            Assert.That(buffer.Items[1].Timestamp, Is.EqualTo(30));
            Assert.That(buffer.Overflow, Is.False);
        }

        [Test]
        public void FillingCapacityDoesNotOverflowUntilAnotherAppendIsAttempted()
        {
            var buffer = new RawBuffer<int>(2);
            Assert.That(buffer.TryAdd(10), Is.True);
            Assert.That(buffer.TryAdd(20), Is.True);
            Assert.That(buffer.Count, Is.EqualTo(2));
            Assert.That(buffer.Overflow, Is.False);
        }

        [Test]
        public void OverflowRemainsStickyAndPreservesTheOriginalArrayAndValues()
        {
            var buffer = new RawBuffer<int>(2);
            int[] original = buffer.Items;
            buffer.TryAdd(10);
            buffer.TryAdd(20);
            Assert.That(buffer.TryAdd(30), Is.False);
            Assert.That(buffer.TryAdd(40), Is.False);
            Assert.That(buffer.Overflow, Is.True);
            Assert.That(buffer.Count, Is.EqualTo(2));
            Assert.That(buffer.Items, Is.SameAs(original));
            Assert.That(buffer.Items, Is.EqualTo(new[] { 10, 20 }));
            Assert.That(buffer.Get(0), Is.EqualTo(10));
            Assert.That(buffer.Get(1), Is.EqualTo(20));
            Assert.That(buffer.Overflow, Is.True);
        }

        [Test]
        public void BufferRejectsReadsOutsideTheCountedPrefix()
        {
            var buffer = new RawBuffer<int>(3);
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Get(0));
            buffer.TryAdd(12);
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Get(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Get(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Get(3));
            Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Get(int.MaxValue));
            Assert.That(buffer.Get(0), Is.EqualTo(12));
            Assert.That(buffer.Count, Is.EqualTo(1));
            Assert.That(buffer.Overflow, Is.False);
        }

        private readonly struct Sample
        {
            public readonly int Sequence;
            public readonly long Timestamp;

            public Sample(int sequence, long timestamp)
            {
                Sequence = sequence;
                Timestamp = timestamp;
            }
        }
    }
}
