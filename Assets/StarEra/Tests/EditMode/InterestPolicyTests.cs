using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class InterestPolicyTests
    {
        private InterestPolicy policy = InterestPolicy.Default;
        private static ActorState Actor(float2 position) => new ActorState
            { Id = 1, Generation = 1, Health = 100, Position = position, PreviousPosition = position };

        [Test]
        public void NearAndCombatGroupsRemainFastWhileFarIdleAndHiddenGroupsSlowDown()
        {
            Assert.That(policy.Interval(new int2(0), InterestActivity.Stationary, new float2(8), new float2(1, 0)), Is.EqualTo(1));
            Assert.That(policy.Interval(new int2(4, 0), InterestActivity.Moving, new float2(8), new float2(1, 0)), Is.EqualTo(3));
            Assert.That(policy.Interval(new int2(4, 0), InterestActivity.Stationary, new float2(8), new float2(1, 0)), Is.EqualTo(12));
            Assert.That(policy.Interval(new int2(4, 0), InterestActivity.Stationary, new float2(8), new float2(-1, 0)), Is.EqualTo(24));
            Assert.That(policy.Interval(new int2(4, 0), InterestActivity.Combat, new float2(8), new float2(-1, 0)), Is.EqualTo(1));
            Assert.That(policy.Interval(new int2(4, 0), InterestActivity.Stationary, new float2(8), float2.zero), Is.EqualTo(12),
                "Unknown facing must conservatively count as visible.");
        }

        [Test]
        public void AnOwnersExpandedCellIsAlwaysNearEvenAtTheHysteresisBoundary()
        {
            foreach (float x in new[] { -2f, 0f, 16f, 18f })
                Assert.That(policy.Interval(new int2(0), InterestActivity.Stationary,
                    new float2(x, x), new float2(-1)), Is.EqualTo(1));
            Assert.That(policy.Interval(new int2(3, 0), InterestActivity.Stationary,
                new float2(8), new float2(0.3f, 1)), Is.EqualTo(12), "View-cone intersection is conservative.");
        }

        [Test]
        public void PositiveAgeEventuallyCrossesTheThresholdAndCannotOverflow()
        {
            Assert.That(InterestPolicy.ScalePriority(1, 12), Is.EqualTo(5));
            Assert.That(InterestPolicy.ScalePriority(11, 12), Is.LessThan(60));
            Assert.That(InterestPolicy.ScalePriority(12, 12), Is.EqualTo(60));
            Assert.That(InterestPolicy.ScalePriority(0, 24), Is.GreaterThan(0));
            Assert.That(InterestPolicy.ScalePriority(int.MaxValue, 1), Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void TileBordersAndMovementHoldAvoidRegroupingOnEachBoundaryCrossing()
        {
            var state = default(InterestGroupState);
            var actor = Actor(new float2(15, 8));
            policy.UpdateGroup(actor, 1, ref state);
            Assert.That(state.Tile, Is.EqualTo(new int2(0)));
            actor.Position.x = 17;
            policy.UpdateGroup(actor, 20, ref state);
            Assert.That(state.Tile, Is.EqualTo(new int2(0)));
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Moving));
            actor.PreviousPosition = actor.Position;
            policy.UpdateGroup(actor, 49, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Moving));
            policy.UpdateGroup(actor, 50, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Stationary));
            actor.Position.x = 18.1f;
            policy.UpdateGroup(actor, 51, ref state);
            Assert.That(state.Tile, Is.EqualTo(new int2(1, 0)));
            actor.Position.x = 15;
            actor.PreviousPosition = actor.Position;
            policy.UpdateGroup(actor, 100, ref state);
            Assert.That(state.Tile, Is.EqualTo(new int2(1, 0)));
        }

        [Test]
        public void HealthActionsAndNewLivesBoostTheGroupWithoutKeepingStaleIdentity()
        {
            var state = default(InterestGroupState);
            var actor = Actor(new float2(80));
            policy.UpdateGroup(actor, 1, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Combat));
            policy.UpdateGroup(actor, 13, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Stationary));
            actor.Health--;
            policy.UpdateGroup(actor, 14, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Combat));
            actor.ActionSequence++;
            policy.UpdateGroup(actor, 40, ref state);
            Assert.That(state.Activity, Is.EqualTo(InterestActivity.Combat));
            actor.Generation++;
            actor.Position = actor.PreviousPosition = new float2(300);
            policy.UpdateGroup(actor, 60, ref state);
            Assert.That(state.Generation, Is.EqualTo(2));
            Assert.That(state.Tile, Is.EqualTo(new int2(18)));
            Assert.Throws<ArgumentOutOfRangeException>(() => policy.UpdateGroup(actor, 59, ref state));
        }

        [Test]
        public void InvalidConfigurationAndActorCannotEnterTheScheduler()
        {
            foreach (int value in new[] { 0, 121 })
            { var invalid = policy; invalid.StationaryInterval = value; Assert.Throws<ArgumentOutOfRangeException>(invalid.Validate); }
            var bad = policy; bad.CellSize = float.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(bad.Validate);
            bad = policy; bad.Border = bad.CellSize;
            Assert.Throws<ArgumentOutOfRangeException>(bad.Validate);
            var actor = Actor(new float2(float.NaN));
            var state = default(InterestGroupState);
            Assert.Throws<ArgumentException>(() => policy.UpdateGroup(actor, 1, ref state));
        }
    }
}
