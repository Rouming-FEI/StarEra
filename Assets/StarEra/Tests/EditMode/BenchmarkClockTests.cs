using System;
using System.Threading;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkClockTests
    {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        [Test]
        public void ClockUsesAPositiveFrequencyAndNeverMovesBackwards()
        {
            var clock = new BenchmarkClock();
            Assert.That(clock.Frequency, Is.GreaterThan(0));
            long previous = clock.Read();
            for (int i = 0; i < 256; i++)
            {
                long current = clock.Read();
                Assert.That(current, Is.GreaterThanOrEqualTo(previous));
                previous = current;
            }
        }

        [Test]
        public void AShortRealWaitAdvancesTheNativeCounter()
        {
            var clock = new BenchmarkClock();
            long before = clock.Read();
            Thread.Sleep(2);
            long after = clock.Read();
            Assert.That(after, Is.GreaterThan(before));
            Assert.That(clock.Milliseconds(before, after), Is.GreaterThan(0));
        }

        [Test]
        public void MillisecondsUsesTheNativeFrequencyAndAllowsAnEmptyInterval()
        {
            var clock = new BenchmarkClock();
            Assert.That(clock.Milliseconds(0, clock.Frequency), Is.EqualTo(1000d));
            Assert.That(clock.Milliseconds(17, 17), Is.Zero);
            Assert.That(clock.Milliseconds(17, 17 + clock.Frequency), Is.EqualTo(1000d));
        }

        [Test]
        public void MillisecondsSubtractsBeforeConvertingLargeAbsoluteTicks()
        {
            var clock = new BenchmarkClock();
            Assert.That(clock.Milliseconds(long.MaxValue - 1, long.MaxValue),
                Is.EqualTo(1000d / clock.Frequency).Within(1e-12));
            double longest = clock.Milliseconds(0, long.MaxValue);
            Assert.That(double.IsNaN(longest) || double.IsInfinity(longest), Is.False);
            Assert.That(longest, Is.GreaterThan(0));
        }

        [TestCase(-1L, 1L)]
        [TestCase(0L, -1L)]
        [TestCase(2L, 1L)]
        public void MillisecondsRejectsNegativeOrReversedTimestamps(long start, long end)
        {
            var clock = new BenchmarkClock();
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Milliseconds(start, end));
        }

        [Test]
        public void ReadCalibrationReportsAFinitePositiveAmortizedCost()
        {
            var clock = new BenchmarkClock();
            Assert.That(double.IsNaN(clock.AmortizedReadTicks), Is.False);
            Assert.That(double.IsInfinity(clock.AmortizedReadTicks), Is.False);
            Assert.That(clock.AmortizedReadTicks, Is.GreaterThan(0));
        }
#else
        [Test]
        public void NonWindowsPlatformsRejectTheNativeClock()
            => Assert.Throws<PlatformNotSupportedException>(() => new BenchmarkClock());
#endif
    }
}
