using System.Collections;
using NUnit.Framework;
using StarEra.Client.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class WorldStreamingSmokeTests
    {
        [UnityTest] public IEnumerator TheNativeProbeTraversesTheMapAndVerifiesTeleportBoundaryAndRelease()
        {
            var scene = SceneManager.CreateScene("WorldSmoke");
            var owner = new GameObject("WorldSmoke"); SceneManager.MoveGameObjectToScene(owner, scene);
            var smoke = owner.AddComponent<WorldStreamingSmoke>();
            yield return smoke.Run();
            Assert.That(smoke.Report, Is.Not.Null);
            var result = smoke.Report;
            Assert.That(result.passed && result.teleport && result.boundary && result.bundlesLoaded, Is.True);
            Assert.That(result.visited, Is.EqualTo(64)); Assert.That(result.starts, Is.GreaterThanOrEqualTo(65));
            Assert.That(result.starts, Is.EqualTo(result.released)); Assert.That(result.activeHandles, Is.Zero);
            Assert.That(result.frames, Is.GreaterThan(64));
            Assert.That(result.pumpMaxMilliseconds, Is.GreaterThanOrEqualTo(result.pumpP99Milliseconds));
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
