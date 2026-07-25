using System;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkPacerTests
    {
        [Test]
        public void CatchUpRetainsAllDebtWhileDispatchingAtMostFourTicks()
        {
            var pacer = new BenchmarkPacer();
            Assert.That(pacer.Advance(1), Is.EqualTo(4));
            Assert.That(pacer.DebtSeconds, Is.EqualTo(1 - 4d / 60).Within(1e-12));
            Assert.That(pacer.Alpha, Is.EqualTo(1));
            Assert.That(pacer.ClampedFrames, Is.EqualTo(1));
            for (int index = 0; index < 14; index++) Assert.That(pacer.Advance(0), Is.EqualTo(4));
            Assert.That(pacer.Advance(0), Is.Zero);
            Assert.That(pacer.TotalTicks, Is.EqualTo(60ul));
            Assert.That(pacer.DebtSeconds, Is.EqualTo(0).Within(1e-12));
        }

        [Test]
        public void ReachingTheWarmupTickCapDoesNotSilentlyDiscardWallTime()
        {
            var pacer = new BenchmarkPacer();
            Assert.That(pacer.Advance(1, 2), Is.EqualTo(2));
            Assert.That(pacer.TotalTicks, Is.EqualTo(2ul));
            Assert.That(pacer.DebtSeconds, Is.EqualTo(1 - 2d / 60).Within(1e-12));
            Assert.That(pacer.Advance(0, 0), Is.Zero);
            pacer.Reset();
            Assert.That(pacer.DebtSeconds, Is.Zero);
            Assert.That(pacer.TotalTicks, Is.Zero);
            Assert.That(pacer.ClampedFrames, Is.Zero);
        }

        [Test]
        public void FractionalFramesInterpolateAndPreserveTheSameTotalTicks()
        {
            var pacer = new BenchmarkPacer();
            Assert.That(pacer.Advance(1d / 120), Is.Zero);
            Assert.That(pacer.Alpha, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(pacer.Advance(1d / 120), Is.EqualTo(1));
            for (int frame = 0; frame < 118; frame++) pacer.Advance(1d / 120);
            Assert.That(pacer.TotalTicks, Is.EqualTo(60ul));
        }

        [TestCase(-1d)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidWallTimeCannotAlterTheClock(double elapsed)
        {
            var pacer = new BenchmarkPacer();
            Assert.Throws<ArgumentOutOfRangeException>(() => pacer.Advance(elapsed));
            Assert.That(pacer.TotalTicks, Is.Zero);
            Assert.That(pacer.DebtSeconds, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => pacer.Advance(0, -1));
        }
    }
}
