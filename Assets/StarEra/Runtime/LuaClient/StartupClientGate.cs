using System;
using System.IO;
using System.Collections;
using StarEra.Client;
using StarEra.Networking;
using StarEra.Updates;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace StarEra.Lua
{
    public sealed class StartupClientGate : MonoBehaviour
    {
        public static UpdateSelection Selection { get; private set; }
        private NetworkLaunchOptions options;
        private StartupResources resources;
        private StartupUpdateService service;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Selection = null;
        public static void Schedule(NetworkLaunchOptions options)
        {
            var owner = new GameObject("StarEra Startup"); DontDestroyOnLoad(owner);
            owner.AddComponent<StartupClientGate>().options = options;
        }
        public static bool Controlled(string[] args)
        {
            foreach (string flag in args)
                if (flag == "--benchmark" || flag == "--smoke" || flag == "--streaming-smoke" || flag == "--world-streaming-smoke") return true;
            return false;
        }
        private IEnumerator Start()
        {
            yield return null;
            var stack = new System.Collections.Generic.Stack<IEnumerator>(); stack.Push(Run());
            Exception failure = null;
            while (stack.Count > 0)
            {
                bool next = false; object step = null;
                try { next = stack.Peek().MoveNext(); if (next) step = stack.Peek().Current; }
                catch (Exception error) { failure = error; break; }
                if (!next) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                if (step is IEnumerator child) stack.Push(child); else yield return step;
            }
            while (stack.Count > 0) (stack.Pop() as IDisposable)?.Dispose();
            service?.Dispose(); service = null;
            if (failure != null) { Debug.LogException(failure); resources?.Dispose(); GameExit.Request(2); }
        }
        private IEnumerator Run()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (!Controlled(args))
            {
                var trust = StartupBuildIdentity.Load();
                var builtin = Resources.Load<TextAsset>("Lua/hud.lua");
                if (builtin == null) throw new InvalidOperationException("Built-in HUD is missing.");
                string store = Path.Combine(Application.persistentDataPath, "Updates");
                bool smoke = Array.IndexOf(args, "--startup-update-smoke") >= 0;
                int overrideIndex = Array.IndexOf(args, "--startup-store");
                if (overrideIndex >= 0)
                {
                    if (!smoke || overrideIndex + 1 >= args.Length) throw new ArgumentException("Test store requires startup update smoke.");
                    store = Path.GetFullPath(args[overrideIndex + 1]);
                }
                service = new StartupUpdateService(store, trust, builtin.text);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var selected = service.Select();
                    if (selected.Failure != null) Debug.LogWarning("[StarEra.Update] fallback=" + selected.Failure);
                    resources = new StartupResources(selected); yield return resources.Load();
                    if (resources.Failure == null)
                    {
                        service.Store.Confirm(selected.Id); Selection = selected;
                        Debug.Log($"[StarEra.Update] SELECTED sequence={selected.Sequence} package={selected.Id} resources={selected.Resources} externalContent={selected.ContentDirectory != null}");
                        break;
                    }
                    Debug.LogWarning("[StarEra.Update] Resource candidate rejected: " + resources.Failure.GetType().Name);
                    resources.Dispose(); resources = null; service.Store.Reject(selected.Id);
                }
                if (Selection == null) throw new InvalidOperationException("No healthy script/content combination can start.");
                if (options.Role == NetworkRole.Client)
                    NetworkEntry.Start(options, GameExit.Request, new SessionCompatibility(trust.presentation, Selection.Sequence, Selection.Resources));
            }
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Single);
            if (Array.IndexOf(args, "--startup-update-smoke") < 0) yield break;
            yield return null; yield return null;
            var chunk = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<GameObject>("starera/v1/world/chunk-0-0");
            yield return chunk;
            try
            {
                if (chunk.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded || chunk.Result == null)
                    throw new InvalidOperationException("Selected catalog did not load a real map chunk.");
            }
            finally { if (chunk.IsValid()) UnityEngine.AddressableAssets.Addressables.Release(chunk); }
            var presenter = UnityEngine.Object.FindFirstObjectByType<LuaHudPresenter>();
            if (presenter == null || presenter.Failure != null || Selection == null) throw new InvalidOperationException("Startup smoke HUD missing.");
            string expected;
            using (var probe = new LuaHudSession(Selection.Script)) expected = probe.Health(73, 100);
            var source = presenter.GetComponent<CombatSceneController>(); source.AutomaticTicks = false;
            var actor = source.PlayerSnapshot; actor.Health = 73; actor.MaxHealth = 100;
            source.Hud.ApplySnapshot(actor, source.Tick);
            if (source.Hud.HealthText.text != expected) throw new InvalidOperationException("HUD did not consume the selected immutable script.");
            Debug.Log($"[StarEra.Update] SMOKE passed=True sequence={Selection.Sequence} text={expected}");
            GameExit.Request(0);
        }
        private void OnDestroy() { service?.Dispose(); service = null; resources?.Dispose(); resources = null; }
    }
}
