using System.Collections;
using NUnit.Framework;
using StarEra.Client.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class StreamingLoadProbeTests
    {
        [UnityTest] public IEnumerator TheRealConsumerCreatesAcrossFramesAndReleasesInstancesBeforeItsAsset()
        {
            var scene = SceneManager.CreateScene("StreamingProbeOwner");
            var host = new GameObject("StreamingProbe");
            SceneManager.MoveGameObjectToScene(host, scene);
            var probe = host.AddComponent<StreamingLoadProbe>();
            try
            {
                yield return probe.Run();
                Assert.That(probe.Report, Is.Not.Null);
                Assert.That(probe.Report.passed, Is.True);
                Assert.That(probe.Report.created, Is.EqualTo(16));
                Assert.That(probe.Report.frames, Is.GreaterThanOrEqualTo(16));
                Assert.That(probe.Report.bundlesLoaded, Is.True);
                Assert.That(probe.Report.starts, Is.EqualTo(1));
                Assert.That(probe.Report.released, Is.EqualTo(1));
                Assert.That(probe.Report.activeHandles, Is.Zero);
                Assert.That(scene.GetRootGameObjects(), Has.Length.EqualTo(1));
            }
            finally { Object.Destroy(host); }
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
