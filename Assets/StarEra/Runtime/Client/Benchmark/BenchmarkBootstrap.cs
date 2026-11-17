using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Benchmark
{
    public static class BenchmarkBootstrap
    {
        private static BenchmarkOptions launchOptions;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            SceneManager.sceneLoaded -= Loaded;
            launchOptions = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            try
            {
                launchOptions = BenchmarkOptions.Parse(System.Environment.GetCommandLineArgs());
                if (launchOptions != null) SceneManager.sceneLoaded += Loaded;
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                GameExit.Request(2);
            }
        }

        private static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "GrayboxCombat") return;
            SceneManager.sceneLoaded -= Loaded;
            try { InstallForScene(scene, launchOptions); }
            catch (Exception error) { Debug.LogException(error); GameExit.Request(2); }
        }

        public static BenchmarkSession InstallForScene(Scene scene, BenchmarkOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("Benchmark scene is not loaded.", nameof(scene));
            CombatSceneController source = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<BenchmarkSession>(true) != null)
                    throw new InvalidOperationException("Scene already has a benchmark session.");
                foreach (var controller in root.GetComponentsInChildren<CombatSceneController>(true))
                {
                    if (source != null) throw new InvalidOperationException("Expected one normal combat controller.");
                    source = controller;
                }
            }
            if (source == null || source.Views == null || source.Views.Count != 0)
                throw new InvalidOperationException("Benchmark must take over before the normal controller Start.");
            var camera = source.Orbit != null ? source.Orbit.GetComponent<Camera>() : Camera.main;
            if (camera == null || camera.gameObject.scene != scene)
                throw new InvalidOperationException("Benchmark camera missing from the combat scene.");
            var player = source.PlayerPrefab;
            var enemy = source.EnemyPrefab;
            var elite = source.ElitePrefab;
            source.enabled = false;
            source.AutomaticTicks = false;
            if (source.Orbit != null) source.Orbit.enabled = false;
            if (source.Hud != null)
            {
                source.Hud.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(source.Hud.gameObject);
            }
            source.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(source.gameObject);
            var host = new GameObject("BenchmarkSession");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host, scene);
            BenchmarkSession session = null;
            try
            {
                session = host.AddComponent<BenchmarkSession>();
                session.Initialize(options, player, enemy, elite, camera);
                host.SetActive(true);
                return session;
            }
            catch
            {
                try { if (session != null) session.ReleaseResources(); }
                finally { UnityEngine.Object.Destroy(host); }
                throw;
            }
        }
    }
}
