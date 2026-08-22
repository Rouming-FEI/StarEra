using StarEra.Simulation;
using StarEra.Dots;
using StarEra.Networking;
using UnityEngine;
using Unity.Mathematics;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections;
using System.IO;
using Unity.Jobs;
using Unity.Profiling;
using UnityEngine.SceneManagement;

namespace StarEra.Client
{
    public enum CombatBackend { Reference, Dots }
    public enum PoseMode { MainThread, Jobs }
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(CombatInput), typeof(ActorViewVisibility))]
    public sealed class CombatSceneController : MonoBehaviour
    {
        private ICombatWorld world;
        private DotsCombatWorld dots;
        private readonly CombatCommand[] frameCommand = new CombatCommand[1];
        public CombatBackend Backend;
        public PoseMode Poses;
        private ActorPoseBatch poseBatch;
        private ActorViewVisibility visibility;
        private bool poseQueued;
        private float frameAlpha = 1;
        private readonly List<ActorView> ownedViews = new List<ActorView>();
        private ReadOnlyCollection<ActorView> viewList;
        private static readonly ProfilerMarker FeedbackMarker = new ProfilerMarker("StarEra.Pose.Feedback");
        public bool PoseBurstActive => poseBatch != null && poseBatch.BurstActive;
        public IReadOnlyList<ActorView> Views => viewList;
        public bool UsesDots => world is DotsCombatWorld;
        private CombatInput input;
        private double accumulator;
        private readonly Dictionary<int, ActorView> views = new Dictionary<int, ActorView>();
        public ActorView PlayerPrefab, EnemyPrefab, ElitePrefab;
        public OrbitCamera Orbit;
        public CombatHud Hud;
        public bool AutomaticTicks { get; set; } = true;
        public double DiscardedWallTime { get; private set; }
        public int ActorCount => world?.Actors.Count ?? 0;
        public int PlayerId { get; private set; }
        public ulong Tick => world.Tick;
        public ActorState PlayerSnapshot => world.GetActor(PlayerId);
        public IReadOnlyList<ActorState> Actors => world.Actors;
        public IReadOnlyList<CombatEvent> Events => world.Events;

        private void Awake()
        {
            input = GetComponent<CombatInput>();
            viewList = ownedViews.AsReadOnly();
            visibility = GetComponent<ActorViewVisibility>();
            if (visibility == null) visibility = gameObject.AddComponent<ActorViewVisibility>();
            visibility.Initialize(viewList, CompleteFrame);
            if (NetworkEntry.IsOnline)
            {
                AutomaticTicks = false;
                enabled = false;
                input.enabled = false;
                if (Hud != null) Hud.gameObject.SetActive(false);
                if (Orbit != null)
                {
                    Orbit.enabled = false;
                    if (NetworkEntry.Role == NetworkRole.Server) Orbit.gameObject.SetActive(false);
                }
                if (NetworkEntry.Role == NetworkRole.Client)
                    gameObject.AddComponent<NetworkCombatController>().Initialize(this, NetworkEntry.Current.Session);
                return;
            }
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--dots") >= 0) Backend = CombatBackend.Dots;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--pose-jobs") >= 0) Poses = PoseMode.Jobs;
            if (Backend == CombatBackend.Dots) { dots = new DotsCombatWorld(64); world = dots; }
            else world = new CombatWorld();
            PlayerId = world.SpawnActor(ActorKind.Player, new float2(16));
            foreach (var position in new[] { new float2(24,20), new float2(28,20), new float2(24,24),
                new float2(28,24), new float2(32,20), new float2(32,24), new float2(36,20), new float2(36,24) })
                world.SpawnActor(ActorKind.Enemy, position);
            world.SpawnActor(ActorKind.Elite, new float2(44,32));
            int quality = System.Array.IndexOf(QualitySettings.names, "Balanced");
            if (quality >= 0) QualitySettings.SetQualityLevel(quality, true);
            if (!Application.isBatchMode)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void Start()
        {
#if ENABLE_IL2CPP
            const string backend = "IL2CPP";
#else
            const string backend = "Mono";
#endif
            Debug.Log($"[StarEra.Runtime] backend={backend} unity={Application.unityVersion} resolution={Screen.width}x{Screen.height} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} gpu={SystemInfo.graphicsDeviceName} simulation={Backend} poses={Poses}");
            if (Poses == PoseMode.Jobs) poseBatch = new ActorPoseBatch(64);
            foreach (var actor in world.Actors)
            {
                var prefab = actor.Kind == ActorKind.Player ? PlayerPrefab : actor.Kind == ActorKind.Enemy ? EnemyPrefab : ElitePrefab;
                if (prefab == null) continue;
                var view = Instantiate(prefab);
                ownedViews.Add(view);
                SceneManager.MoveGameObjectToScene(view.gameObject, gameObject.scene);
                view.name = actor.Kind + "_" + actor.Id;
                view.Bind(actor.Id);
                views.Add(actor.Id, view);
                view.Apply(actor, world.Tick, 1);
                if (poseBatch != null) poseBatch.Bind(actor.Id, view.transform);
            }
            if (Orbit != null && views.TryGetValue(PlayerId, out var playerView))
            {
                Orbit.Target = playerView.transform;
                Orbit.Input = input;
            }
            if (Hud != null) Hud.Controller = this;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--smoke") >= 0)
            {
                AutomaticTicks = false;
                StartCoroutine(Smoke());
            }
        }

        private void Update()
        {
            if (!AutomaticTicks) return;
            input.ReadFrame();
            AdvanceFrame(Time.deltaTime);
        }

        public void AdvanceFrame(double elapsedSeconds)
        {
            if (poseQueued) throw new System.InvalidOperationException("Complete the previous pose frame first.");
            if (elapsedSeconds < 0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
                throw new System.ArgumentOutOfRangeException(nameof(elapsedSeconds));
            accumulator += elapsedSeconds;
            const double step = 1.0 / 60;
            if (accumulator > 4 * step)
            {
                DiscardedWallTime += accumulator - 4 * step;
                accumulator = 4 * step;
            }
            while (accumulator >= step)
            {
                var command = input.ConsumeForTick(PlayerId, (dots != null ? dots.ScheduledTick : world.Tick) + 1);
                if (dots != null && AutomaticTicks)
                {
                    frameCommand[0] = command;
                    dots.QueueTick(command.Tick, frameCommand);
                }
                else AdvanceOneTick(command);
                accumulator -= step;
            }
            JobHandle simulation = default;
            if (dots != null && AutomaticTicks) simulation = dots.ScheduleQueuedTicks();
            frameAlpha = AutomaticTicks ? (float)(accumulator * 60) : 1;
            SchedulePoses(simulation);
        }

        public void AdvanceOneTick(CombatCommand command)
        {
            CompleteFrame();
            world.Step(command);
            frameAlpha = 1;
            foreach (var value in world.Events)
                if (views.TryGetValue(value.Target, out var view)) view.Receive(value);
        }

        private void LateUpdate()
        {
            // Explicit single stepping and the first Start frame have no Update pose batch.
            if (!poseQueued) SchedulePoses(default);
            CompleteFrame();
            using (FeedbackMarker.Auto())
                foreach (var actor in world.Actors)
                    if (views.TryGetValue(actor.Id, out var view))
                    {
                        if (poseBatch != null) view.ApplyFeedback(actor, world.Tick);
                        else view.Apply(actor, world.Tick, frameAlpha);
                    }
        }

        private void SchedulePoses(JobHandle dependency)
        {
            if (poseBatch == null || poseBatch.Count == 0) return;
            if (dots != null)
            {
                if (!dots.IsCreated) return;
                dependency = dots.ScheduleActorCopy(poseBatch.States, dependency);
            }
            else poseBatch.CopyReference(world.Actors);
            poseBatch.Schedule(world.Actors.Count, frameAlpha, dependency);
            poseQueued = true;
        }

        private void CompleteFrame()
        {
            if (poseBatch != null) poseBatch.Complete();
            PublishDotsFrame();
            poseQueued = false;
        }

        private void PublishDotsFrame()
        {
            if (dots != null && dots.IsCreated)
            {
                ulong previousTick = world.Tick;
                dots.Complete();
                if (world.Tick != previousTick)
                    foreach (var value in world.Events)
                        if (views.TryGetValue(value.Target, out var view)) view.Receive(value);
            }
        }

        private IEnumerator Smoke()
        {
            Debug.Log($"[StarEra.Capture] initialSplashFinished={UnityEngine.Rendering.SplashScreen.isFinished} realtime={Time.realtimeSinceStartup}");
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            yield return new WaitForSecondsRealtime(3);
            Debug.Log($"[StarEra.Capture] readySplashFinished={UnityEngine.Rendering.SplashScreen.isFinished} realtime={Time.realtimeSinceStartup}");
            yield return null;
            yield return new WaitForEndOfFrame();
            string folder = Path.Combine(Application.dataPath, "..", "SmokeArtifacts");
            Directory.CreateDirectory(folder);
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "graybox-start.png"));
            int actionMask = 0, damage = 0;
            bool moved = false;
            for (int frame = 0; frame < 300 && PlayerSnapshot.Generation == 1; frame++)
            {
                for (int step = 0; step < 4; step++)
                {
                    ulong tick = world.Tick + 1;
                    var buttons = PlayerSnapshot.Health <= 0 ? CommandButtons.Respawn
                        : tick == 1 || tick == 16 || tick == 36 ? CommandButtons.Attack : tick == 90 ? CommandButtons.Dodge
                        : tick == 150 ? CommandButtons.Dash : tick == 200 ? CommandButtons.Slash : CommandButtons.None;
                    input.RecordFrame(tick >= 80 && tick < 90 ? new float2(1, 0) : float2.zero, new float2(0, 1), buttons);
                    AdvanceOneTick(input.ConsumeForTick(PlayerId, tick));
                    moved |= PlayerSnapshot.Position.x > 16.5f;
                    foreach (var value in world.Events)
                    {
                        if (value.Source == PlayerId && value.Kind == CombatEventKind.ActionStarted)
                            actionMask |= 1 << (int)PlayerSnapshot.Action;
                        if (value.Source == PlayerId && value.Kind == CombatEventKind.Hit) damage += value.Amount;
                    }
                }
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "graybox-respawn.png"));
            bool passed = ActorCount == 10 && views.Count == 10 && PlayerSnapshot.Generation >= 2
                && actionMask == 126 && damage > 0 && moved;
            if (dots != null)
            {
                ulong before = Tick;
                input.RecordFrame(float2.zero, new float2(0, 1), CommandButtons.None);
                AutomaticTicks = true;
                AdvanceFrame(1.0 / 30);
                AutomaticTicks = false;
                bool deferred = Tick == before;
                yield return null;
                yield return new WaitForEndOfFrame();
                bool published = Tick == before + 2;
                Debug.Log($"[StarEra.Dots] burst={dots.BurstActive} entities={dots.EntityCount} deferred={deferred} published={published}");
                passed &= dots.BurstActive && dots.EntityCount == 10 && deferred && published;
            }
            bool independent = ownedViews.Count == ActorCount;
            bool validPoses = independent;
            foreach (var view in ownedViews)
            {
                independent &= view.transform.parent == null && view.gameObject.scene == gameObject.scene;
                var state = world.GetActor(view.ActorId);
                var position = math.lerp(state.PreviousPosition, state.Position, frameAlpha);
                validPoses &= Vector3.Distance(view.transform.position, new Vector3(position.x, 1, position.y)) <= 0.0001f;
                var rotation = Quaternion.LookRotation(new Vector3(state.Forward.x, 0, state.Forward.y), Vector3.up);
                validPoses &= Quaternion.Angle(view.transform.rotation, rotation) <= 0.05f;
            }
            Debug.Log($"[StarEra.Pose] mode={Poses} roots={ownedViews.Count} burst={PoseBurstActive} independent={independent} valid={validPoses}");
            passed &= independent && validPoses && (Poses != PoseMode.Jobs || PoseBurstActive);
            bool injected = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--smoke-fail") >= 0;
            if (injected) { passed = false; Debug.Log("[StarEra.Smoke] injectedFailure=True"); }
            Debug.Log($"[StarEra.Smoke] passed={passed} actors={ActorCount} views={views.Count} generation={PlayerSnapshot.Generation} tick={Tick} actions={actionMask} damage={damage} moved={moved}");
            yield return null;
            if (passed && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--quit-via-application") >= 0)
                Application.Quit(0);
            else GameExit.Request(passed ? 0 : 2);
        }
        private void OnDisable() { if (input != null) input.Clear(); CompleteFrame(); }
        private void OnDestroy()
        {
            if (visibility != null) visibility.Release();
            if (poseBatch != null) poseBatch.Dispose();
            if (world is System.IDisposable disposable) disposable.Dispose();
            foreach (var view in ownedViews) if (view != null) Destroy(view.gameObject);
            ownedViews.Clear();
            views.Clear();
        }
    }
}
