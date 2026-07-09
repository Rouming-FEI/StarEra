using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsReplayTests
    {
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
                        || expected.Amount != actual.Amount || expected.Kind != actual.Kind)
                        Assert.Fail($"Event order/value differs at tick {tick}, event {index}.");
                }
            }
        }

        private static void CompareActor(ActorState expected, ActorState actual, ulong tick)
        {
            bool same = expected.Id == actual.Id && expected.Kind == actual.Kind && expected.Generation == actual.Generation
                && expected.Health == actual.Health && expected.MaxHealth == actual.MaxHealth && expected.Action == actual.Action
                && expected.ComboIndex == actual.ComboIndex && expected.ActionSequence == actual.ActionSequence
                && expected.ActionStart == actual.ActionStart && expected.NextDodge == actual.NextDodge
                && expected.NextDash == actual.NextDash && expected.NextSlash == actual.NextSlash
                && expected.DeathTick == actual.DeathTick && expected.ComboExpires == actual.ComboExpires
                && expected.BufferedAttack == actual.BufferedAttack;
            if (!same) Assert.Fail($"Discrete state differs at tick {tick}, actor {expected.Id}: HP {expected.Health}/{actual.Health}, action {expected.Action}/{actual.Action}.");
            const float tolerance = 0.0001f;
            if (math.distance(expected.Position, actual.Position) > tolerance
                || math.distance(expected.PreviousPosition, actual.PreviousPosition) > tolerance
                || math.distance(expected.Forward, actual.Forward) > tolerance
                || math.distance(expected.MotionDirection, actual.MotionDirection) > tolerance
                || math.distance(expected.SpawnPosition, actual.SpawnPosition) > tolerance)
                Assert.Fail($"Pose differs at tick {tick}, actor {expected.Id}.");
        }
    }
}
