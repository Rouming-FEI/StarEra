using System;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Benchmark;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Tests
{
    public class BenchmarkBattleTests
    {
        [TestCase(BenchmarkMode.ReferenceMain)]
        [TestCase(BenchmarkMode.ReferenceJobs)]
        [TestCase(BenchmarkMode.DotsJobs)]
        public void FourTickFrameMatchesReferenceAndOwnsIndependentSceneRoots(BenchmarkMode mode)
        {
            using var battle = Create(mode);
            var reference = new CombatWorld();
            BenchmarkScenario.Spawn(reference, 200);
            var commands = new CombatCommand[32];
            var expectedCounts = new BenchmarkCombatCounts();
            for (ulong tick = 1; tick <= 4; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                reference.Step(tick, commands);
                for (int index = 0; index < reference.Events.Count; index++)
                    CountEvent(reference.Events[index], ref expectedCounts);
            }
            var ledger = new RawBuffer<BenchmarkTick>(8);
            var phases = new BenchmarkPhases();
            battle.BeginFrame(4, 0.37f, ledger, ref phases);
            Assert.That(battle.ScheduledTick, Is.EqualTo(4));
            Assert.That(battle.Tick, Is.EqualTo(mode == BenchmarkMode.DotsJobs ? 0 : 4));
            battle.FinishFrame(ref phases);
            Assert.That(battle.Tick, Is.EqualTo(4));
            Assert.That(battle.Actors.Count, Is.EqualTo(200));
            Assert.That(battle.Views.Count, Is.EqualTo(200));
            for (int index = 0; index < 200; index++)
            {
                var actor = battle.Actors[index];
                DotsReplayTests.CompareActor(reference.GetActor(index + 1), actor, 4);
                var view = battle.Views[index];
                Assert.That(view.ActorId, Is.EqualTo(index + 1));
                Assert.That(view.transform.parent, Is.Null);
                Assert.That(view.gameObject.scene, Is.EqualTo(SceneManager.GetActiveScene()));
                AssertPose(view, actor, 0.37f);
            }
            AssertCounts(expectedCounts, battle.Counts);
            Assert.That(battle.Counts.Alive, Is.EqualTo(200));
            Assert.That(ledger.Count, Is.EqualTo(4));
            for (int index = 0; index < 4; index++)
            {
                var entry = ledger.Get(index);
                Assert.That(entry.Tick, Is.EqualTo(index + 1));
                Assert.That(entry.CommandStart, Is.GreaterThan(0));
                Assert.That(entry.CommandEnd, Is.GreaterThanOrEqualTo(entry.CommandStart));
                Assert.That(entry.CallStart, Is.GreaterThanOrEqualTo(entry.CommandEnd));
                Assert.That(entry.CallEnd, Is.GreaterThanOrEqualTo(entry.CallStart));
            }
            Assert.That(phases.Command, Is.GreaterThan(0));
            Assert.That(phases.TickCalls, Is.GreaterThan(0));
            Assert.That(phases.Feedback, Is.GreaterThan(0));
            if (mode == BenchmarkMode.ReferenceMain)
                Assert.That(phases.MainThreadPose, Is.GreaterThan(0));
            else Assert.That(phases.PoseSchedule, Is.GreaterThan(0));
            if (mode == BenchmarkMode.DotsJobs)
                Assert.That(phases.SimulationSchedule, Is.GreaterThan(0));
        }

        [TestCase(BenchmarkMode.ReferenceMain)]
        [TestCase(BenchmarkMode.ReferenceJobs)]
        [TestCase(BenchmarkMode.DotsJobs)]
        public void ZeroTickFrameInterpolatesWithoutRepeatingEvents(BenchmarkMode mode)
        {
            using var battle = Create(mode);
            var ledger = new RawBuffer<BenchmarkTick>(8);
            var phases = new BenchmarkPhases();
            battle.BeginFrame(4, 1, ledger, ref phases);
            battle.FinishFrame(ref phases);
            Assert.That(battle.Counts.Actions, Is.GreaterThan(0));
            battle.BeginFrame(0, 0, ledger, ref phases);
            battle.FinishFrame(ref phases);
            Assert.That(battle.Tick, Is.EqualTo(4));
            Assert.That(ledger.Count, Is.EqualTo(4));
            AssertCounts(default, battle.Counts);
            Assert.That(battle.Counts.Alive, Is.EqualTo(200));
            for (int index = 0; index < 200; index++)
                AssertPose(battle.Views[index], battle.Actors[index], 0);
            var saved = phases;
            battle.FinishFrame(ref phases);
            Assert.That(phases, Is.EqualTo(saved), "Repeated finish must not count work twice.");
            AssertCounts(default, battle.Counts);
        }

        [Test]
        public void BeginFrameRejectsInvalidInputBeforeAdvancing()
        {
            using var battle = Create(BenchmarkMode.ReferenceMain);
            var ledger = new RawBuffer<BenchmarkTick>(8);
            var phases = new BenchmarkPhases();
            Assert.Throws<ArgumentOutOfRangeException>(() => battle.BeginFrame(-1, 1, ledger, ref phases));
            Assert.Throws<ArgumentOutOfRangeException>(() => battle.BeginFrame(5, 1, ledger, ref phases));
            foreach (float alpha in new[] { -0.01f, 1.01f, float.NaN, float.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() => battle.BeginFrame(1, alpha, ledger, ref phases));
            Assert.Throws<ArgumentNullException>(() => battle.BeginFrame(1, 1, null, ref phases));
            Assert.That(battle.Tick, Is.EqualTo(0));
            Assert.That(ledger.Count, Is.Zero);
            battle.BeginFrame(1, 1, ledger, ref phases);
            battle.FinishFrame(ref phases);
            Assert.That(battle.Tick, Is.EqualTo(1));
        }

        [Test]
        public void FrameCannotBeReenteredBeforeItsPendingJobsFinish()
        {
            using var battle = Create(BenchmarkMode.DotsJobs);
            var ledger = new RawBuffer<BenchmarkTick>(8);
            var phases = new BenchmarkPhases();
            battle.BeginFrame(4, 1, ledger, ref phases);
            Assert.Throws<InvalidOperationException>(() => battle.BeginFrame(0, 1, ledger, ref phases));
            Assert.That(battle.Tick, Is.Zero);
            Assert.That(battle.ScheduledTick, Is.EqualTo(4));
            battle.FinishFrame(ref phases);
            battle.BeginFrame(1, 1, ledger, ref phases);
            battle.FinishFrame(ref phases);
            Assert.That(battle.Tick, Is.EqualTo(5));
        }

        [Test]
        public void OverflowIsRetainedAndFailsTheRound()
        {
            using var battle = Create(BenchmarkMode.ReferenceMain);
            var ledger = new RawBuffer<BenchmarkTick>(2);
            var phases = new BenchmarkPhases();
            Assert.Throws<InvalidOperationException>(() => battle.BeginFrame(4, 1, ledger, ref phases));
            Assert.That(ledger.Overflow, Is.True);
            Assert.That(ledger.Count, Is.EqualTo(2));
        }

        [Test]
        public void DisposeWaitsForPendingCopyAndPoseThenDestroysOwnedRoots()
        {
            var battle = Create(BenchmarkMode.DotsJobs);
            var roots = new ActorView[200];
            for (int index = 0; index < roots.Length; index++) roots[index] = battle.Views[index];
            var phases = new BenchmarkPhases();
            try
            {
                battle.BeginFrame(4, 0.5f, new RawBuffer<BenchmarkTick>(8), ref phases);
            }
            finally { battle.Dispose(); }
            Assert.DoesNotThrow(() => battle.Dispose());
            for (int index = 0; index < roots.Length; index++)
                Assert.That(roots[index] == null, Is.True, $"Owned root {index} was not destroyed.");
            Assert.Throws<ObjectDisposedException>(() => battle.BeginFrame(0, 1,
                new RawBuffer<BenchmarkTick>(8), ref phases));
        }

        [Test]
        public void ConstructorValidatesModeCountPrefabsSceneAndClock()
        {
            var player = Prefab("Player");
            var enemy = Prefab("Enemy");
            var elite = Prefab("Elite");
            var clock = new BenchmarkClock();
            var scene = SceneManager.GetActiveScene();
            Assert.Throws<ArgumentOutOfRangeException>(() => new BenchmarkBattle((BenchmarkMode)9,
                200, player, enemy, elite, scene, clock));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                199, player, enemy, elite, scene, clock));
            Assert.Throws<ArgumentNullException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                200, null, enemy, elite, scene, clock));
            Assert.Throws<ArgumentNullException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                200, player, null, elite, scene, clock));
            Assert.Throws<ArgumentNullException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                200, player, enemy, null, scene, clock));
            Assert.Throws<ArgumentException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                200, player, enemy, elite, default, clock));
            Assert.Throws<ArgumentNullException>(() => new BenchmarkBattle(BenchmarkMode.ReferenceMain,
                200, player, enemy, elite, scene, null));
        }

        private static BenchmarkBattle Create(BenchmarkMode mode)
        {
            var battle = new BenchmarkBattle(mode, 200, Prefab("Player"), Prefab("Enemy"), Prefab("Elite"),
                SceneManager.GetActiveScene(), new BenchmarkClock());
            try
            {
                // EditMode does not provide the normal Player Awake lifecycle for instantiated views.
                var awake = typeof(ActorView).GetMethod("Awake",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.That(awake, Is.Not.Null);
                for (int index = 0; index < battle.Views.Count; index++)
                    awake.Invoke(battle.Views[index], null);
                return battle;
            }
            catch { battle.Dispose(); throw; }
        }

        private static ActorView Prefab(string name)
        {
            var value = AssetDatabase.LoadAssetAtPath<ActorView>($"Assets/StarEra/Prefabs/{name}.prefab");
            Assert.That(value, Is.Not.Null, $"Missing real prefab: {name}");
            return value;
        }

        private static void AssertPose(ActorView view, ActorState actor, float alpha)
        {
            var point = math.lerp(actor.PreviousPosition, actor.Position, alpha);
            Assert.That(Vector3.Distance(view.transform.position, new Vector3(point.x, 1, point.y)),
                Is.LessThanOrEqualTo(0.0001f));
            var rotation = Quaternion.LookRotation(new Vector3(actor.Forward.x, 0, actor.Forward.y), Vector3.up);
            Assert.That(Quaternion.Angle(view.transform.rotation, rotation), Is.LessThanOrEqualTo(0.05f));
        }

        private static void CountEvent(CombatEvent value, ref BenchmarkCombatCounts counts)
        {
            if (value.Kind == CombatEventKind.Hit) counts.Hits++;
            if (value.Kind == CombatEventKind.Died) counts.Deaths++;
            if (value.Kind == CombatEventKind.Respawned) counts.Respawns++;
            if (value.Kind == CombatEventKind.ActionStarted) counts.Actions++;
        }

        private static void AssertCounts(BenchmarkCombatCounts expected, BenchmarkCombatCounts actual)
        {
            Assert.That(actual.Hits, Is.EqualTo(expected.Hits));
            Assert.That(actual.Deaths, Is.EqualTo(expected.Deaths));
            Assert.That(actual.Respawns, Is.EqualTo(expected.Respawns));
            Assert.That(actual.Actions, Is.EqualTo(expected.Actions));
        }
    }
}
