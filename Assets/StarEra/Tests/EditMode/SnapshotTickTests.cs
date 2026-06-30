using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class SnapshotTickTests
    {
        [Test]
        public void OneTickCanMoveTwoPlayersIndependently()
        {
            var world = new CombatWorld();
            int first = world.SpawnActor(ActorKind.Player, new float2(16));
            int second = world.SpawnActor(ActorKind.Player, new float2(32));
            world.Step(1, new[] {
                new CombatCommand { ActorId = first, Tick = 1, Move = new float2(1, 0) },
                new CombatCommand { ActorId = second, Tick = 1, Move = new float2(0, 1) } });
            Assert.That(world.GetActor(first).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(world.GetActor(second).Position.y, Is.EqualTo(32.1f).Within(0.0001f));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void InvalidBatchDoesNotPartlyApplyItsFirstCommand(int failure)
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            var first = new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) };
            var bad = new CombatCommand { ActorId = player, Tick = 1 };
            if (failure == 1) bad.Move = new float2(float.NaN, 0);
            if (failure == 2) bad.Tick = 2;
            if (failure == 3) bad.ActorId = 999;
            Assert.Catch<ArgumentException>(() => world.Step(1, new[] { first, bad }));
            Assert.That(world.Tick, Is.EqualTo(0ul));
            Assert.That(world.GetActor(player).Position, Is.EqualTo(new float2(16)));
            Assert.That(world.Events.Count, Is.EqualTo(0));
            world.Step(first);
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
        }

        [Test]
        public void EmptyBatchStillAdvancesEnemyAi()
        {
            var world = new CombatWorld();
            world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(26, 16));
            world.Step(1, Array.Empty<CombatCommand>());
            Assert.That(world.Tick, Is.EqualTo(1ul));
            Assert.That(world.GetActor(enemy).Position.x, Is.LessThan(26));
            Assert.Throws<ArgumentNullException>(() => world.Step(2, null));
            Assert.That(world.Tick, Is.EqualTo(1ul));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EnemyAcquisitionReadsTheBeginningOfTheTick(bool playerFirst)
        {
            var world = new CombatWorld();
            int player, enemy;
            if (playerFirst)
            {
                player = world.SpawnActor(ActorKind.Player, new float2(16));
                enemy = world.SpawnActor(ActorKind.Enemy, new float2(34.05f, 16));
            }
            else
            {
                enemy = world.SpawnActor(ActorKind.Enemy, new float2(34.05f, 16));
                player = world.SpawnActor(ActorKind.Player, new float2(16));
            }
            world.Step(new CombatCommand { ActorId = player, Tick = 1,
                Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(world.GetActor(enemy).Position.x, Is.EqualTo(34.05f).Within(0.0001f));
            world.Step(new CombatCommand { ActorId = player, Tick = 2 });
            Assert.That(world.GetActor(enemy).Position.x, Is.LessThan(34.05f));
        }
    }
}
