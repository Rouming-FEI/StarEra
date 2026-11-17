using System;
using System.Collections.Generic;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Benchmark
{
    public struct BenchmarkPhases
    {
        public long Command, TickCalls, SimulationSchedule, CopyPrepare, PoseSchedule;
        public long PoseComplete, CompleteAndPublish, EventDelivery, MainThreadPose, Feedback;
    }

    public struct BenchmarkTick
    {
        public ulong Tick;
        public long CommandStart, CommandEnd, CallStart, CallEnd;
    }

    public struct BenchmarkCombatCounts
    {
        public int Hits, Deaths, Respawns, Actions, Alive;
    }

    public sealed class BenchmarkBattle : IDisposable
    {
        private readonly CombatCommand[] commands = new CombatCommand[32];
        private readonly ActorView[] ownedViews;
        private readonly IReadOnlyList<ActorView> viewList;
        private readonly BenchmarkClock clock;
        private ICombatWorld world;
        private DotsCombatWorld dots;
        private ActorPoseBatch poses;
        private JobHandle copyDependency;
        private BenchmarkCombatCounts counts;
        private bool frameOpen, faulted, disposed, hasCopy;
        private float frameAlpha;
        private ulong frameStartTick;
        public IReadOnlyList<ActorView> Views => viewList;
        public IReadOnlyList<ActorState> Actors => world.Actors;
        public ulong Tick => world.Tick;
        public ulong ScheduledTick => dots != null ? dots.ScheduledTick : world.Tick;
        public bool SimulationBurstActive => dots != null && dots.BurstActive;
        public bool PoseBurstActive => poses != null && poses.BurstActive;
        public BenchmarkCombatCounts Counts => counts;

        public BenchmarkBattle(BenchmarkMode mode, int actorCount, ActorView player,
            ActorView enemy, ActorView elite, Scene scene, BenchmarkClock clock)
        {
            if (mode != BenchmarkMode.ReferenceMain && mode != BenchmarkMode.ReferenceJobs
                && mode != BenchmarkMode.DotsJobs) throw new ArgumentOutOfRangeException(nameof(mode));
            BenchmarkScenario.ValidateCount(actorCount);
            if (player == null) throw new ArgumentNullException(nameof(player));
            if (enemy == null) throw new ArgumentNullException(nameof(enemy));
            if (elite == null) throw new ArgumentNullException(nameof(elite));
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("A loaded scene is required.", nameof(scene));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            ownedViews = new ActorView[actorCount];
            viewList = Array.AsReadOnly(ownedViews);
            try
            {
                if (mode == BenchmarkMode.DotsJobs) { dots = new DotsCombatWorld(actorCount); world = dots; }
                else world = new CombatWorld();
                BenchmarkScenario.Spawn(world, actorCount);
                if (mode != BenchmarkMode.ReferenceMain) poses = new ActorPoseBatch(actorCount);
                for (int index = 0; index < actorCount; index++)
                {
                    var actor = world.Actors[index];
                    var prefab = actor.Kind == ActorKind.Player ? player : actor.Kind == ActorKind.Enemy ? enemy : elite;
                    var view = UnityEngine.Object.Instantiate(prefab);
                    ownedViews[index] = view;
                    SceneManager.MoveGameObjectToScene(view.gameObject, scene);
                    view.Bind(actor.Id);
                    view.ApplyPose(actor, 1);
                    if (poses != null) poses.Bind(actor.Id, view.transform);
                }
                counts.Alive = actorCount;
            }
            catch { Dispose(); throw; }
        }

        public void BeginFrame(int ticks, float alpha, RawBuffer<BenchmarkTick> ledger,
            ref BenchmarkPhases phases)
        {
            CheckAlive();
            if (frameOpen) throw new InvalidOperationException("Finish the previous frame first.");
            if (ticks < 0 || ticks > 4) throw new ArgumentOutOfRangeException(nameof(ticks));
            if (float.IsNaN(alpha) || float.IsInfinity(alpha) || alpha < 0 || alpha > 1)
                throw new ArgumentOutOfRangeException(nameof(alpha));
            if (ledger == null) throw new ArgumentNullException(nameof(ledger));
            counts = default;
            frameAlpha = alpha;
            frameStartTick = world.Tick;
            frameOpen = true;
            try
            {
                for (int index = 0; index < ticks; index++)
                {
                    if (ScheduledTick == ulong.MaxValue) throw new InvalidOperationException("Simulation clock exhausted.");
                    ulong tick = ScheduledTick + 1;
                    long commandStart = clock.Read();
                    BenchmarkScenario.FillCommands(BenchmarkOptions.Seed, tick, commands);
                    long commandEnd = clock.Read();
                    phases.Command += commandEnd - commandStart;
                    long callStart = clock.Read();
                    if (dots != null) dots.QueueTick(tick, commands);
                    else world.Step(tick, commands);
                    long callEnd = clock.Read();
                    phases.TickCalls += callEnd - callStart;
                    if (!ledger.TryAdd(new BenchmarkTick { Tick = tick, CommandStart = commandStart,
                        CommandEnd = commandEnd, CallStart = callStart, CallEnd = callEnd }))
                        throw new InvalidOperationException("Tick ledger capacity exhausted.");
                    if (dots == null) DeliverEvents(ref phases);
                }
                JobHandle dependency = default;
                if (dots != null && ticks != 0)
                {
                    long start = clock.Read();
                    dependency = dots.ScheduleQueuedTicks();
                    phases.SimulationSchedule += clock.Read() - start;
                }
                if (poses != null)
                {
                    long start = clock.Read();
                    if (dots != null)
                    {
                        dependency = dots.ScheduleActorCopy(poses.States, dependency);
                        copyDependency = dependency;
                        hasCopy = true;
                    }
                    else poses.CopyReference(world.Actors);
                    phases.CopyPrepare += clock.Read() - start;
                    start = clock.Read();
                    poses.Schedule(ownedViews.Length, alpha, dependency);
                    phases.PoseSchedule += clock.Read() - start;
                }
            }
            catch { faulted = true; throw; }
        }

        private void DeliverEvents(ref BenchmarkPhases phases)
        {
            long start = clock.Read();
            var events = world.Events;
            for (int index = 0; index < events.Count; index++)
            {
                var value = events[index];
                if (value.Kind == CombatEventKind.Hit) counts.Hits++;
                if (value.Kind == CombatEventKind.Died) counts.Deaths++;
                if (value.Kind == CombatEventKind.Respawned) counts.Respawns++;
                if (value.Kind == CombatEventKind.ActionStarted) counts.Actions++;
                if (value.Target > 0 && value.Target <= ownedViews.Length)
                    ownedViews[value.Target - 1].Receive(value);
            }
            phases.EventDelivery += clock.Read() - start;
        }

        private void CheckAlive()
        {
            if (disposed) throw new ObjectDisposedException(nameof(BenchmarkBattle));
            if (faulted) throw new InvalidOperationException("Benchmark work failed; dispose this battle.");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // A copy can be pending even when a later clock read prevented pose scheduling.
            try { if (hasCopy) copyDependency.Complete(); }
            finally
            {
                try { if (poses != null) poses.Dispose(); }
                finally
                {
                    try { if (dots != null) dots.Dispose(); }
                    finally
                    {
                        if (ownedViews != null)
                            for (int index = 0; index < ownedViews.Length; index++)
                            {
                                var view = ownedViews[index];
                                if (view == null) continue;
                                if (Application.isPlaying) UnityEngine.Object.Destroy(view.gameObject);
                                else UnityEngine.Object.DestroyImmediate(view.gameObject);
                                ownedViews[index] = null;
                            }
                        frameOpen = false;
                    }
                }
            }
        }

        public void FinishFrame(ref BenchmarkPhases phases)
        {
            CheckAlive();
            if (!frameOpen) return;
            try
            {
                if (poses != null)
                {
                    long start = clock.Read();
                    poses.Complete();
                    hasCopy = false;
                    phases.PoseComplete += clock.Read() - start;
                }
                if (dots != null)
                {
                    long start = clock.Read();
                    dots.Complete();
                    phases.CompleteAndPublish += clock.Read() - start;
                    if (world.Tick != frameStartTick) DeliverEvents(ref phases);
                }
                if (poses == null)
                {
                    long start = clock.Read();
                    for (int index = 0; index < ownedViews.Length; index++)
                        ownedViews[index].ApplyPose(world.Actors[index], frameAlpha);
                    phases.MainThreadPose += clock.Read() - start;
                }
                long feedbackStart = clock.Read();
                counts.Alive = 0;
                for (int index = 0; index < ownedViews.Length; index++)
                {
                    var actor = world.Actors[index];
                    ownedViews[index].ApplyFeedback(actor, world.Tick);
                    if (actor.Health > 0) counts.Alive++;
                }
                phases.Feedback += clock.Read() - feedbackStart;
                frameOpen = false;
            }
            catch { faulted = true; throw; }
        }
    }
}
