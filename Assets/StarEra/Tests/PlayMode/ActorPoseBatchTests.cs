using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace StarEra.Tests
{
    public class ActorPoseBatchTests
    {
        private readonly List<GameObject> roots = new List<GameObject>();
        private Transform Root()
        {
            var root = new GameObject("PoseRoot");
            roots.Add(root);
            root.transform.position = new Vector3(-30, 7, -40);
            return root.transform;
        }
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            foreach (var root in roots) if (root != null) Object.Destroy(root);
            roots.Clear();
            yield return null;
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        public void JobInterpolatesTheRootPoseWithoutChangingScale(float alpha)
        {
            using var batch = new ActorPoseBatch(4);
            var root = Root();
            root.localScale = new Vector3(2, 3, 4);
            batch.Bind(1, root);
            var actor = CombatSpawn.Create(1, ActorKind.Player, new float2(14, 28));
            actor.PreviousPosition = new float2(10, 20);
            actor.Forward = new float2(1, 0);
            batch.CopyReference(new[] { actor });
            batch.Schedule(1, alpha);
            batch.Complete();
            Assert.That(Vector3.Distance(root.position, new Vector3(10 + 4 * alpha, 1, 20 + 8 * alpha)), Is.LessThan(0.0001f));
            Assert.That(Quaternion.Angle(root.rotation, Quaternion.Euler(0, 90, 0)), Is.LessThan(0.01f));
            Assert.That(root.localScale, Is.EqualTo(new Vector3(2, 3, 4)));
            Assert.That(batch.BurstActive, Is.True);
        }

        [Test]
        public void BindingsUseStableIdsRatherThanHierarchyOrInsertionOrder()
        {
            using var batch = new ActorPoseBatch(4);
            var third = Root();
            var first = Root();
            batch.Bind(3, third);
            batch.Bind(1, first);
            var states = batch.States;
            states[0] = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            states[2] = CombatSpawn.Create(3, ActorKind.Enemy, new float2(32));
            batch.Schedule(3, 1);
            batch.Complete();
            Assert.That(first.position, Is.EqualTo(new Vector3(16, 1, 16)));
            Assert.That(third.position, Is.EqualTo(new Vector3(32, 1, 32)));
        }

        [Test]
        public void RunningBatchRejectsMutationUntilCompleted()
        {
            using var batch = new ActorPoseBatch(4);
            batch.Bind(1, Root());
            var state = CombatSpawn.Create(1, ActorKind.Player, new float2(16));
            batch.CopyReference(new[] { state });
            batch.Schedule(1, 1);
            Assert.Throws<InvalidOperationException>(() => batch.Bind(2, Root()));
            Assert.Throws<InvalidOperationException>(() => batch.CopyReference(new[] { state }));
            Assert.Throws<InvalidOperationException>(() => batch.Schedule(1, 1));
            batch.Complete();
            Assert.DoesNotThrow(() => batch.CopyReference(new[] { state }));
        }

        [Test]
        public void BindingsAndPoseArgumentsHaveExplicitBounds()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ActorPoseBatch(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ActorPoseBatch(1025));
            using var batch = new ActorPoseBatch(2);
            var root = Root();
            var child = Root();
            child.SetParent(root);
            Assert.Throws<ArgumentException>(() => batch.Bind(1, child));
            Assert.Throws<ArgumentNullException>(() => batch.Bind(1, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Bind(0, root));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Bind(3, root));
            batch.Bind(2, root);
            Assert.Throws<ArgumentException>(() => batch.Bind(2, Root()));
            Assert.Throws<ArgumentException>(() => batch.Bind(1, root));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Schedule(2, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Schedule(2, -0.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Schedule(2, 1.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => batch.Schedule(1, 1));
        }

        [Test]
        public void DisposalCompletesTheLastPoseBeforeReleasingItsBuffers()
        {
            using var batch = new ActorPoseBatch(2);
            var root = Root();
            batch.Bind(1, root);
            batch.CopyReference(new[] { CombatSpawn.Create(1, ActorKind.Player, new float2(24)) });
            batch.Schedule(1, 1);
            batch.Dispose();
            Assert.That(root.position, Is.EqualTo(new Vector3(24, 1, 24)));
            Assert.DoesNotThrow(batch.Dispose);
            Assert.Throws<ObjectDisposedException>(() => batch.CopyReference(Array.Empty<ActorState>()));
        }

        [Test]
        public void RejectedPoseArgumentsStillRetainTheIncomingCopyDependency()
        {
            using var batch = new ActorPoseBatch(2);
            using var marker = new NativeArray<int>(1, Allocator.TempJob);
            var copy = new CopyProbeJob { States = batch.States, Marker = marker }.Schedule();
            try
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => batch.Schedule(1, float.NaN, copy));
                batch.Dispose();
                Assert.That(copy.IsCompleted, Is.True);
                Assert.That(marker[0], Is.EqualTo(7));
            }
            finally { copy.Complete(); }
        }

        [Test]
        public void EmptyBatchCompletesWithoutClaimingBurstWork()
        {
            using var batch = new ActorPoseBatch(1);
            batch.CopyReference(Array.Empty<ActorState>());
            batch.Schedule(0, 1);
            batch.Complete();
            Assert.That(batch.Count, Is.EqualTo(0));
            Assert.That(batch.BurstActive, Is.False);
        }

        private struct CopyProbeJob : IJob
        {
            public NativeArray<ActorState> States;
            public NativeArray<int> Marker;
            public void Execute() { States[0] = new ActorState { Id = 1 }; Marker[0] = 7; }
        }

        [Test]
        public void PendingPoseSurvivesTheSourceWorldBeingDisposedFirst()
        {
            using var world = new StarEra.Dots.DotsCombatWorld(2);
            using var batch = new ActorPoseBatch(2);
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            var root = Root();
            batch.Bind(player, root);
            world.QueueTick(1, new[] { new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) } });
            var simulation = world.ScheduleQueuedTicks();
            var copy = world.ScheduleActorCopy(batch.States, simulation);
            batch.Schedule(1, 1, copy);
            Unity.Entities.World nativeWorld = null;
            foreach (var candidate in Unity.Entities.World.All)
                if (candidate.Name == "StarEra Combat") nativeWorld = candidate;
            Assert.That(nativeWorld, Is.Not.Null);
            nativeWorld.Dispose();
            batch.Dispose();
            Assert.That(world.IsCreated, Is.False);
            Assert.That(world.Tick, Is.EqualTo(0ul));
            Assert.That(root.position.x, Is.EqualTo(16.1f).Within(0.0001f));
        }
    }
}
