using System;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    [TestFixture(false)] [TestFixture(true)]
    public class CombatEventLifetimeTests
    {
        private readonly bool dots;
        public CombatEventLifetimeTests(bool dots) => this.dots = dots;

        [Test]
        public void EventsCaptureBothLivesAtProductionAndRespawnUsesNewGeneration()
        {
            ICombatWorld world = dots ? (ICombatWorld)new DotsCombatWorld(4) : new CombatWorld();
            try
            {
                for (int index = 0; index < 3; index++) world.SpawnActor(ActorKind.Player, new float2(16));
                int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
                Assert.That(world.RetireActor(1, 1), Is.True);
                Assert.That(world.SpawnActor(ActorKind.Player, new float2(16)), Is.EqualTo(1));
                Assert.That(world.RetireActor(enemy, 1), Is.True);
                Assert.That(world.SpawnActor(ActorKind.Enemy, new float2(16, 17)), Is.EqualTo(enemy));
                for (ulong tick = 1; tick <= 7; tick++)
                {
                    var commands = new CombatCommand[4];
                    for (int index = 0; index < 4; index++) commands[index] = new CombatCommand
                    {
                        ActorId = index + 1, Tick = tick, Aim = new float2(0, 1),
                        Buttons = tick == 1 && index < 3 ? CommandButtons.Attack : CommandButtons.None
                    };
                    world.Step(tick, commands);
                    foreach (var value in world.Events)
                    {
                        Assert.That(value.SourceGeneration, Is.EqualTo(value.Source == 1 ? 2u : 1u));
                        Assert.That(value.TargetGeneration, Is.EqualTo(value.Target == 1 || value.Target == enemy ? 2u : 1u));
                    }
                }
                Assert.That(world.GetActor(enemy).Health, Is.Zero);
                var death = world.Events[world.Events.Count - 1];
                Assert.That(death.Kind, Is.EqualTo(CombatEventKind.Died));
                Assert.That(death.TargetGeneration, Is.EqualTo(2));
                for (ulong tick = 8; tick <= 607; tick++) world.Step(tick, Array.Empty<CombatCommand>());
                Assert.That(world.Events.Count, Is.EqualTo(1));
                var respawn = world.Events[0];
                Assert.That(respawn.Kind, Is.EqualTo(CombatEventKind.Respawned));
                Assert.That(respawn.Source, Is.Zero);
                Assert.That(respawn.SourceGeneration, Is.Zero);
                Assert.That(respawn.TargetGeneration, Is.EqualTo(3));
                Assert.That(death.TargetGeneration, Is.EqualTo(2), "Historical events cannot inherit a later life.");
            }
            finally { (world as IDisposable)?.Dispose(); }
        }
    }
}
