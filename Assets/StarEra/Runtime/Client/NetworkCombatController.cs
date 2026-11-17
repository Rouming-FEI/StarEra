using System.Collections.Generic;
using StarEra.Networking;
using StarEra.Simulation;
using UnityEngine;

namespace StarEra.Client
{
    public sealed class NetworkCombatController : MonoBehaviour
    {
        private readonly List<ActorView> ownedViews = new List<ActorView>(64);
        private readonly List<NetworkActorSnapshot> snapshots = new List<NetworkActorSnapshot>(64);
        private readonly Dictionary<int, Binding> bindings = new Dictionary<int, Binding>();
        private readonly HashSet<int> present = new HashSet<int>();
        private readonly List<int> departed = new List<int>();
        private readonly CombatEventPresentation eventPresentation = new CombatEventPresentation();
        private readonly List<CombatEventDelivery> deliveries = new List<CombatEventDelivery>(64);
        private readonly List<CombatEvent> feedbackEvents = new List<CombatEvent>(64);
        private NetworkCombatClient client;
        private CombatSceneController source;
        private CombatInput input;
        private double nextSend;
        private ActorViewPool viewPool;
        private struct Binding { public ActorView View; public uint Generation; }
        public IReadOnlyList<ActorView> Views => ownedViews.AsReadOnly();
        public ActorState PlayerSnapshot { get; private set; }
        public bool HasPlayer { get; private set; }
        public bool AutomaticInput { get; set; } = true;
        public void Initialize(CombatSceneController source, NetworkSession session)
        {
            this.source = source;
            client = new NetworkCombatClient(session);
            input = source.GetComponent<CombatInput>();
            input.enabled = true;
            AutomaticInput = NetworkEntry.Current == null || !NetworkEntry.Current.Options.Smoke;
            if (source.Orbit != null) { source.Orbit.Input = input; source.Orbit.enabled = true; }
            if (source.Hud != null) { source.Hud.Controller = null; source.Hud.enabled = false; }
            int quality = System.Array.IndexOf(QualitySettings.names, "Balanced");
            if (quality >= 0) QualitySettings.SetQualityLevel(quality, true);
            if (!Application.isBatchMode) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        }

        private void Update()
        {
            if (client == null || !AutomaticInput) return;
            input.ReadFrame();
            if (Time.unscaledTimeAsDouble < nextSend || !HasPlayer) return;
            nextSend = Time.unscaledTimeAsDouble + 1.0 / 30;
            var intent = input.ConsumeForTick(PlayerSnapshot.Id, 0);
            client.TrySend(intent.Move, intent.Aim, intent.Buttons);
        }

        private void LateUpdate()
        {
            if (client == null) return;
            // Awake can run before Unity marks a deserialized scene loaded.
            if (!gameObject.scene.isLoaded) return;
            if (viewPool == null) viewPool = new ActorViewPool(gameObject.scene);
            if (!client.Read(snapshots)) { ReleaseViews(); return; }
            viewPool.Trim(Time.unscaledTimeAsDouble);
            present.Clear();
            HasPlayer = false;
            foreach (var actor in snapshots)
            {
                present.Add(actor.State.Id);
                if (bindings.TryGetValue(actor.State.Id, out var binding)
                    && binding.Generation != actor.State.Generation)
                { RemoveView(actor.State.Id); binding = default; }
                if (binding.View == null)
                {
                    var template = actor.State.Kind == ActorKind.Player ? source.PlayerPrefab
                        : actor.State.Kind == ActorKind.Enemy ? source.EnemyPrefab : source.ElitePrefab;
                    if (template == null) continue;
                    var view = viewPool.Rent(template, actor.State.Id, actor.State.Generation, Time.unscaledTimeAsDouble);
                    view.name = $"Online_{actor.State.Kind}_{actor.State.Id}_{actor.State.Generation}";
                    binding = new Binding { View = view, Generation = actor.State.Generation };
                    bindings[actor.State.Id] = binding;
                    ownedViews.Add(view);
                }
                var visual = actor.State;
                ulong visualTick = actor.Tick;
                if (actor.IsLocal && actor.HasPrediction)
                {
                    visual = actor.LocalPrediction;
                    visualTick = actor.PredictionTick;
                }
                if (!actor.IsLocal && actor.Presentation.IsValid)
                {
                    visual.Position = visual.PreviousPosition = actor.Presentation.Position;
                    visual.Forward = actor.Presentation.Forward;
                }
                binding.View.Apply(visual, visualTick, 1);
                binding.View.gameObject.SetActive(true);
                if (!actor.IsLocal) continue;
                HasPlayer = true;
                PlayerSnapshot = actor.State;
                if (source.Orbit != null) source.Orbit.Target = binding.View.transform;
                if (source.Hud != null)
                {
                    source.Hud.gameObject.SetActive(true);
                    source.Hud.ApplySnapshot(actor.State, actor.Tick);
                }
            }
            departed.Clear();
            foreach (var pair in bindings) if (!present.Contains(pair.Key)) departed.Add(pair.Key);
            foreach (int id in departed) RemoveView(id);
            ulong tick = 0;
            foreach (var actor in snapshots) if (actor.Tick > tick) tick = actor.Tick;
            if (client.DrainEvents(deliveries))
                foreach (var value in deliveries) eventPresentation.Enqueue(value, tick);
            eventPresentation.Collect(snapshots, tick, feedbackEvents);
            foreach (var value in feedbackEvents)
                if (bindings.TryGetValue(value.Target, out var target) && target.Generation == value.TargetGeneration)
                    target.View.Receive(value);
            if (!HasPlayer)
            {
                PlayerSnapshot = default;
                if (source.Orbit != null) source.Orbit.Target = null;
                if (source.Hud != null) source.Hud.gameObject.SetActive(false);
                input.Clear();
            }
        }

        private void RemoveView(int id)
        {
            if (!bindings.TryGetValue(id, out var binding)) return;
            ownedViews.Remove(binding.View);
            viewPool.Return(binding.View, Time.unscaledTimeAsDouble);
            bindings.Remove(id);
        }

        private void ReleaseViews()
        {
            viewPool?.Clear();
            ownedViews.Clear();
            bindings.Clear();
            HasPlayer = false;
            PlayerSnapshot = default;
            eventPresentation.Clear();
            input?.Clear();
            if (source == null) return;
            if (source.Orbit != null) source.Orbit.Target = null;
            if (source.Hud != null) source.Hud.gameObject.SetActive(false);
        }

        private void OnDisable() => ReleaseViews();
        private void OnDestroy() => ReleaseViews();
    }
}
