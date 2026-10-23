using System;
using System.Collections;
using StarEra.Client;
using StarEra.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace StarEra.Lua
{
    public static class LuaHudEntry
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => SceneManager.sceneLoaded -= Loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
#if !UNITY_EDITOR
            if (ShouldInstall(Environment.GetCommandLineArgs())) SceneManager.sceneLoaded += Loaded;
#endif
        }
        public static bool ShouldInstall(string[] args)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            foreach (string flag in args)
                if (flag == "--server" || flag == "--benchmark" || flag == "--smoke"
                    || flag == "--streaming-smoke" || flag == "--world-streaming-smoke") return false;
            return true;
        }
        private static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "GrayboxCombat") return;
            try
            {
                var presenter = InstallForScene(scene);
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--lua-hud-smoke") >= 0)
                    presenter.StartCoroutine(Smoke(presenter));
            }
            catch (Exception error) { Debug.LogException(error); GameExit.Request(2); }
        }
        public static LuaHudPresenter InstallForScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || NetworkEntry.Role == NetworkRole.Server)
                throw new ArgumentException("Lua HUD requires a loaded client scene.", nameof(scene));
            CombatSceneController source = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var candidate in root.GetComponentsInChildren<CombatSceneController>(true))
                { if (source != null) throw new InvalidOperationException("Duplicate combat owner."); source = candidate; }
            if (source == null || source.Hud == null || source.GetComponent<LuaHudPresenter>() != null)
                throw new InvalidOperationException("Lua HUD owner missing or already installed.");
            var presenter = source.gameObject.AddComponent<LuaHudPresenter>();
            try
            {
                string script = StartupClientGate.Selection?.Script ?? Resources.Load<TextAsset>("Lua/hud.lua").text;
                presenter.Initialize(source.Hud, script);
                source.gameObject.AddComponent<LuaGameplayPresenter>().Initialize(source, script);
                return presenter;
            }
            catch { UnityEngine.Object.Destroy(presenter); throw; }
        }
        private static IEnumerator Smoke(LuaHudPresenter presenter)
        {
            yield return null; yield return null;
            string failure = null;
            var source = presenter.GetComponent<CombatSceneController>();
            try
            {
                if (source == null || source.Hud == null || source.Views.Count == 0 || presenter.Failure != null)
                    throw new InvalidOperationException("Lua HUD scene did not start.");
                source.AutomaticTicks = false;
                var hud = source.Hud;
                var actor = source.PlayerSnapshot; actor.Health = 73; actor.MaxHealth = 100;
                hud.ApplySnapshot(actor, source.Tick);
                if (hud.HealthText.text != "HP 73 / 100" || !ReferenceEquals(hud.TextFormatter, presenter)
                    || LuaHudSession.ActiveSessions != 1) throw new InvalidOperationException("Built-in HUD did not consume Lua.");
                presenter.enabled = false;
                if (LuaHudSession.ActiveSessions != 0 || hud.TextFormatter != null) throw new InvalidOperationException("Lua HUD did not release.");
                presenter.enabled = true;
                if (LuaHudSession.ActiveSessions != 1) throw new InvalidOperationException("Lua HUD did not restart.");
                presenter.enabled = false;
                if (LuaHudSession.ActiveSessions != 0) throw new InvalidOperationException("Lua HUD leaked after restart.");
            }
            catch (Exception error) { failure = error.ToString(); }
            if (failure != null) { Debug.LogError(failure); GameExit.Request(2); yield break; }
            Debug.Log("[StarEra.Lua] HUD_SMOKE passed=True builtin=True activeSessions=0 unity=" + Application.unityVersion);
            GameExit.Request(0);
        }
    }
}
