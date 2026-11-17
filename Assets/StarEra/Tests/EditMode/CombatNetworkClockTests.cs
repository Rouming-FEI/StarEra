using System;
using NUnit.Framework;
using StarEra.Networking;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class CombatNetworkClockTests
    {
        [TestCase(1)]
        [TestCase(4)]
        public void CountsEveryBatchStepAndIgnoresDuplicateEnd(int batch)
        {
            var clock = new CombatNetworkClock();
            var tick = new NetworkTick(100);
            Assert.That(clock.Advance(tick, batch), Is.EqualTo(batch));
            Assert.That(clock.Tick, Is.EqualTo((ulong)batch));
            Assert.That(clock.Advance(tick, batch), Is.Zero);
            tick.Add((uint)batch);
            Assert.That(clock.Advance(tick, batch), Is.EqualTo(batch));
            Assert.That(clock.Tick, Is.EqualTo((ulong)(batch * 2)));
        }

        [TestCase(1)]
        [TestCase(4)]
        public void HandlesNetworkTickWrapWithoutResettingSimulation(int batch)
        {
            var clock = new CombatNetworkClock();
            var tick = new NetworkTick(0x7ffffffe);
            clock.Advance(tick, 1);
            tick.Add((uint)batch);
            Assert.That(clock.Advance(tick, batch), Is.EqualTo(batch));
            Assert.That(clock.Tick, Is.EqualTo(1ul + (ulong)batch));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(5)]
        public void RejectsInvalidBatchBeforeMutatingClock(int batch)
        {
            var clock = new CombatNetworkClock();
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(new NetworkTick(10), batch));
            Assert.That(clock.Tick, Is.Zero);
            Assert.That(clock.Advance(new NetworkTick(10), 1), Is.EqualTo(1));
        }

        [Test]
        public void RejectsInvalidTickAndAllowsValidRetry()
        {
            var clock = new CombatNetworkClock();
            Assert.Throws<ArgumentException>(() => clock.Advance(default, 1));
            Assert.That(clock.Tick, Is.Zero);
            Assert.That(clock.Advance(new NetworkTick(10), 1), Is.EqualTo(1));
        }

        [TestCase(99u, 1)]
        [TestCase(102u, 1)]
        [TestCase(101u, 4)]
        public void RejectsOutOfOrderOrSkippedTicksWithoutAdvancing(uint end, int batch)
        {
            var clock = new CombatNetworkClock();
            clock.Advance(new NetworkTick(100), 1);
            Assert.Throws<InvalidOperationException>(() => clock.Advance(new NetworkTick(end), batch));
            Assert.That(clock.Tick, Is.EqualTo(1));
            Assert.That(clock.Advance(new NetworkTick(101), 1), Is.EqualTo(1));
            Assert.That(clock.Tick, Is.EqualTo(2));
        }
    }
}
