using NUnit.Framework;
using System;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsCombatTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void HitKeyIndexRetainsLiveEntriesAcrossAdjacentExpirations(int cause)
        {
            using var cache = new HitCache(7, false);
            for (int attacker = 1; attacker <= 5; attacker++)
            {
                var key = cache.Key(attacker, attacker == 1 || attacker == 4 ? 6 : 7);
                Assert.That(cache.Hits.Add(key), Is.True);
                cache.Keys.AddNoResize(key);
            }
            int setCapacity = cache.Hits.Capacity, indexCapacity = cache.Keys.Capacity;
            if (cause == 4)
            {
                var target = cache.States[6];
                target.Generation++;
                cache.States[6] = target;
            }
            else foreach (int id in new[] { 2, 3, 5 })
            {
                var actor = cache.States[id - 1];
                if (cause == 0) actor.Action = ActionKind.Idle;
                if (cause == 1) actor.Health = 0;
                if (cause == 2) actor.Generation++;
                if (cause == 3) actor.ActionSequence++;
                cache.States[id - 1] = actor;
            }
            cache.Run(7);
            cache.AssertIndex(2);
            Assert.That(cache.Hits.Contains(cache.Key(1, 6)), Is.True);
            Assert.That(cache.Hits.Contains(cache.Key(4, 6)), Is.True);
            Assert.That(cache.Events.Length, Is.Zero);
            Assert.That(cache.Hits.Capacity, Is.EqualTo(setCapacity));
            Assert.That(cache.Keys.Capacity, Is.EqualTo(indexCapacity));
            for (int index = 0; index < 5; index++)
            {
                var actor = cache.States[index];
                actor.Action = ActionKind.Idle;
                cache.States[index] = actor;
            }
            cache.Run(8);
            cache.AssertIndex(0);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void HitKeyIndexDeduplicatesUntilTheActionOrLifetimeChanges(int change)
        {
            using var cache = new HitCache(2, true);
            cache.Run(7);
            cache.AssertIndex(1);
            Assert.That(cache.States[1].Health, Is.EqualTo(9980));
            Assert.That(cache.Events.Length, Is.EqualTo(1));
            cache.Run(8);
            cache.AssertIndex(1);
            Assert.That(cache.States[1].Health, Is.EqualTo(9980));
            Assert.That(cache.Events.Length, Is.Zero);
            var source = cache.States[0];
            var target = cache.States[1];
            if (change == 0) source.ActionSequence++;
            if (change == 1) source.Generation++;
            if (change == 2) target.Generation++;
            if (change == 3)
            {
                source.Action = ActionKind.Idle;
                cache.States[0] = source;
                cache.Run(9);
                cache.AssertIndex(0);
                source.Action = ActionKind.Attack1;
                source.ActionSequence++;
            }
            cache.States[0] = source;
            cache.States[1] = target;
            cache.Run(9);
            cache.AssertIndex(1);
            Assert.That(cache.Hits.Contains(cache.Key(1, 2)), Is.True);
            Assert.That(cache.States[1].Health, Is.EqualTo(9960));
            Assert.That(cache.Events.Length, Is.EqualTo(1));
            cache.Run(10);
            cache.AssertIndex(1);
            Assert.That(cache.States[1].Health, Is.EqualTo(9960));
            Assert.That(cache.Events.Length, Is.Zero);
        }

        private sealed class HitCache : IDisposable
        {
            public NativeArray<ActorState> States;
            private NativeArray<ActorTickResult> results;
            private NativeStream candidates;
            public NativeHashSet<HitKey> Hits;
            public NativeList<HitKey> Keys;
            public NativeList<CombatEvent> Events;

            public HitCache(int count, bool candidate)
            {
                States = new NativeArray<ActorState>(count, Allocator.TempJob);
                results = new NativeArray<ActorTickResult>(count, Allocator.TempJob);
                candidates = new NativeStream(count, Allocator.TempJob);
                Hits = new NativeHashSet<HitKey>(count * count, Allocator.TempJob);
                Keys = new NativeList<HitKey>(count * count, Allocator.TempJob);
                Events = new NativeList<CombatEvent>(count * 8, Allocator.TempJob);
                var writer = candidates.AsWriter();
                for (int index = 0; index < count; index++)
                {
                    var kind = index == 0 || count == 7 && index < 5 ? ActorKind.Player : ActorKind.Enemy;
                    var actor = CombatSpawn.Create(index + 1, kind, new float2(16, 17));
                    actor.Health = actor.MaxHealth = 10000;
                    actor.Action = kind == ActorKind.Player ? ActionKind.Attack1 : ActionKind.Idle;
                    actor.ActionStart = 1;
                    actor.ActionSequence = 1;
                    States[index] = actor;
                    writer.BeginForEachIndex(index);
                    if (candidate && index == 0) writer.Write(1);
                    writer.EndForEachIndex();
                }
            }

            public HitKey Key(int source, int target) => new HitKey
            {
                Attacker = source, Target = target, Sequence = States[source - 1].ActionSequence,
                AttackerGeneration = States[source - 1].Generation, TargetGeneration = States[target - 1].Generation
            };

            public void Run(ulong tick)
            {
                Events.Clear();
                new ResolveHitsJob { States = States, Results = results, Count = States.Length,
                    Tick = tick, Reader = candidates.AsReader(), Hits = Hits, HitKeys = Keys, Events = Events }
                    .Schedule().Complete();
            }

            public void AssertIndex(int expected)
            {
                Assert.That(Hits.Count, Is.EqualTo(expected));
                Assert.That(Keys.Length, Is.EqualTo(expected), "The dense index must contain each live hit once.");
                var unique = new System.Collections.Generic.HashSet<HitKey>();
                for (int index = 0; index < Keys.Length; index++)
                {
                    Assert.That(unique.Add(Keys[index]), Is.True, "Duplicate indexed hit.");
                    Assert.That(Hits.Contains(Keys[index]), Is.True, "Index retained an expired key.");
                }
            }

            public void Dispose()
            {
                Events.Dispose();
                Keys.Dispose();
                Hits.Dispose();
                candidates.Dispose();
                results.Dispose();
                States.Dispose();
            }
        }

        [Test]
        public void DisposalWaitsForAnUnpublishedFourTickFrame()
        {
            using var world = new DotsCombatWorld(8);
            world.SpawnActor(ActorKind.Player, new float2(16));
            Unity.Entities.World ownedWorld = null;
            foreach (var candidate in Unity.Entities.World.All)
                if (candidate.Name == "StarEra Combat") ownedWorld = candidate;
            Assert.That(ownedWorld, Is.Not.Null);
            for (ulong tick = 1; tick <= 4; tick++) world.QueueTick(tick, Array.Empty<CombatCommand>());
            world.ScheduleQueuedTicks();
            Assert.That(world.Tick, Is.EqualTo(0ul));
            world.Dispose();
            Assert.That(ownedWorld.IsCreated, Is.False);
            Assert.Throws<ObjectDisposedException>(() => world.GetActor(1));
        }

        [Test]
        public void PartialSchedulingFailureCannotRetryAnAlreadyAdvancedTick()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            CombatSimulationSystem system = null;
            foreach (var candidate in Unity.Entities.World.All)
                if (candidate.Name == "StarEra Combat")
                    system = candidate.GetExistingSystemManaged<CombatSimulationSystem>();
            Assert.That(system, Is.Not.Null);
            var ownedWorld = system.World;
            world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });
            // Invalidate the resolver input so scheduling fails after the actor job.
            // This is fault injection at our own Native container boundary.
            system.Hits.Dispose();
            // Native scheduling invokes the ECS panic callback before OnUpdate can unwind.
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                "The system StarEra.Dots.CombatSimulationSystem writes StarEra.Dots.ActorComponent via AdvanceActorsJob " +
                "but that type was not assigned to the Dependency property. To ensure correct behavior of other systems, " +
                "the job or a dependency must be assigned to the Dependency property before returning from the OnUpdate method.");
            Assert.Catch<InvalidOperationException>(() => world.ScheduleQueuedTicks());
            Assert.That(system.After[0].Position.x, Is.GreaterThan(16), "A scheduled job already advanced native state.");
            Assert.That(world.Tick, Is.EqualTo(0ul), "Partial state must not be published.");
            Assert.Throws<InvalidOperationException>(() => world.QueueTick(2, Array.Empty<CombatCommand>()));
            Assert.Throws<InvalidOperationException>(() => world.ScheduleQueuedTicks());
            Assert.Throws<InvalidOperationException>(() => world.Complete());
            world.Dispose();
            Assert.That(ownedWorld.IsCreated, Is.False);
        }

        [Test]
        public void ManagedFallbackDoesNotClaimBurstExecution()
        {
            bool enabled = Unity.Burst.BurstCompiler.Options.EnableBurstCompilation;
            try
            {
                Unity.Burst.BurstCompiler.Options.EnableBurstCompilation = false;
                using var world = new DotsCombatWorld(8);
                world.SpawnActor(ActorKind.Player, new float2(16));
                world.Step(1, Array.Empty<CombatCommand>());
                Assert.That(world.BurstActive, Is.False);
            }
            finally { Unity.Burst.BurstCompiler.Options.EnableBurstCompilation = enabled; }
        }

        [Test]
        public void ActorUpdateReportsActualBurstExecutionAfterPublishing()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            Assert.That(world.BurstActive, Is.False);
            world.QueueTick(1, Array.Empty<CombatCommand>());
            world.ScheduleQueuedTicks();
            Assert.That(world.BurstActive, Is.False, "The previous published result remains visible.");
            world.Complete();
            Assert.That(world.BurstActive, Is.True, "The actual actor update job must execute Burst code.");
            Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
        }

        [Test]
        public void OneEcsAttackAppliesOnlyOneHit()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 20; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(0, 1),
                    Buttons = tick == 1 ? CommandButtons.Attack : CommandButtons.None });
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(40));
        }

        [Test]
        public void ScheduledFramePublishesOnlyAfterCompletionAndRetainsEarlierEvents()
        {
            using var world = new DotsCombatWorld(8);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Buttons = CommandButtons.Attack } });
            world.QueueTick(2, Array.Empty<CombatCommand>());
            world.ScheduleQueuedTicks();
            Assert.That(world.Tick, Is.EqualTo(0ul));
            Assert.That(world.GetActor(player).Action, Is.EqualTo(ActionKind.Idle));
            Assert.Throws<InvalidOperationException>(() => world.QueueTick(3, Array.Empty<CombatCommand>()));
            Assert.Throws<InvalidOperationException>(() => world.SpawnActor(ActorKind.Enemy, new float2(17)));
            world.Complete();
            Assert.That(world.Tick, Is.EqualTo(2ul));
            Assert.That(world.GetActor(player).Action, Is.EqualTo(ActionKind.Attack1));
            Assert.That(world.Events.Count, Is.EqualTo(1));
            Assert.That(world.Events[0].Tick, Is.EqualTo(1ul));
            Assert.That(world.Events[0].Kind, Is.EqualTo(CombatEventKind.ActionStarted));
        }

        [Test]
        public void FrameTickLimitAndEmptyWorldAreExplicit()
        {
            using var world = new DotsCombatWorld(8);
            for (ulong tick = 1; tick <= 4; tick++) world.QueueTick(tick, Array.Empty<CombatCommand>());
            Assert.Throws<InvalidOperationException>(() => world.QueueTick(5, Array.Empty<CombatCommand>()));
            world.ScheduleQueuedTicks();
            world.Complete();
            Assert.That(world.Tick, Is.EqualTo(4ul));
            Assert.That(world.EntityCount, Is.EqualTo(0));
        }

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
