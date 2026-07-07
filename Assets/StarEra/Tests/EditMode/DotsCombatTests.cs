using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsCombatTests
    {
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
