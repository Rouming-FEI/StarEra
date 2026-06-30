using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class SnapshotTickTests
    {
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
