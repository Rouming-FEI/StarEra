using System;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsShutdownTests
    {
        [Test]
        public void FrameworkWorldCleanupCanPrecedeFacadeDisposal()
        {
            using var world = new DotsCombatWorld(8);
            world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.That(world.IsCreated, Is.True);
            Unity.Entities.World ownedWorld = null;
            foreach (var candidate in Unity.Entities.World.All)
                if (candidate.Name == "StarEra Combat") ownedWorld = candidate;
            Assert.That(ownedWorld, Is.Not.Null);
            world.QueueTick(1, Array.Empty<CombatCommand>());
            world.ScheduleQueuedTicks();
            // Unity's default-world shutdown proxy also disposes independent Worlds.
            ownedWorld.Dispose();
            Assert.That(ownedWorld.IsCreated, Is.False);
            Assert.That(world.IsCreated, Is.False);
            Assert.Throws<ObjectDisposedException>(() => world.Complete());
            Assert.DoesNotThrow(world.Dispose);
            Assert.Throws<ObjectDisposedException>(() => world.GetActor(1));
        }
    }
}
