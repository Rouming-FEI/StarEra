using NUnit.Framework;
using System;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsCombatTests
    {
        [Test]
        public void SixtyTicksMoveTheEcsPlayerSixMetres()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            for (ulong tick = 1; tick <= 60; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick, Move = new float2(1, 0) });
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(22).Within(0.0001f));
        }

        [Test]
        public void InvalidSpawnDoesNotConsumeAnId()
        {
            using var world = new DotsCombatWorld(8);
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SpawnActor(ActorKind.Player, new float2(float.NaN, 16)));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SpawnActor((ActorKind)99, new float2(16)));
            Assert.That(world.EntityCount, Is.EqualTo(0));
            Assert.That(world.SpawnActor(ActorKind.Player, new float2(16)), Is.EqualTo(1));
        }

        [Test]
        public void CapacityAndDisposalCannotBeSilentlyIgnored()
        {
            var world = new DotsCombatWorld(1);
            world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.Throws<InvalidOperationException>(() => world.SpawnActor(ActorKind.Enemy, new float2(17)));
            world.Dispose();
            world.Dispose();
            Assert.Throws<ObjectDisposedException>(() => world.GetActor(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DotsCombatWorld(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DotsCombatWorld(1025));
        }

        [Test]
        public void SeparateWorldsDoNotShareTheirActors()
        {
            using var first = new DotsCombatWorld(8);
            using var second = new DotsCombatWorld(8);
            first.SpawnActor(ActorKind.Player, new float2(16));
            second.SpawnActor(ActorKind.Enemy, new float2(32));
            first.Dispose();
            Assert.That(second.EntityCount, Is.EqualTo(1));
            Assert.That(second.GetActor(1).Health, Is.EqualTo(60));
        }

        [Test]
        public void SpawnCreatesAnEcsEntityAndPublishedState()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.That(world.EntityCount, Is.EqualTo(1));
            Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
            Assert.That(world.GetActor(player).Generation, Is.EqualTo(1u));
        }
    }
}
