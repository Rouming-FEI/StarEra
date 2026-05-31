using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class TimeGeometryTests
    {
        [TestCase(105ul, false)]
        [TestCase(106ul, true)]
        [TestCase(109ul, true)]
        [TestCase(110ul, false)]
        public void AttackWindowIncludesItsStartAndExcludesItsEnd(ulong tick, bool active)
            => Assert.That(ActionTiming.IsActive(100, tick, 6, 4), Is.EqualTo(active));

        [Test]
        public void AFutureActionAndZeroLengthWindowAreInactive()
        {
            Assert.That(ActionTiming.IsActive(100, 99, 6, 4), Is.False);
            Assert.That(ActionTiming.IsActive(100, 106, 6, 0), Is.False);
        }

        [TestCase(0f, 2f, true)]
        [TestCase(0f, -2f, false)]
        [TestCase(0f, 3f, false)]
        [TestCase(2f, 0f, false)]
        [TestCase(0f, 0f, true)]
        public void MeleeArcRejectsTargetsBehindOrBeyondReach(float x, float z, bool hit)
            => Assert.That(HitMath.InArc(float2.zero, new float2(0, 5), new float2(x, z),
                2.4f, 0.5f), Is.EqualTo(hit));

        [Test]
        public void FullCircleCanHitBehindTheAttacker()
            => Assert.That(HitMath.InArc(float2.zero, new float2(0, 1), new float2(0, -3), 4, -1), Is.True);

        [Test]
        public void DashHitsATargetBetweenItsPreviousAndCurrentPositions()
        {
            Assert.That(HitMath.InSweep(float2.zero, new float2(10, 0), new float2(5, 0.5f), 0.9f), Is.True);
            Assert.That(HitMath.InSweep(float2.zero, new float2(10, 0), new float2(5, 2), 0.9f), Is.False);
        }

        [Test]
        public void AStationarySweepUsesItsRadiusWithoutProducingNaN()
            => Assert.That(HitMath.InSweep(new float2(2), new float2(2), new float2(2.5f, 2), 0.9f), Is.True);
    }
}
