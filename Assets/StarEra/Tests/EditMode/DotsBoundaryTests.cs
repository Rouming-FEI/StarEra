using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsBoundaryTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void InvalidBatchPreservesPublishedStateAndAllowsRetry(int failure)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int first = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            int second = SpawnBoth(reference, dots, ActorKind.Player, new float2(32));
            StepBoth(reference, dots, 1, new CombatCommand { ActorId = first, Tick = 1, Buttons = CommandButtons.Attack });
            var beforeActors = reference.Actors.ToArray();
            var beforeEvents = reference.Events.ToArray();
            var valid = new CombatCommand { ActorId = second, Tick = 2, Move = new float2(1, 0) };
            var invalid = new CombatCommand { ActorId = first, Tick = 2 };
            switch (failure)
            {
                case 0: invalid.ActorId = second; break;
                case 1: invalid.Move = new float2(float.NaN, 0); break;
                case 2: invalid.Tick = 3; break;
                case 3: invalid.ActorId = 999; break;
                case 4: invalid.Buttons = (CommandButtons)128; break;
                case 5: invalid.Aim = new float2(float.PositiveInfinity, 0); break;
            }
            Assert.Catch<ArgumentException>(() => reference.Step(2, new[] { valid, invalid }));
            Assert.Catch<ArgumentException>(() => dots.QueueTick(2, new[] { valid, invalid }));
            Assert.That(reference.Tick, Is.EqualTo(1ul));
            Assert.That(dots.Tick, Is.EqualTo(1ul));
            Assert.That(dots.ScheduledTick, Is.EqualTo(1ul));
            Assert.That(reference.Actors, Is.EqualTo(beforeActors));
            Assert.That(dots.Actors, Is.EqualTo(beforeActors));
            Assert.That(reference.Events, Is.EqualTo(beforeEvents));
            Assert.That(dots.Events, Is.EqualTo(beforeEvents));
            reference.Step(2, new[] { valid });
            dots.QueueTick(2, new[] { valid });
            dots.ScheduleQueuedTicks();
            dots.Complete();
            AssertStatesSame(reference, dots);
            Assert.That(dots.Events, Is.EqualTo(reference.Events));
            Assert.That(dots.GetActor(second).Position.x, Is.EqualTo(32.1f).Within(0.0001f));
        }

        [Test]
        public void RejectedQueuedTickPreservesEarlierCommandsAndCanBeRetried()
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int first = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            int second = SpawnBoth(reference, dots, ActorKind.Player, new float2(32));
            var one = new CombatCommand { ActorId = first, Tick = 1, Move = new float2(1, 0) };
            var two = new CombatCommand { ActorId = second, Tick = 2, Move = new float2(0, 1) };
            dots.QueueTick(1, new[] { one });
            Assert.Throws<ArgumentException>(() => dots.QueueTick(2, new[] { two, two }));
            Assert.That(dots.Tick, Is.EqualTo(0ul));
            Assert.That(dots.ScheduledTick, Is.EqualTo(1ul));
            Assert.That(dots.GetActor(first).Position, Is.EqualTo(new float2(16)));
            dots.QueueTick(2, new[] { two });
            dots.ScheduleQueuedTicks();
            dots.Complete();
            reference.Step(1, new[] { one });
            reference.Step(2, new[] { two });
            AssertStatesSame(reference, dots);
            Assert.That(dots.GetActor(first).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(dots.GetActor(second).Position.y, Is.EqualTo(32.1f).Within(0.0001f));
        }

        [Test]
        public void LowerStableIdReceivesSameTickLethalHitDespiteReversedCommands()
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int first = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            int second = SpawnBoth(reference, dots, ActorKind.Player, new float2(16.5f, 16));
            int enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 27; tick++)
            {
                var buttons = tick == 1 || tick == 21 ? CommandButtons.Attack : CommandButtons.None;
                StepBoth(reference, dots, tick,
                    new CombatCommand { ActorId = second, Tick = tick, Aim = new float2(0, 1), Buttons = buttons },
                    new CombatCommand { ActorId = enemy, Tick = tick },
                    new CombatCommand { ActorId = first, Tick = tick, Aim = new float2(0, 1), Buttons = buttons });
                if (tick == 7) Assert.That(dots.GetActor(enemy).Health, Is.EqualTo(20));
            }
            Assert.That(dots.GetActor(enemy).Health, Is.EqualTo(0));
            Assert.That(dots.GetActor(enemy).DeathTick, Is.EqualTo(27ul));
            Assert.That(dots.Events.Select(value => value.Kind),
                Is.EqualTo(new[] { CombatEventKind.Hit, CombatEventKind.Died }));
            Assert.That(dots.Events.Select(value => value.Source), Is.EqualTo(new[] { first, first }));
            Assert.That(dots.Events[0].Target, Is.EqualTo(enemy));
            Assert.That(dots.Events[0].Amount, Is.EqualTo(20));
        }

        [TestCase(1, 19, 100)]
        [TestCase(2, 20, 88)]
        public void DodgeImmunityIncludesItsLastTickAndExcludesTheNext(int attackStart, int hitTick, int health)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int player = SpawnBoth(reference, dots, ActorKind.Player, new float2(127, 16));
            int enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(126, 16));
            for (ulong tick = 1; tick <= (ulong)hitTick; tick++)
                StepBoth(reference, dots, tick,
                    new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(1, 0),
                        Move = tick == 8 ? new float2(1, 0) : float2.zero,
                        Buttons = tick == 8 ? CommandButtons.Dodge : CommandButtons.None },
                    new CombatCommand { ActorId = enemy, Tick = tick, Aim = new float2(1, 0),
                        Buttons = tick == (ulong)attackStart ? CommandButtons.Attack : CommandButtons.None });
            Assert.That(dots.GetActor(player).Position, Is.EqualTo(new float2(127, 16)));
            Assert.That(dots.GetActor(player).Health, Is.EqualTo(health));
            Assert.That(dots.Events.Count, Is.EqualTo(health == 100 ? 0 : 1));
            if (health != 100)
            {
                Assert.That(dots.Events[0].Kind, Is.EqualTo(CombatEventKind.Hit));
                Assert.That(dots.Events[0].Tick, Is.EqualTo((ulong)hitTick));
                Assert.That(dots.Events[0].Amount, Is.EqualTo(12));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EnemyAcquisitionReadsSnapshotRegardlessOfSpawnOrder(bool playerFirst)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int player, enemy;
            if (playerFirst)
            {
                player = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
                enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(34.05f, 16));
            }
            else
            {
                enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(34.05f, 16));
                player = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            }
            StepBoth(reference, dots, 1,
                new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) });
            Assert.That(dots.GetActor(player).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(dots.GetActor(enemy).Position.x, Is.EqualTo(34.05f));
            StepBoth(reference, dots, 2, new CombatCommand { ActorId = player, Tick = 2 });
            Assert.That(dots.GetActor(enemy).Position.x, Is.LessThan(34.05f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EquidistantPlayersSelectTheLowerStableId(bool firstOnRight)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            SpawnBoth(reference, dots, ActorKind.Player, new float2(firstOnRight ? 20 : 16, 16));
            SpawnBoth(reference, dots, ActorKind.Player, new float2(firstOnRight ? 16 : 20, 16));
            int enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(18, 16));
            StepBoth(reference, dots, 1);
            Assert.That(dots.GetActor(enemy).Forward, Is.EqualTo(new float2(firstOnRight ? 1 : -1, 0)));
            Assert.That(dots.GetActor(enemy).Action, Is.EqualTo(ActionKind.EnemyAttack));
        }

        [TestCase(18f, true)]
        [TestCase(18.0001f, false)]
        public void AcquisitionRadiusIncludesTheBoundaryAndRejectsOutside(float distance, bool acquired)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            float initialX = 16 + distance;
            int enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(initialX, 16));
            StepBoth(reference, dots, 1);
            Assert.That(dots.GetActor(enemy).Position.x < initialX, Is.EqualTo(acquired));
        }

        [TestCase(2.4f, 40)]
        [TestCase(2.4002f, 60)]
        public void MeleeReachKeepsDiscreteHitResultsAtTheBoundary(float distance, int health)
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int player = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            int enemy = SpawnBoth(reference, dots, ActorKind.Enemy, new float2(16, 16 + distance));
            for (ulong tick = 1; tick <= 7; tick++)
                StepBoth(reference, dots, tick,
                    new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(0, 1),
                        Buttons = tick == 1 ? CommandButtons.Attack : CommandButtons.None },
                    new CombatCommand { ActorId = enemy, Tick = tick });
            Assert.That(dots.GetActor(enemy).Health, Is.EqualTo(health));
            Assert.That(dots.Events.Count, Is.EqualTo(health == 40 ? 1 : 0));
        }

        [Test]
        public void TwoPlayersClampIndependentlyAtOppositeMapBoundaries()
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int first = SpawnBoth(reference, dots, ActorKind.Player, new float2(126.99f, 1.01f));
            int second = SpawnBoth(reference, dots, ActorKind.Player, new float2(1.01f, 126.99f));
            StepBoth(reference, dots, 1,
                new CombatCommand { ActorId = second, Tick = 1, Move = new float2(-1, 1) },
                new CombatCommand { ActorId = first, Tick = 1, Move = new float2(1, -1) });
            Assert.That(dots.GetActor(first).Position, Is.EqualTo(new float2(127, 1)));
            Assert.That(dots.GetActor(second).Position, Is.EqualTo(new float2(1, 127)));
        }

        [Test]
        public void FourTickFrameRetainsOrderedHitAndDeathEvents()
        {
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(8);
            int player = SpawnBoth(reference, dots, ActorKind.Player, new float2(16));
            for (int index = 0; index < 4; index++)
                SpawnBoth(reference, dots, ActorKind.Elite, new float2(16, 17));
            for (ulong tick = 1; tick <= 16; tick++) StepBoth(reference, dots, tick, EliteCommands(tick));
            var expectedEvents = new List<CombatEvent>();
            for (ulong tick = 17; tick <= 20; tick++)
            {
                var commands = EliteCommands(tick);
                reference.Step(tick, commands);
                expectedEvents.AddRange(reference.Events);
                dots.QueueTick(tick, commands);
            }
            dots.ScheduleQueuedTicks();
            Assert.That(dots.Tick, Is.EqualTo(16ul));
            Assert.That(dots.GetActor(player).Health, Is.EqualTo(100));
            dots.Complete();
            AssertStatesSame(reference, dots);
            Assert.That(dots.Events, Is.EqualTo(expectedEvents));
            Assert.That(dots.GetActor(player).Health, Is.EqualTo(0));
            Assert.That(dots.GetActor(player).DeathTick, Is.EqualTo(20ul));
            Assert.That(dots.Events.Select(value => value.Source), Is.EqualTo(new[] { 2, 3, 4, 5, 5 }));
            Assert.That(dots.Events.Select(value => value.Tick), Is.EqualTo(new[] { 19ul, 19ul, 19ul, 20ul, 20ul }));
            Assert.That(dots.Events.Last().Kind, Is.EqualTo(CombatEventKind.Died));
        }

        private static CombatCommand[] EliteCommands(ulong tick)
        {
            var commands = new CombatCommand[5];
            commands[0] = new CombatCommand { ActorId = 1, Tick = tick };
            for (int index = 1; index < commands.Length; index++)
            {
                ulong start = index == 4 ? 2ul : 1ul;
                commands[index] = new CombatCommand { ActorId = index + 1, Tick = tick,
                    Aim = new float2(0, -1), Buttons = tick == start ? CommandButtons.Attack : CommandButtons.None };
            }
            return commands;
        }

        private static int SpawnBoth(CombatWorld reference, DotsCombatWorld dots, ActorKind kind, float2 position)
        {
            int id = reference.SpawnActor(kind, position);
            Assert.That(dots.SpawnActor(kind, position), Is.EqualTo(id));
            return id;
        }

        private static void StepBoth(CombatWorld reference, DotsCombatWorld dots, ulong tick,
            params CombatCommand[] commands)
        {
            reference.Step(tick, commands);
            dots.Step(tick, commands);
            AssertStatesSame(reference, dots);
            Assert.That(dots.Events, Is.EqualTo(reference.Events), $"Events differ at tick {tick}.");
        }

        private static void AssertStatesSame(CombatWorld reference, DotsCombatWorld dots)
        {
            Assert.That(dots.Tick, Is.EqualTo(reference.Tick));
            Assert.That(dots.Actors.Count, Is.EqualTo(reference.Actors.Count));
            foreach (var actor in reference.Actors)
                DotsReplayTests.CompareActor(actor, dots.GetActor(actor.Id), reference.Tick);
        }
    }
}
