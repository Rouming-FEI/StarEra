using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsReplayTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void ReplayComparisonRejectsRetiredDifference(bool retireExpected)
        {
            var expected = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            var actual = expected;
            if (retireExpected) expected.Retired = true;
            else actual.Retired = true;
            Assert.Throws<AssertionException>(() => CompareActor(expected, actual, 1));
        }

        [Test]
        public void ReplayComparisonRejectsNonFinitePose(
            [Values(float.NaN, float.PositiveInfinity, float.NegativeInfinity)] float value,
            [Values(0, 1, 2, 3, 4)] int field,
            [Values(false, true)] bool changeExpected)
        {
            var expected = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            var actual = expected;
            var invalid = expected;
            var pose = new float2(value, 16);
            switch (field)
            {
                case 0: invalid.Position = pose; break;
                case 1: invalid.PreviousPosition = pose; break;
                case 2: invalid.Forward = pose; break;
                case 3: invalid.MotionDirection = pose; break;
                case 4: invalid.SpawnPosition = pose; break;
            }
            if (changeExpected) expected = invalid;
            else actual = invalid;
            Assert.Throws<AssertionException>(() => CompareActor(expected, actual, 1));
        }

        [TestCase(200, 8)]
        [TestCase(500, 20)]
        public void RecordedBattleMatchesEveryTick(int count, int elites)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(count);
            var random = new Unity.Mathematics.Random(424242);
            for (int index = 0; index < count; index++)
            {
                var kind = index < 32 ? ActorKind.Player : index >= count - elites ? ActorKind.Elite : ActorKind.Enemy;
                var position = new float2(56 + index % 20, 56 + index / 20);
                Assert.That(dots.SpawnActor(kind, position), Is.EqualTo(reference.SpawnActor(kind, position)));
            }
            var commands = new CombatCommand[32];
            var actionCounts = new int[(int)ActionKind.Dead + 1];
            int deathCount = 0, respawnCount = 0;
            for (ulong tick = 1; tick <= 1200; tick++)
            {
                for (int player = 0; player < commands.Length; player++)
                {
                    var actor = reference.GetActor(player + 1);
                    ulong phase = (tick + (ulong)player * 7) % 240;
                    var buttons = actor.Health == 0 ? CommandButtons.Respawn : phase == 1 || phase == 16 || phase == 36
                        ? CommandButtons.Attack : phase == 90 ? CommandButtons.Dodge : phase == 150 ? CommandButtons.Dash
                        : phase == 200 ? CommandButtons.Slash : CommandButtons.None;
                    commands[player] = new CombatCommand { ActorId = player + 1, Tick = tick,
                        Move = random.NextFloat2Direction(), Aim = random.NextFloat2Direction(), Buttons = buttons };
                }
                reference.Step(tick, commands);
                dots.Step(tick, commands);
                for (int index = 0; index < count; index++) CompareActor(reference.GetActor(index + 1), dots.GetActor(index + 1), tick);
                if (reference.Events.Count != dots.Events.Count) Assert.Fail($"Event count differs at tick {tick}.");
                for (int index = 0; index < reference.Events.Count; index++)
                {
                    var expected = reference.Events[index];
                    var actual = dots.Events[index];
                    if (expected.Tick != actual.Tick || expected.Source != actual.Source || expected.Target != actual.Target
                        || expected.Amount != actual.Amount || expected.Kind != actual.Kind
                        || expected.SourceGeneration != actual.SourceGeneration || expected.TargetGeneration != actual.TargetGeneration)
                        Assert.Fail($"Event order/value differs at tick {tick}, event {index}.");
                    if (expected.Kind == CombatEventKind.ActionStarted)
                        actionCounts[(int)reference.GetActor(expected.Source).Action]++;
                    if (expected.Kind == CombatEventKind.Died) deathCount++;
                    if (expected.Kind == CombatEventKind.Respawned) respawnCount++;
                }
            }
            TestContext.WriteLine($"Replay seed=424242 actors={count} ticks=1200 deaths={deathCount} respawns={respawnCount}");
            foreach (var action in new[] { ActionKind.Attack1, ActionKind.Attack2, ActionKind.Attack3,
                ActionKind.Dodge, ActionKind.Dash, ActionKind.Slash })
            {
                TestContext.WriteLine($"Replay action={action} count={actionCounts[(int)action]}");
                Assert.That(actionCounts[(int)action], Is.GreaterThan(0), $"Replay did not exercise {action}.");
            }
            Assert.That(deathCount, Is.GreaterThan(0), "Replay did not exercise death.");
            Assert.That(respawnCount, Is.GreaterThan(0), "Replay did not exercise respawn.");
        }

        internal static void CompareActor(ActorState expected, ActorState actual, ulong tick)
        {
            bool same = expected.Id == actual.Id && expected.Kind == actual.Kind && expected.Generation == actual.Generation
                && expected.Health == actual.Health && expected.MaxHealth == actual.MaxHealth && expected.Action == actual.Action
                && expected.ComboIndex == actual.ComboIndex && expected.ActionSequence == actual.ActionSequence
                && expected.ActionStart == actual.ActionStart && expected.NextDodge == actual.NextDodge
                && expected.NextDash == actual.NextDash && expected.NextSlash == actual.NextSlash
                && expected.DeathTick == actual.DeathTick && expected.ComboExpires == actual.ComboExpires
                && expected.BufferedAttack == actual.BufferedAttack && expected.Retired == actual.Retired;
            if (!same) Assert.Fail($"Discrete state differs at tick {tick}, actor {expected.Id}: HP {expected.Health}/{actual.Health}, action {expected.Action}/{actual.Action}.");
            if (!FinitePose(expected) || !FinitePose(actual))
                Assert.Fail($"Non-finite pose at tick {tick}, actor {expected.Id}.");
            const float tolerance = 0.0001f;
            if (math.distance(expected.Position, actual.Position) > tolerance
                || math.distance(expected.PreviousPosition, actual.PreviousPosition) > tolerance
                || math.distance(expected.Forward, actual.Forward) > tolerance
                || math.distance(expected.MotionDirection, actual.MotionDirection) > tolerance
                || math.distance(expected.SpawnPosition, actual.SpawnPosition) > tolerance)
                Assert.Fail($"Pose differs at tick {tick}, actor {expected.Id}.");
        }

        private static bool FinitePose(ActorState actor)
            => math.all(math.isfinite(actor.Position)) && math.all(math.isfinite(actor.PreviousPosition))
                && math.all(math.isfinite(actor.Forward)) && math.all(math.isfinite(actor.MotionDirection))
                && math.all(math.isfinite(actor.SpawnPosition));
    }
}
