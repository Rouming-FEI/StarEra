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
    }
}
