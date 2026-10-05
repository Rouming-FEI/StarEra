using System;
using NUnit.Framework;
using StarEra.Client.Streaming;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class WorldChunkPlanTests
    {
        [Test] public void TheWholeWorldMapsTo64VersionedChunksIncludingTheLastEdge()
        {
            var plan = new WorldChunkPlan();
            for (int index = 0; index < 64; index++)
            {
                var origin = WorldChunkPlan.Origin(index);
                Assert.That(WorldChunkPlan.Locate(origin + 64), Is.EqualTo(index));
                Assert.That(plan.Address(index), Is.EqualTo($"starera/v1/world/chunk-{index % 8}-{index / 8}"));
            }
            Assert.That(WorldChunkPlan.Locate(new float2(1024)), Is.EqualTo(63));
            Assert.That(WorldChunkPlan.Locate(new float2(128, 0)), Is.EqualTo(1));
            Assert.That(WorldChunkPlan.Locate(new float2(-1, 0)), Is.EqualTo(-1));
        }
        [Test] public void TheCurrentTileWinsAndDistanceUsesTheTilesBounds()
        {
            var plan = new WorldChunkPlan(); plan.Evaluate(new float2(127, 64), 0, 0);
            Assert.That(plan.Wanted(0), Is.True); Assert.That(plan.Wanted(1), Is.True);
            Assert.That(plan.Priority(0), Is.GreaterThan(plan.Priority(1)));
            Assert.That(plan.Wanted(63), Is.False);
        }
        [Test] public void VelocityPrefetchesAheadAndChangesQueuedPriorities()
        {
            var plan = new WorldChunkPlan(loadRadius: 10, keepRadius: 20);
            plan.Evaluate(new float2(64), new float2(64, 0), 0);
            Assert.That(plan.Wanted(1), Is.True);
            Assert.That(plan.Wanted(8), Is.False);
            plan.Evaluate(new float2(64), new float2(0, 64), 1);
            Assert.That(plan.Wanted(8), Is.True);
            Assert.That(plan.Priority(8), Is.GreaterThan(plan.Priority(1)));
        }
        [Test] public void OnlyContinuousTimeOutsideTheKeepRadiusUnloadsATile()
        {
            var plan = new WorldChunkPlan(loadRadius: 10, keepRadius: 20);
            plan.Evaluate(new float2(64), 0, 0);
            plan.Evaluate(new float2(160, 64), 0, 1);
            Assert.That(plan.Wanted(0), Is.True);
            plan.Evaluate(new float2(140, 64), 0, 2);
            plan.Evaluate(new float2(160, 64), 0, 3);
            plan.Evaluate(new float2(160, 64), 0, 4.99);
            Assert.That(plan.Wanted(0), Is.True);
            plan.Evaluate(new float2(160, 64), 0, 5);
            Assert.That(plan.Wanted(0), Is.False);
        }
        [Test] public void TeleportImmediatelyDropsTheOldAreaWithoutLoadingTheCorridor()
        {
            var plan = new WorldChunkPlan(); plan.Evaluate(new float2(64), 0, 0);
            plan.Evaluate(new float2(960), new float2(100000), 0.01);
            Assert.That(plan.Wanted(0), Is.False); Assert.That(plan.Wanted(63), Is.True);
            Assert.That(plan.Wanted(27), Is.False);
        }
        [Test] public void TimeAndNonFiniteInputAreRejectedBeforeMutatingThePlan()
        {
            var plan = new WorldChunkPlan(); plan.Evaluate(new float2(64), 0, 2);
            Assert.Throws<ArgumentOutOfRangeException>(() => plan.Evaluate(new float2(960), 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => plan.Evaluate(new float2(float.NaN), 0, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => plan.Evaluate(0, new float2(float.PositiveInfinity), 3));
            Assert.That(plan.Wanted(0), Is.True); Assert.That(plan.Wanted(63), Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => WorldChunkPlan.Locate(new float2(float.NaN)));
        }
        [Test] public void VersionsAndConfigurationCannotCreateAmbiguousAddressesOrHysteresis()
        {
            Assert.Throws<ArgumentException>(() => new WorldChunkPlan("../v2"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldChunkPlan(loadRadius: 40, keepRadius: 20));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldChunkPlan(exitDelay: double.NaN));
            Assert.That(new WorldChunkPlan("v2").Address(0), Is.Not.EqualTo(new WorldChunkPlan().Address(0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WorldChunkPlan().Address(64));
        }
    }
}
