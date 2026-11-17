using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Benchmark;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class BenchmarkSceneTests
    {
        private Scene loaded;
        private GameObject inactiveHost;
        private string folder;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (inactiveHost != null)
            {
                // RED fallback: make the old implementation eligible for OnDestroy cleanup.
                inactiveHost.SetActive(true);
                UnityEngine.Object.Destroy(inactiveHost);
            }
            if (loaded.IsValid() && loaded.isLoaded) yield return SceneManager.UnloadSceneAsync(loaded);
            yield return null;
            if (folder == null) yield break;
            string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StarEraBenchmarkTests")) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(folder).StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator BenchmarkTakesOverBeforeTheNormalControllerSpawnsTenViews()
        {
            folder = Path.Combine(Path.GetTempPath(), "StarEraBenchmarkTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            // Unity creates the current Player log before the scene-loaded benchmark hook runs.
            File.WriteAllText(Path.Combine(folder, "player.log"), "current startup log");
            var options = BenchmarkOptions.Parse(new[] { "--benchmark", "--benchmark-mode", "DotsJobs",
                "--benchmark-count", "200", "--benchmark-id", "scene-test", "--benchmark-output", folder });
            BenchmarkSession session = null;
            Exception failure = null;
            void Loaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.name != "GrayboxCombat") return;
                loaded = scene;
                try { session = BenchmarkBootstrap.InstallForScene(scene, options); }
                catch (Exception error) { failure = error; }
            }
            SceneManager.sceneLoaded += Loaded;
            try
            {
                yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
                Assert.That(failure, Is.Null, failure?.ToString());
                yield return null;
                Assert.That(session, Is.Not.Null);
                Assert.That(session.Views.Count, Is.EqualTo(200));
                Assert.That(File.ReadAllText(Path.Combine(folder, "player.log")), Is.EqualTo("current startup log"));
                Assert.That(UnityEngine.Object.FindObjectsByType<ActorView>(FindObjectsSortMode.None).Length, Is.EqualTo(200));
                Assert.That(UnityEngine.Object.FindObjectsByType<CombatSceneController>(FindObjectsSortMode.None), Is.Empty);
                Camera pressureCamera = null;
                foreach (var root in loaded.GetRootGameObjects())
                    if (root.GetComponentInChildren<Camera>() != null) pressureCamera = root.GetComponentInChildren<Camera>();
                Assert.That(pressureCamera, Is.Not.Null);
                Assert.That(pressureCamera.orthographic, Is.True);
                Assert.That(UnityEngine.Object.FindObjectsByType<CombatHud>(FindObjectsSortMode.None), Is.Empty);
                for (int index = 0; index < session.Views.Count; index++)
                    Assert.That(session.Views[index].transform.parent, Is.Null);
            }
            finally
            {
                SceneManager.sceneLoaded -= Loaded;
                if (session != null) UnityEngine.Object.Destroy(session.gameObject);
            }
            yield return null;
            Assert.That(UnityEngine.Object.FindObjectsByType<ActorView>(FindObjectsSortMode.None), Is.Empty);
        }

        [UnityTest]
        public IEnumerator InactiveInitializedSessionCanReleaseItsWorldBeforeItsFirstActivation()
        {
            folder = Path.Combine(Path.GetTempPath(), "StarEraBenchmarkTests", Guid.NewGuid().ToString("N"));
            var options = BenchmarkOptions.Parse(new[] { "--benchmark", "--benchmark-mode", "DotsJobs",
                "--benchmark-count", "200", "--benchmark-id", "inactive-test", "--benchmark-output", folder });
            BenchmarkSession session = null;
            Exception failure = null;
            int worldsBefore = 0;
            void Loaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.name != "GrayboxCombat") return;
                loaded = scene;
                try
                {
                    CombatSceneController source = null;
                    foreach (var root in scene.GetRootGameObjects())
                        if (root.TryGetComponent(out CombatSceneController controller)) source = controller;
                    Assert.That(source, Is.Not.Null);
                    source.enabled = false;
                    source.gameObject.SetActive(false);
                    inactiveHost = new GameObject("InactiveBenchmarkCancellation");
                    inactiveHost.SetActive(false);
                    SceneManager.MoveGameObjectToScene(inactiveHost, scene);
                    session = inactiveHost.AddComponent<BenchmarkSession>();
                    worldsBefore = WorldCount();
                    session.Initialize(options, source.PlayerPrefab, source.EnemyPrefab, source.ElitePrefab,
                        source.Orbit.GetComponent<Camera>());
                }
                catch (Exception error) { failure = error; }
            }
            SceneManager.sceneLoaded += Loaded;
            try
            {
                yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
                Assert.That(failure, Is.Null, failure?.ToString());
                Assert.That(session, Is.Not.Null);
                Assert.That(inactiveHost.activeSelf, Is.False);
                Assert.That(WorldCount(), Is.EqualTo(worldsBefore + 1));
                Assert.That(session.Views.Count, Is.EqualTo(200));
                Assert.DoesNotThrow(() => session.ReleaseResources());
                Assert.DoesNotThrow(() => session.ReleaseResources());
                Assert.That(WorldCount(), Is.EqualTo(worldsBefore));
                yield return null;
                Assert.That(UnityEngine.Object.FindObjectsByType<ActorView>(FindObjectsSortMode.None), Is.Empty);
            }
            finally { SceneManager.sceneLoaded -= Loaded; }
        }

        private static int WorldCount()
        {
            int count = 0;
            foreach (var world in Unity.Entities.World.All) count++;
            return count;
        }
    }
}
