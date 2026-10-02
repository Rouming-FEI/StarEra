using System;
using System.Collections;
using StarEra.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Streaming
{
    public sealed class StreamingProbeLauncher : MonoBehaviour
    {
        private static bool requested;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        { SceneManager.sceneLoaded -= Loaded; requested = false; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            requested = Array.IndexOf(Environment.GetCommandLineArgs(), "--streaming-smoke") >= 0;
            if (requested) SceneManager.sceneLoaded += Loaded;
        }
        private static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (!requested || scene.name != "GrayboxCombat") return;
            SceneManager.sceneLoaded -= Loaded;
            try { InstallForScene(scene, GameExit.Request); }
            catch (Exception error) { Debug.LogException(error); GameExit.Request(2); }
        }
        public static StreamingLoadProbe InstallForScene(Scene scene, Action<int> quit)
        {
            if (quit == null) throw new ArgumentNullException(nameof(quit));
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("The probe scene must be loaded.");
            if (NetworkEntry.IsOnline) throw new InvalidOperationException("The resource probe requires an offline session.");
            CombatSceneController source = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<StreamingProbeLauncher>(true) != null)
                    throw new InvalidOperationException("The scene already has a streaming probe.");
                foreach (var controller in root.GetComponentsInChildren<CombatSceneController>(true))
                {
                    if (source != null) throw new InvalidOperationException("The probe requires one combat scene owner.");
                    source = controller;
                }
            }
            if (source == null || source.Views == null || source.Views.Count != 0)
                throw new InvalidOperationException("The resource probe must take over before combat starts.");
            source.AutomaticTicks = false; source.enabled = false;
            source.GetComponent<CombatInput>().enabled = false;
            if (source.Orbit != null) source.Orbit.enabled = false;
            if (source.Hud != null) source.Hud.gameObject.SetActive(false);
            var host = new GameObject("StreamingLoadProbe");
            SceneManager.MoveGameObjectToScene(host, scene);
            var probe = host.AddComponent<StreamingLoadProbe>();
            host.AddComponent<StreamingProbeLauncher>().StartCoroutine(Complete(probe, quit));
            return probe;
        }
        private static IEnumerator Complete(StreamingLoadProbe probe, Action<int> quit)
        {
            using var routine = probe.Run() as IDisposable;
            var iterator = (IEnumerator)routine;
            while (true)
            {
                bool next = false; Exception failure = null;
                try { next = iterator.MoveNext(); }
                catch (Exception error) { failure = error; }
                if (failure != null) { Debug.LogException(failure); quit(2); yield break; }
                if (!next) break;
                yield return iterator.Current;
            }
            Debug.Log("[StarEra.Streaming] RESULT " + JsonUtility.ToJson(probe.Report));
            quit(probe.Report != null && probe.Report.passed ? 0 : 2);
        }
    }
}
