using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class RemotePoseInterpolationTests
    {
        [TestCase(0.0)] [TestCase(0.75)] [TestCase(2.0)]
        public void UnevenFourPointsPreserveConstantVelocityAndEndpoints(double time)
        {
            var samples = new[] { Sample(-3, -0.9f), Sample(0, 0), Sample(2, 0.6f), Sample(7, 2.1f) };
            var pose = RemotePoseInterpolation.Evaluate(samples, time);
            Assert.That(pose.IsValid, Is.True);
            Assert.That(pose.Position.x, Is.EqualTo(time * 0.3).Within(0.00001));
            Assert.That(pose.Position.y, Is.Zero);
            if (time > 0 && time < 2) Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.CatmullRom));
        }

        [Test]
        public void SharpTurnsCannotOvershootTheMiddleSegmentBounds()
        {
            var samples = new[] { Sample(-1, -0.5f), Sample(0, 0), Sample(1, 0), Sample(2, -0.5f) };
            var pose = RemotePoseInterpolation.Evaluate(samples, 0.5);
            Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.CatmullRom));
            Assert.That(pose.Position, Is.EqualTo(float2.zero));
        }

        [Test]
        public void TwoPointFallbackInterpolatesHeadingOverTheShortArc()
        {
            var one = Sample(0, 0);
            var two = Sample(2, 0.6f);
            one.Forward = Direction(170);
            two.Forward = Direction(-170);
            var pose = RemotePoseInterpolation.Evaluate(new[] { one, two }, 1);
            Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.Linear));
            Assert.That(pose.Position.x, Is.EqualTo(0.3f).Within(0.00001));
            Assert.That(pose.Forward.x, Is.LessThan(-0.99f));
            Assert.That(math.length(pose.Forward), Is.EqualTo(1).Within(0.00001));
        }

        [Test]
        public void MissingPointsHoldAndExtrapolationHasTimeAndDistanceLimits()
        {
            Assert.That(RemotePoseInterpolation.Evaluate(new[] { Sample(1, 0.3f) }, 10).Position.x,
                Is.EqualTo(0.3f));
            var samples = new[] { Sample(0, 0), Sample(1, 0.3f) };
            var pose = RemotePoseInterpolation.Evaluate(samples, 3);
            Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.Extrapolated));
            Assert.That(pose.Position.x, Is.EqualTo(0.8f).Within(0.00001));
            pose = RemotePoseInterpolation.Evaluate(samples, 4.01);
            Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.Hold));
            Assert.That(pose.Position.x, Is.EqualTo(0.3f));
            Assert.That(RemotePoseInterpolation.Evaluate(samples, -1).Position.x, Is.Zero);
        }

        [TestCase(true)] [TestCase(false)]
        public void LifeChangeOrPositionJumpNeverBlendsAcrossTheBoundary(bool newLife)
        {
            var before = Sample(0, 0);
            var after = Sample(1, newLife ? 0.3f : 10);
            if (newLife) after.Generation++;
            var samples = new[] { before, after };
            var pose = RemotePoseInterpolation.Evaluate(samples, 0.5);
            Assert.That(pose.Mode, Is.EqualTo(RemotePoseMode.Discontinuity));
            Assert.That(pose.Position.x, Is.Zero);
            Assert.That(RemotePoseInterpolation.Evaluate(samples, 1).Position.x, Is.EqualTo(after.Position.x));
            Assert.That(RemotePoseInterpolation.Evaluate(samples, 2).Position.x, Is.EqualTo(after.Position.x));
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)]
        public void InvalidOrAmbiguousHistoryIsRejected(int failure)
        {
            var samples = new[] { Sample(0, 0), Sample(1, 0.3f) };
            double time = 0.5;
            if (failure == 0) samples[1].Time = 0;
            if (failure == 1) samples[1].Time = -1;
            if (failure == 2) samples[1].Position.x = float.NaN;
            if (failure == 3) samples[0].Forward.y = float.PositiveInfinity;
            if (failure == 4) time = double.NaN;
            if (failure == 5) samples[1].ActorId++;
            Assert.That(RemotePoseInterpolation.Evaluate(samples, time).IsValid, Is.False);
        }

        [Test]
        public void EmptyOrOversizedHistoryIsRejectedAndZeroHeadingRemainsFinite()
        {
            Assert.That(RemotePoseInterpolation.Evaluate(null, 0).IsValid, Is.False);
            Assert.That(RemotePoseInterpolation.Evaluate(new RemotePoseSample[65], 0).IsValid, Is.False);
            var sample = Sample(0, 0);
            sample.Forward = float2.zero;
            var pose = RemotePoseInterpolation.Evaluate(new[] { sample }, 0);
            Assert.That(pose.IsValid, Is.True);
            Assert.That(math.all(math.isfinite(pose.Forward)), Is.True);
            Assert.That(math.length(pose.Forward), Is.EqualTo(1).Within(0.00001));
        }

        private static RemotePoseSample Sample(double time, float x) => new RemotePoseSample
        { ActorId = 1, Generation = 1, Time = time, Position = new float2(x, 0), Forward = new float2(0, 1) };
        private static float2 Direction(float degrees)
            => new float2(math.cos(math.radians(degrees)), math.sin(math.radians(degrees)));
    }
}
