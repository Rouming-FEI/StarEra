using System;
using StarEra.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Streaming
{
    public static class WorldStreamingEntry
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => SceneManager.sceneLoaded -= Loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
#if !UNITY_EDITOR && !UNITY_SERVER
            if (ShouldInstall(Environment.GetCommandLineArgs())) SceneManager.sceneLoaded += Loaded;
#endif
        }
        public static bool ShouldInstall(string[] arguments)
        {
            if (arguments == null) throw new ArgumentNullException(nameof(arguments));
            foreach (string argument in arguments)
                if (argument == "--server" || argument == "--benchmark" || argument == "--smoke"
                    || argument == "--streaming-smoke" || argument == "--world-streaming-smoke") return false;
            return true;
        }
        private static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "GrayboxCombat") return;
            try { InstallForScene(scene); }
            catch (Exception error) { Debug.LogException(error); GameExit.Request(2); }
        }
        public static WorldStreamingController InstallForScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("World scene must be loaded.", nameof(scene));
            if (NetworkEntry.Role == NetworkRole.Server) throw new InvalidOperationException("Server has no streamed presentation.");
            CombatSceneController source = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var candidate in root.GetComponentsInChildren<CombatSceneController>(true))
                {
                    if (source != null) throw new InvalidOperationException("Expected one combat owner.");
                    source = candidate;
                }
            if (source == null || source.GetComponent<WorldStreamingController>() != null)
                throw new InvalidOperationException("Missing owner or duplicate streaming entry.");
            var controller = source.gameObject.AddComponent<WorldStreamingController>();
            try { controller.Initialize(source); return controller; }
            catch { UnityEngine.Object.Destroy(controller); throw; }
        }
    }
}
