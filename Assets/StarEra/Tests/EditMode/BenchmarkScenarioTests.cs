using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class BenchmarkScenarioTests
    {
        [TestCase(200)]
        [TestCase(500)]
        public void ValidateCountAcceptsApprovedWorkloads(int count)
            => Assert.DoesNotThrow(() => BenchmarkScenario.ValidateCount(count));

        [Test]
        public void ValidateCountRejectsOtherWorkloads(
            [Values(-1, 0, 32, 199, 201, 499, 501, 1024)] int count)
            => Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.ValidateCount(count));

        [TestCase(200, 8)]
        [TestCase(500, 20)]
        public void LayoutHasApprovedKindsAndEightByFourGroups(int count, int elites)
        {
            var counts = new int[3];
            for (int index = 0; index < count; index++)
            {
                var kind = BenchmarkScenario.KindAt(count, index);
                counts[(int)kind]++;
                var position = BenchmarkScenario.PositionAt(count, index);
                Assert.That(math.all(math.isfinite(position)), Is.True);
                Assert.That(math.all(position >= 1) && math.all(position <= 127), Is.True);
                int group = index < 32 ? index : (index - 32) % 32;
                var centre = new float2(15 + 14 * (group % 8), 22 + 28 * (group / 8));
                if (index < 32)
                {
                    Assert.That(kind, Is.EqualTo(ActorKind.Player));
                    Assert.That(position, Is.EqualTo(centre));
                }
                else
                {
                    Assert.That(kind, Is.EqualTo(index >= count - elites ? ActorKind.Elite : ActorKind.Enemy));
                    Assert.That(math.distance(position, centre), Is.InRange(4.4999f, 6.0001f));
                    for (int prior = 32 + group; prior < index; prior += 32)
                        Assert.That(math.distance(position, BenchmarkScenario.PositionAt(count, prior)), Is.GreaterThan(0.01f));
                }
            }
            Assert.That(counts, Is.EqualTo(new[] { 32, count - 32 - elites, elites }));
        }

        [TestCase(-1)]
        [TestCase(200)]
        public void LayoutRejectsInvalidIndices(int index)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.KindAt(200, index));
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.PositionAt(200, index));
        }

        [Test]
        public void LayoutRejectsInvalidCountBeforeUse()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.KindAt(201, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.PositionAt(201, 0));
            var world = new CombatWorld();
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.Spawn(world, 201));
            Assert.That(world.Actors, Is.Empty);
        }

        [TestCase(200)]
        [TestCase(500)]
        public void SpawnUsesStableIdsAndTheSharedLayout(int count)
        {
            var world = new CombatWorld();
            BenchmarkScenario.Spawn(world, count);
            Assert.That(world.Actors.Count, Is.EqualTo(count));
            for (int index = 0; index < count; index++)
            {
                var actor = world.GetActor(index + 1);
                Assert.That(actor.Id, Is.EqualTo(index + 1));
                Assert.That(actor.Kind, Is.EqualTo(BenchmarkScenario.KindAt(count, index)));
                Assert.That(actor.Position, Is.EqualTo(BenchmarkScenario.PositionAt(count, index)));
                Assert.That(actor.Generation, Is.EqualTo(1));
                Assert.That(actor.Health, Is.EqualTo(actor.MaxHealth));
            }
        }

        [Test]
        public void SpawnRequiresAnEmptyWorld()
        {
            Assert.Throws<ArgumentNullException>(() => BenchmarkScenario.Spawn(null, 200));
            var world = new CombatWorld();
            world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.Throws<InvalidOperationException>(() => BenchmarkScenario.Spawn(world, 200));
            Assert.That(world.Actors.Count, Is.EqualTo(1));
        }

        [Test]
        public void CommandsRejectInvalidDestinationOrZeroTick()
        {
            Assert.Throws<ArgumentNullException>(() => BenchmarkScenario.FillCommands(424242, 1, null));
            foreach (int length in new[] { 0, 31, 33 })
                Assert.Throws<ArgumentException>(() => BenchmarkScenario.FillCommands(424242, 1, new CombatCommand[length]));
            Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkScenario.FillCommands(424242, 0, new CombatCommand[32]));
        }

        [Test]
        public void CommandsAlwaysRequestRespawnAndFollowTheActionPhases()
        {
            var commands = new CombatCommand[32];
            bool differentDirections = false;
            for (ulong tick = 1; tick <= 240; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                for (int player = 0; player < 32; player++)
                {
                    var command = commands[player];
                    ulong phase = (tick + (ulong)player * 7) % 240;
                    var action = phase == 1 || phase == 16 || phase == 36 ? CommandButtons.Attack
                        : phase == 90 ? CommandButtons.Dodge : phase == 150 ? CommandButtons.Dash
                        : phase == 200 ? CommandButtons.Slash : CommandButtons.None;
                    Assert.That(command.ActorId, Is.EqualTo(player + 1));
                    Assert.That(command.Tick, Is.EqualTo(tick));
                    Assert.That(command.Buttons, Is.EqualTo(CommandButtons.Respawn | action));
                    AssertDirection(command.Move);
                    AssertDirection(command.Aim);
                    differentDirections |= math.any(command.Move != command.Aim);
                }
            }
            Assert.That(differentDirections, Is.True);
        }

        [Test]
        public void CommandsAreIdenticalAcrossZeroToFourTickFramesAndReverseCalls()
        {
            const int ticks = 480;
            var expected = new CombatCommand[32 * ticks];
            var commands = new CombatCommand[32];
            for (ulong tick = 1; tick <= ticks; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                Array.Copy(commands, 0, expected, ((int)tick - 1) * 32, 32);
            }
            int[] partition = { 0, 4, 1, 0, 2, 3 };
            int next = 1, frame = 0;
            while (next <= ticks)
            {
                int count = Math.Min(partition[frame++ % partition.Length], ticks - next + 1);
                for (int step = 0; step < count; step++, next++)
                {
                    BenchmarkScenario.FillCommands(424242, (ulong)next, commands);
                    CompareCommands(expected, (next - 1) * 32, commands);
                }
            }
            for (int tick = ticks; tick >= 1; tick--)
            {
                BenchmarkScenario.FillCommands(424242, (ulong)tick, commands);
                CompareCommands(expected, (tick - 1) * 32, commands);
            }
        }

        [Test]
        public void CommandsSupportZeroSeedAndMixAllTickBits()
        {
            var low = new CombatCommand[32];
            var high = new CombatCommand[32];
            BenchmarkScenario.FillCommands(0, 1, low);
            BenchmarkScenario.FillCommands(0, (1ul << 32) + 1, high);
            bool changed = false;
            for (int index = 0; index < 32; index++)
                changed |= math.any(low[index].Move != high[index].Move)
                    || math.any(low[index].Aim != high[index].Aim);
            Assert.That(changed, Is.True, "The high 32 bits of tick must affect direction.");
            BenchmarkScenario.FillCommands(0, ulong.MaxValue, high);
            foreach (var command in high)
            {
                Assert.That(command.Tick, Is.EqualTo(ulong.MaxValue));
                AssertDirection(command.Move);
                AssertDirection(command.Aim);
            }
        }

        [Test]
        public void RespawnFlagPreservesLivingActionsAndTheExistingDeathDelay()
        {
            var commands = new CombatCommand[32];
            BenchmarkScenario.FillCommands(424242, 90, commands);
            var actor = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            var alive = ActorTick.Advance(actor, default, commands[0], true, default, 90).Actor;
            Assert.That(alive.Action, Is.EqualTo(ActionKind.Dodge));
            CombatRules.ApplyDamage(ref actor, actor.Health, 10);
            BenchmarkScenario.FillCommands(424242, 189, commands);
            var waiting = ActorTick.Advance(actor, default, commands[0], true, default, 189);
            Assert.That(waiting.Respawned, Is.False);
            Assert.That(waiting.Actor.Action, Is.EqualTo(ActionKind.Dead));
            BenchmarkScenario.FillCommands(424242, 190, commands);
            var respawned = ActorTick.Advance(actor, default, commands[0], true, default, 190);
            Assert.That(respawned.Respawned, Is.True);
            Assert.That(respawned.Actor.Action, Is.EqualTo(ActionKind.Idle));
        }

        [Test]
        public void LivingPlayerActuallyStartsTheComboAndSkills()
        {
            var world = new CombatWorld();
            world.SpawnActor(ActorKind.Player, new float2(64));
            var commands = new CombatCommand[32];
            var started = new Dictionary<ActionKind, ulong>();
            for (ulong tick = 1; tick <= 240; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                world.Step(commands[0]);
                foreach (var value in world.Events)
                    if (value.Kind == CombatEventKind.ActionStarted)
                        started.Add(world.GetActor(1).Action, tick);
            }
            Assert.That(started[ActionKind.Attack1], Is.EqualTo(1));
            Assert.That(started[ActionKind.Attack2], Is.EqualTo(21));
            Assert.That(started[ActionKind.Attack3], Is.EqualTo(43));
            Assert.That(started[ActionKind.Dodge], Is.EqualTo(90));
            Assert.That(started[ActionKind.Dash], Is.EqualTo(150));
            Assert.That(started[ActionKind.Slash], Is.EqualTo(200));
        }

        [TestCase(200)]
        [TestCase(500)]
        [Timeout(600000)]
        public void BenchmarkReplayMatchesEveryTickAndExercisesCombat(int count)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(count);
            BenchmarkScenario.Spawn(reference, count);
            BenchmarkScenario.Spawn(dots, count);
            var commands = new CombatCommand[32];
            var actions = new int[(int)ActionKind.Dead + 1];
            int hits = 0, deaths = 0, respawns = 0;
            for (ulong tick = 1; tick <= 4200; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                reference.Step(tick, commands);
                dots.Step(tick, commands);
                for (int id = 1; id <= count; id++)
                    DotsReplayTests.CompareActor(reference.GetActor(id), dots.GetActor(id), tick);
                CompareEvents(reference.Events, dots.Events, tick);
                foreach (var value in reference.Events)
                {
                    // Each iteration is one published tick, never classify a multi-tick frame by its final pose.
                    if (value.Kind == CombatEventKind.ActionStarted && value.Source <= 32)
                    {
                        var action = reference.GetActor(value.Source).Action;
                        if (action != ActionKind.Dead) actions[(int)action]++;
                    }
                    if (value.Kind == CombatEventKind.Hit) hits++;
                    if (value.Kind == CombatEventKind.Died) deaths++;
                    if (value.Kind == CombatEventKind.Respawned) respawns++;
                }
            }
            TestContext.WriteLine($"Benchmark seed=424242 layoutVersion=1 actors={count} ticks=4200 hits={hits} deaths={deaths} respawns={respawns}");
            for (var action = ActionKind.Attack1; action <= ActionKind.Slash; action++)
            {
                TestContext.WriteLine($"Benchmark action={action} count={actions[(int)action]}");
                Assert.That(actions[(int)action], Is.GreaterThan(0), $"No actual {action} start.");
            }
            Assert.That(hits, Is.GreaterThan(0));
            Assert.That(deaths, Is.GreaterThan(0));
            Assert.That(respawns, Is.GreaterThan(0));
        }

        private static void AssertDirection(float2 direction)
        {
            Assert.That(math.all(math.isfinite(direction)), Is.True);
            Assert.That(math.length(direction), Is.EqualTo(1).Within(0.00001f));
        }

        private static void CompareCommands(CombatCommand[] expected, int offset, CombatCommand[] actual)
        {
            for (int index = 0; index < 32; index++)
            {
                var command = expected[offset + index];
                Assert.That(actual[index].ActorId, Is.EqualTo(command.ActorId));
                Assert.That(actual[index].Tick, Is.EqualTo(command.Tick));
                Assert.That(actual[index].Move, Is.EqualTo(command.Move));
                Assert.That(actual[index].Aim, Is.EqualTo(command.Aim));
                Assert.That(actual[index].Buttons, Is.EqualTo(command.Buttons));
            }
        }

        private static void CompareEvents(IReadOnlyList<CombatEvent> expected,
            IReadOnlyList<CombatEvent> actual, ulong tick)
        {
            Assert.That(actual.Count, Is.EqualTo(expected.Count), $"Event count at tick {tick}");
            for (int index = 0; index < expected.Count; index++)
            {
                var left = expected[index];
                var right = actual[index];
                if (left.Tick != right.Tick || left.Kind != right.Kind || left.Source != right.Source
                    || left.Target != right.Target || left.Amount != right.Amount
                    || left.SourceGeneration != right.SourceGeneration || left.TargetGeneration != right.TargetGeneration)
                    Assert.Fail($"Event mismatch at tick {tick}, event {index}.");
            }
        }
    }
}
