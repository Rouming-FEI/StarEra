using StarEra.Simulation;
using UnityEngine;
using Unity.Mathematics;
using System.Collections.Generic;
using System.Collections;
using System.IO;

namespace StarEra.Client
{
    [RequireComponent(typeof(CombatInput))]
    public sealed class CombatSceneController : MonoBehaviour
    {
        private CombatWorld world;
        private CombatInput input;
        private double accumulator;
        private readonly Dictionary<int, ActorView> views = new Dictionary<int, ActorView>();
        public ActorView PlayerPrefab, EnemyPrefab, ElitePrefab;
        public OrbitCamera Orbit;
        public CombatHud Hud;
        public bool AutomaticTicks { get; set; } = true;
        public double DiscardedWallTime { get; private set; }
        public int ActorCount => world.Actors.Count;
        public int PlayerId { get; private set; }
        public ulong Tick => world.Tick;
        public ActorState PlayerSnapshot => world.GetActor(PlayerId);
        public IReadOnlyList<ActorState> Actors => world.Actors;
        public IReadOnlyList<CombatEvent> Events => world.Events;

        private void Awake()
        {
            input = GetComponent<CombatInput>();
            world = new CombatWorld();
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
            foreach (var actor in world.Actors)
            {
                var prefab = actor.Kind == ActorKind.Player ? PlayerPrefab : actor.Kind == ActorKind.Enemy ? EnemyPrefab : ElitePrefab;
                if (prefab == null) continue;
                var view = Instantiate(prefab, transform);
                view.name = actor.Kind + "_" + actor.Id;
                view.Bind(actor.Id);
                views.Add(actor.Id, view);
                view.Apply(actor, world.Tick, 1);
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
            accumulator += Time.deltaTime;
            const double step = 1.0 / 60;
            if (accumulator > 4 * step)
            {
                DiscardedWallTime += accumulator - 4 * step;
                accumulator = 4 * step;
            }
            while (accumulator >= step)
            {
                AdvanceOneTick(input.ConsumeForTick(PlayerId, world.Tick + 1));
                accumulator -= step;
            }
        }

        public void AdvanceOneTick(CombatCommand command)
        {
            world.Step(command);
            foreach (var value in world.Events)
                if (views.TryGetValue(value.Target, out var view)) view.Receive(value);
        }

        private void LateUpdate()
        {
            float alpha = AutomaticTicks ? (float)(accumulator * 60) : 1;
            foreach (var actor in world.Actors)
                if (views.TryGetValue(actor.Id, out var view)) view.Apply(actor, world.Tick, alpha);
        }

        private IEnumerator Smoke()
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            string folder = Path.Combine(Application.dataPath, "..", "SmokeArtifacts");
            Directory.CreateDirectory(folder);
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "graybox-start.png"));
            for (int frame = 0; frame < 300 && PlayerSnapshot.Generation == 1; frame++)
            {
                for (int step = 0; step < 4; step++)
                {
                    ulong tick = world.Tick + 1;
                    var buttons = PlayerSnapshot.Health <= 0 ? CommandButtons.Respawn
                        : tick == 1 ? CommandButtons.Attack : tick == 50 ? CommandButtons.Dodge
                        : tick == 110 ? CommandButtons.Dash : tick == 180 ? CommandButtons.Slash : CommandButtons.None;
                    AdvanceOneTick(new CombatCommand { ActorId = PlayerId, Tick = tick,
                        Aim = new float2(0, 1), Buttons = buttons });
                }
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "graybox-respawn.png"));
            bool passed = ActorCount == 10 && views.Count == 10 && PlayerSnapshot.Generation >= 2;
            Debug.Log($"[StarEra.Smoke] passed={passed} actors={ActorCount} views={views.Count} generation={PlayerSnapshot.Generation} tick={Tick}");
            yield return null;
            Application.Quit(passed ? 0 : 2);
        }
        private void OnDisable() { if (input != null) input.Clear(); }
    }
}
