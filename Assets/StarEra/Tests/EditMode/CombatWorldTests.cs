using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class CombatWorldTests
    {
        [TestCase(ActorKind.Player, 100)]
        [TestCase(ActorKind.Enemy, 60)]
        [TestCase(ActorKind.Elite, 240)]
        public void ActorsSpawnAliveAtTheirAssignedPosition(ActorKind kind, int health)
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(kind, new float2(16, 20));
            var actor = world.GetActor(id);
            Assert.That(actor.Health, Is.EqualTo(health));
            Assert.That(actor.MaxHealth, Is.EqualTo(health));
            Assert.That(actor.Generation, Is.EqualTo(1u));
            Assert.That(actor.Position, Is.EqualTo(new float2(16, 20)));
            Assert.That(actor.SpawnPosition, Is.EqualTo(actor.Position));
            Assert.That(actor.Forward, Is.EqualTo(new float2(0, 1)));
        }

        [Test]
        public void ReadingAnActorCannotChangeWorldHealth()
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            var copy = world.GetActor(id);
            copy.Health = 0;
            Assert.That(world.GetActor(id).Health, Is.EqualTo(100));
        }

        [TestCase(ActorKind.Player, 6f)]
        [TestCase(ActorKind.Enemy, 2.5f)]
        [TestCase(ActorKind.Elite, 2f)]
        public void SixtyTicksCoverOneSecondOfMovement(ActorKind kind, float metres)
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(kind, new float2(16));
            for (ulong tick = 1; tick <= 60; tick++)
                world.Step(new CombatCommand { Tick = tick, ActorId = id, Move = new float2(1, 0) });
            Assert.That(world.GetActor(id).Position.x, Is.EqualTo(16 + metres).Within(0.002f));
            Assert.That(world.Tick, Is.EqualTo(60ul));
        }

        [TestCase(1f, 1f)]
        [TestCase(float.MaxValue, float.MaxValue)]
        public void DiagonalOrLargeInputCannotExceedMovementSpeed(float x, float z)
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            for (ulong tick = 1; tick <= 60; tick++)
                world.Step(new CombatCommand { Tick = tick, ActorId = id, Move = new float2(x, z) });
            Assert.That(math.distance(world.GetActor(id).Position, new float2(16)),
                Is.EqualTo(6).Within(0.002f));
        }

        [Test]
        public void MovementStopsAtTheArenaBoundary()
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(ActorKind.Player, new float2(126.99f, 1.01f));
            world.Step(new CombatCommand { Tick = 1, ActorId = id, Move = new float2(1, -1) });
            Assert.That(world.GetActor(id).Position, Is.EqualTo(new float2(127, 1)));
        }

        [Test]
        public void ReleasingMovementDoesNotDriftOrResetFacing()
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            world.Step(new CombatCommand { Tick = 1, ActorId = id, Move = new float2(1, 0), Aim = new float2(1, 0) });
            var moved = world.GetActor(id);
            world.Step(new CombatCommand { Tick = 2, ActorId = id });
            Assert.That(world.GetActor(id).Position, Is.EqualTo(moved.Position));
            Assert.That(world.GetActor(id).Forward, Is.EqualTo(new float2(1, 0)));
            Assert.That(world.GetActor(id).PreviousPosition, Is.EqualTo(moved.Position));
        }

        [Test]
        public void InvalidCommandsLeaveTheClockAndStateUntouched()
        {
            var world = new CombatWorld();
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            var invalid = new[]
            {
                new CombatCommand { Tick = 0, ActorId = id },
                new CombatCommand { Tick = 2, ActorId = id },
                new CombatCommand { Tick = 1, ActorId = 99 },
                new CombatCommand { Tick = 1, ActorId = id, Move = new float2(float.NaN, 0) },
                new CombatCommand { Tick = 1, ActorId = id, Aim = new float2(float.PositiveInfinity) },
                new CombatCommand { Tick = 1, ActorId = id, Buttons = (CommandButtons)128 }
            };
            foreach (var command in invalid)
            {
                Assert.That(() => world.Step(command), Throws.InstanceOf<ArgumentException>());
                Assert.That(world.Tick, Is.EqualTo(0ul));
                Assert.That(world.GetActor(id).Position, Is.EqualTo(new float2(16)));
                Assert.That(world.GetActor(id).Health, Is.EqualTo(100));
            }
        }

        [TestCase(float.NaN, 16f)]
        [TestCase(0f, 16f)]
        [TestCase(128f, 16f)]
        public void InvalidSpawnsDoNotConsumeAnIdentity(float x, float z)
        {
            var world = new CombatWorld();
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SpawnActor(ActorKind.Player, new float2(x, z)));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SpawnActor((ActorKind)99, new float2(16)));
            Assert.That(world.SpawnActor(ActorKind.Player, new float2(16)), Is.EqualTo(1));
        }
    }
}
