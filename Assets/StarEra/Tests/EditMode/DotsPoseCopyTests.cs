using System;
using System.Linq;
using NUnit.Framework;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class DotsPoseCopyTests
    {
        [Test]
        public void ZeroTickCopyContainsSpawnStatesAndLeavesUnusedSlotsUntouched()
        {
            using var world = new DotsCombatWorld(4);
            world.SpawnActor(ActorKind.Player, new float2(16, 20));
            world.SpawnActor(ActorKind.Enemy, new float2(21, 24));
            using var destination = new NativeArray<ActorState>(4, Allocator.TempJob);
            var writable = destination;
            writable[2] = new ActorState { Id = -55 };
            writable[3] = new ActorState { Id = -56 };

            world.ScheduleActorCopy(destination).Complete();

            for (int index = 0; index < world.ActorCount; index++)
                DotsReplayTests.CompareActor(world.GetActor(index + 1), destination[index], 0);
            Assert.That(destination[2].Id, Is.EqualTo(-55));
            Assert.That(destination[3].Id, Is.EqualTo(-56));
            Assert.That(world.Tick, Is.EqualTo(0ul));
            world.Complete();
        }

        [Test]
        public void CopyReadsFinalSimulationStateWithoutPublishingManagedCaches()
        {
            var reference = new CombatWorld();
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            reference.SpawnActor(ActorKind.Player, new float2(16));
            var published = world.GetActor(player);
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            for (ulong tick = 1; tick <= 4; tick++)
            {
                var commands = new[] { new CombatCommand { ActorId = player, Tick = tick,
                    Move = new float2(1, 0), Buttons = tick == 1 ? CommandButtons.Attack : CommandButtons.None } };
                reference.Step(tick, commands);
                world.QueueTick(tick, commands);
            }
            world.ScheduleQueuedTicks();

            world.ScheduleActorCopy(destination).Complete();

            DotsReplayTests.CompareActor(reference.GetActor(player), destination[0], 4);
            Assert.That(world.GetActor(player), Is.EqualTo(published));
            Assert.That(world.Tick, Is.EqualTo(0ul));
            Assert.That(world.Events, Is.Empty);
            world.Complete();
            DotsReplayTests.CompareActor(destination[0], world.GetActor(player), 4);
            Assert.That(world.Tick, Is.EqualTo(4ul));
            Assert.That(world.Events.Select(value => value.Kind),
                Is.EqualTo(new[] { CombatEventKind.ActionStarted }));
        }

        [Test]
        public void CopyOnlyCompletionPreservesPublishedTickEventsAndBurstResult()
        {
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            world.Step(new CombatCommand { ActorId = player, Tick = 1, Buttons = CommandButtons.Attack });
            var published = world.GetActor(player);
            var events = world.Events.ToArray();
            bool burst = world.BurstActive;
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);

            var copy = world.ScheduleActorCopy(destination);
            world.Complete();

            Assert.That(copy.IsCompleted, Is.True);
            DotsReplayTests.CompareActor(published, destination[0], 1);
            Assert.That(world.GetActor(player), Is.EqualTo(published));
            Assert.That(world.Tick, Is.EqualTo(1ul));
            Assert.That(world.Events, Is.EqualTo(events));
            Assert.That(world.BurstActive, Is.EqualTo(burst));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReaderLocksMutationUntilFacadeCompletionEvenAfterItsHandleCompletes(bool simulate)
        {
            using var world = new DotsCombatWorld(4);
            world.SpawnActor(ActorKind.Player, new float2(16));
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            if (simulate)
            {
                world.QueueTick(1, Array.Empty<CombatCommand>());
                world.ScheduleQueuedTicks();
            }
            world.ScheduleActorCopy(destination).Complete();

            Assert.Throws<InvalidOperationException>(() => world.SpawnActor(ActorKind.Enemy, new float2(20)));
            Assert.Throws<InvalidOperationException>(() => world.QueueTick(world.ScheduledTick + 1, Array.Empty<CombatCommand>()));
            Assert.Throws<InvalidOperationException>(() => world.ScheduleActorCopy(destination));
            Assert.Throws<InvalidOperationException>(() => world.ScheduleQueuedTicks());
            Assert.Throws<InvalidOperationException>(() => world.Step(world.ScheduledTick + 1, Array.Empty<CombatCommand>()));

            world.Complete();
            Assert.That(world.SpawnActor(ActorKind.Enemy, new float2(20)), Is.EqualTo(2));
            world.QueueTick(world.Tick + 1, Array.Empty<CombatCommand>());
            world.ScheduleQueuedTicks();
            world.Complete();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void InvalidDestinationPreservesPendingFrameAndAllowsCopyRetry(int failure)
        {
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            world.SpawnActor(ActorKind.Enemy, new float2(40));
            var published = world.GetActor(player);
            world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });
            world.ScheduleQueuedTicks();
            NativeArray<ActorState> invalid = default;
            if (failure != 0) invalid = new NativeArray<ActorState>(1, Allocator.TempJob);
            if (failure == 1) invalid.Dispose();
            try
            {
                Assert.Catch<ArgumentException>(() => world.ScheduleActorCopy(invalid));
                Assert.That(world.Tick, Is.EqualTo(0ul));
                Assert.That(world.GetActor(player), Is.EqualTo(published));
                using var destination = new NativeArray<ActorState>(2, Allocator.TempJob);
                world.ScheduleActorCopy(destination).Complete();
                Assert.That(destination[0].Position.x, Is.EqualTo(16.1f).Within(0.0001f));
                Assert.That(destination[1].Id, Is.EqualTo(2));
                world.Complete();
                Assert.That(world.Tick, Is.EqualTo(1ul));
            }
            finally
            {
                if (invalid.IsCreated) invalid.Dispose();
            }
        }

        [Test]
        public void UnscheduledQueuedTickRejectsCopyAndKeepsItsCommands()
        {
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });

            Assert.Throws<InvalidOperationException>(() => world.ScheduleActorCopy(destination));

            Assert.That(world.ScheduledTick, Is.EqualTo(1ul));
            Assert.That(world.Tick, Is.EqualTo(0ul));
            world.ScheduleQueuedTicks();
            world.ScheduleActorCopy(destination).Complete();
            Assert.That(destination[0].Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            world.Complete();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeWorldDisposalCompletesItsRegisteredCopyBeforeFreeingSource(bool simulate)
        {
            using var facade = new DotsCombatWorld(4);
            int player = facade.SpawnActor(ActorKind.Player, new float2(16));
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            var nativeWorld = FindCombatWorld();
            if (simulate)
            {
                facade.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });
                facade.ScheduleQueuedTicks();
            }
            var copy = facade.ScheduleActorCopy(destination);

            nativeWorld.Dispose();

            Assert.That(copy.IsCompleted, Is.True);
            Assert.That(destination[0].Id, Is.EqualTo(player));
            Assert.That(destination[0].Position.x, Is.EqualTo(simulate ? 16.1f : 16).Within(0.0001f));
            Assert.That(facade.IsCreated, Is.False);
            Assert.DoesNotThrow(facade.Dispose);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FacadeDisposalCompletesCopyWithoutPublishingManagedState(bool simulate)
        {
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            if (simulate)
            {
                world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });
                world.ScheduleQueuedTicks();
            }
            var copy = world.ScheduleActorCopy(destination);

            world.Dispose();

            Assert.That(copy.IsCompleted, Is.True);
            Assert.That(destination[0].Id, Is.EqualTo(player));
            Assert.That(destination[0].Position.x, Is.EqualTo(simulate ? 16.1f : 16).Within(0.0001f));
            Assert.That(world.Tick, Is.EqualTo(0ul));
            Assert.That(world.Events, Is.Empty);
            Assert.Throws<ObjectDisposedException>(() => world.ScheduleActorCopy(destination));
        }

        [Test]
        public void CopyHonorsCallerDependencyBeforeOverwritingItsDestination()
        {
            using var world = new DotsCombatWorld(4);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            using var destination = new NativeArray<ActorState>(1, Allocator.TempJob);
            var dependency = new SetActorJob { Destination = destination, Value = new ActorState { Id = -77 } }.Schedule();
            try
            {
                world.ScheduleActorCopy(destination, dependency).Complete();
                DotsReplayTests.CompareActor(world.GetActor(player), destination[0], 0);
                world.Complete();
            }
            finally { dependency.Complete(); }
        }

        [Test]
        public void ZeroActorsAcceptsCreatedEmptyDestinationAndStillOwnsItsReader()
        {
            using var world = new DotsCombatWorld(4);
            using var destination = new NativeArray<ActorState>(0, Allocator.TempJob);
            using var marker = new NativeArray<int>(1, Allocator.TempJob);
            var dependency = new SetMarkerJob { Destination = marker }.Schedule();
            try
            {
                var copy = world.ScheduleActorCopy(destination, dependency);
                Assert.Throws<InvalidOperationException>(() => world.SpawnActor(ActorKind.Player, new float2(16)));
                world.Complete();
                Assert.That(copy.IsCompleted, Is.True);
                copy.Complete();
                Assert.That(marker[0], Is.EqualTo(7));
                Assert.That(world.Tick, Is.EqualTo(0ul));
                Assert.That(world.Events, Is.Empty);
                Assert.That(world.SpawnActor(ActorKind.Player, new float2(16)), Is.EqualTo(1));
            }
            finally { dependency.Complete(); }
        }

        private static Unity.Entities.World FindCombatWorld()
        {
            foreach (var candidate in Unity.Entities.World.All)
                if (candidate.Name == "StarEra Combat") return candidate;
            throw new AssertionException("The facade's native combat World was not created.");
        }

        private struct SetActorJob : IJob
        {
            public NativeArray<ActorState> Destination;
            public ActorState Value;
            public void Execute() => Destination[0] = Value;
        }

        private struct SetMarkerJob : IJob
        {
            public NativeArray<int> Destination;
            public void Execute() => Destination[0] = 7;
        }
    }
}
