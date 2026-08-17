using System;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Mathematics;

namespace StarEra.Tests
{
    [TestFixture(false)]
    [TestFixture(true)]
    public class CombatLifetimeWorldTests
    {
        private readonly bool useDots;
        private ICombatWorld world;
        public CombatLifetimeWorldTests(bool useDots) => this.useDots = useDots;
        [SetUp] public void SetUp() => world = useDots ? (ICombatWorld)new DotsCombatWorld(4) : new CombatWorld();
        [TearDown] public void TearDown() => (world as IDisposable)?.Dispose();

        [Test]
        public void RepeatedJoinLeaveReusesSlotAndRejectsOldLife()
        {
            for (int index = 0; index < 4; index++) world.SpawnActor(ActorKind.Player, new float2(16 + index));
            for (int cycle = 0; cycle < 100; cycle++)
            {
                var old = world.GetActor(2);
                Assert.That(world.RetireActor(2, old.Generation), Is.True);
                Assert.That(world.RetireActor(2, old.Generation), Is.False);
                Assert.That(world.GetActor(2).Retired, Is.True);
                int id = world.SpawnActor(ActorKind.Player, new float2(32));
                Assert.That(id, Is.EqualTo(2));
                var expected = CombatSpawn.Create(2, ActorKind.Player, new float2(32));
                expected.Generation = old.Generation + 1;
                Assert.That(world.GetActor(id), Is.EqualTo(expected));
                Assert.That(world.RetireActor(id, old.Generation), Is.False);
                Assert.That(world.Actors.Count, Is.EqualTo(4));
                if (world is DotsCombatWorld dots) Assert.That(dots.EntityCount, Is.EqualTo(4));
                world.Step(world.Tick + 1, Array.Empty<CombatCommand>());
            }
        }

        [Test]
        public void RetiredNearestPlayerIsNotAnAiTarget()
        {
            int retired = world.SpawnActor(ActorKind.Player, new float2(16));
            world.SpawnActor(ActorKind.Player, new float2(20, 16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(18, 16));
            Assert.That(world.RetireActor(retired, 1), Is.True);
            world.Step(1, Array.Empty<CombatCommand>());
            Assert.That(world.GetActor(enemy).Forward, Is.EqualTo(new float2(1, 0)));
            Assert.That(world.GetActor(retired).Health, Is.EqualTo(100));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RetiringSourceOrTargetStopsPendingHit(bool retireSource)
        {
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 6; tick++) world.Step(tick, Duel(player, enemy, tick));
            Assert.That(world.RetireActor(retireSource ? player : enemy, 1), Is.True);
            world.Step(7, Array.Empty<CombatCommand>());
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(60));
            Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
            foreach (var value in world.Events) Assert.That(value.Kind, Is.Not.EqualTo(CombatEventKind.Hit));
        }

        [Test]
        public void NewTargetLifeCanBeHitByAnExistingAction()
        {
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 7; tick++) world.Step(tick, Duel(player, enemy, tick));
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(40));
            Assert.That(world.RetireActor(enemy, 1), Is.True);
            Assert.That(world.SpawnActor(ActorKind.Enemy, new float2(16, 17)), Is.EqualTo(enemy));
            world.Step(8, Duel(player, enemy, 8));
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(40));
            Assert.That(world.GetActor(enemy).Generation, Is.EqualTo(2));
            Assert.That(world.Events.Count, Is.EqualTo(1));
            Assert.That(world.Events[0].Kind, Is.EqualTo(CombatEventKind.Hit));
        }

        [Test]
        public void RetiredDeadEnemyNeverRespawns()
        {
            for (int index = 0; index < 3; index++) world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 7; tick++)
            {
                var commands = new CombatCommand[4];
                for (int index = 0; index < 4; index++) commands[index] = new CombatCommand
                {
                    ActorId = index + 1, Tick = tick, Aim = new float2(0, 1),
                    Buttons = index < 3 && tick == 1 ? CommandButtons.Attack : CommandButtons.None
                };
                world.Step(tick, commands);
            }
            Assert.That(world.GetActor(enemy).Health, Is.Zero);
            Assert.That(world.RetireActor(enemy, 1), Is.True);
            var retired = world.GetActor(enemy);
            for (ulong tick = 8; tick <= 610; tick++) world.Step(tick, Array.Empty<CombatCommand>());
            Assert.That(world.GetActor(enemy), Is.EqualTo(retired));
            Assert.That(world.Events, Is.Empty);
        }

        [Test]
        public void InvalidReuseOrRetiredCommandLeavesPublishedStateUntouched()
        {
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.That(world.RetireActor(id, 1), Is.True);
            var retired = world.GetActor(id);
            Assert.Throws<ArgumentOutOfRangeException>(() => world.SpawnActor(ActorKind.Player, new float2(float.NaN)));
            Assert.That(world.Actors.Count, Is.EqualTo(1));
            Assert.That(world.GetActor(id), Is.EqualTo(retired));
            Assert.Throws<ArgumentException>(() => world.Step(new CombatCommand { ActorId = id, Tick = 1 }));
            Assert.That(world.Tick, Is.Zero);
            Assert.That(world.GetActor(id), Is.EqualTo(retired));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.RetireActor(0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.RetireActor(2, 1));
            Assert.That(world.SpawnActor(ActorKind.Player, new float2(32)), Is.EqualTo(id));
            world.Step(new CombatCommand { ActorId = id, Tick = 1, Move = new float2(1, 0) });
            Assert.That(world.GetActor(id).Position.x, Is.EqualTo(32.1f).Within(0.0001f));
        }

        private static CombatCommand[] Duel(int player, int enemy, ulong tick) => new[]
        {
            new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(0, 1),
                Buttons = tick == 1 ? CommandButtons.Attack : CommandButtons.None },
            new CombatCommand { ActorId = enemy, Tick = tick }
        };
    }

    public class DotsLifetimeBoundaryTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void RetireWaitsForQueuedFrameJobAndCopyReader(int pending)
        {
            using var world = new DotsCombatWorld(1);
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            using var copy = new NativeArray<ActorState>(1, Allocator.TempJob);
            if (pending < 2)
            {
                world.QueueTick(1, Array.Empty<CombatCommand>());
                if (pending == 1) world.ScheduleQueuedTicks();
            }
            else world.ScheduleActorCopy(copy);
            try
            {
                Assert.Throws<InvalidOperationException>(() => world.RetireActor(id, 1));
                Assert.That(world.GetActor(id).Retired, Is.False);
            }
            finally
            {
                if (pending == 0) world.ScheduleQueuedTicks();
                world.Complete();
            }
            Assert.That(world.RetireActor(id, 1), Is.True);
            Assert.That(world.SpawnActor(ActorKind.Player, new float2(32)), Is.EqualTo(id));
            world.ScheduleActorCopy(copy).Complete();
            world.Complete();
            Assert.That(copy[0], Is.EqualTo(world.GetActor(id)));
            Assert.That(copy[0].Generation, Is.EqualTo(2));
        }

        [Test]
        public void DisposedWorldRejectsRetire()
        {
            var world = new DotsCombatWorld(1);
            int id = world.SpawnActor(ActorKind.Player, new float2(16));
            world.Dispose();
            Assert.Throws<ObjectDisposedException>(() => world.RetireActor(id, 1));
        }
    }
}
