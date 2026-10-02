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
    public class StreamingProbeLaunchTests
    {
        [UnityTest] public IEnumerator ExplicitEntryTakesOverBeforeNormalCombatStartsAndCompletesWithExitZero()
        {
            var scene = SceneManager.CreateScene("StreamingLaunch");
            var root = new GameObject("CombatOwner"); root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var source = root.AddComponent<CombatSceneController>();
            root.SetActive(true);
            int exit = -1;
            try
            {
                var probe = StreamingProbeLauncher.InstallForScene(scene, code => exit = code);
                Assert.That(probe, Is.Not.Null);
                Assert.That(source.enabled, Is.False);
                Assert.That(source.GetComponent<CombatInput>().enabled, Is.False);
                var watch = Stopwatch.StartNew();
                while (exit < 0 && watch.Elapsed.TotalSeconds < 20) yield return null;
                Assert.That(exit, Is.Zero);
                Assert.That(probe.Report.passed, Is.True);
                Assert.That(source.Views, Is.Empty);
            }
            finally { Object.Destroy(root); }
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
