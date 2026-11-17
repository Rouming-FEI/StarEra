using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class WorldStreamingEntryTests
    {
        [Test] public void OrdinaryPlayAndRealClientsStreamWhileOtherValidationModesKeepTheirOwnEntry()
        {
            Assert.That(WorldStreamingEntry.ShouldInstall(new[] { "StarEra.exe" }), Is.True);
            Assert.That(WorldStreamingEntry.ShouldInstall(new[] { "--connect", "127.0.0.1" }), Is.True);
            foreach (string mode in new[] { "--server", "--benchmark", "--smoke", "--streaming-smoke" })
                Assert.That(WorldStreamingEntry.ShouldInstall(new[] { mode }), Is.False, mode);
        }
        [UnityTest] public IEnumerator TheActualSceneInstallsBeforeCombatStartAndLoadsItsBundledArea()
        {
            Scene loaded = default; WorldStreamingController streaming = null;
            void Install(Scene scene, LoadSceneMode mode)
            { if (scene.name == "GrayboxCombat") streaming = WorldStreamingEntry.InstallForScene(scene); }
            SceneManager.sceneLoaded += Install;
            try
            {
                yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
                loaded = SceneManager.GetSceneByName("GrayboxCombat");
                Assert.That(streaming, Is.Not.Null);
                var source = streaming.GetComponent<CombatSceneController>(); source.AutomaticTicks = false;
                Assert.That(streaming.Stream, Is.Not.Null);
                var watch = Stopwatch.StartNew();
                while (streaming.IsLoading && watch.Elapsed.TotalSeconds < 15) yield return null;
                Assert.That(streaming.IsLoading, Is.False);
                Assert.That(streaming.LoadingMessage, Is.Empty);
                foreach (var view in source.Views) Assert.That(view.gameObject.activeInHierarchy, Is.True);
                foreach (var root in loaded.GetRootGameObjects())
                    if (root.name == "ArenaGround") Assert.That(root.activeSelf, Is.False);
            }
            finally
            {
                SceneManager.sceneLoaded -= Install;
                if (loaded.IsValid()) SceneManager.UnloadSceneAsync(loaded);
            }
            yield return null; yield return null;
        }
    }
}
