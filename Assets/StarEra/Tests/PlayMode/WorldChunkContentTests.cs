using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client.Streaming;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class WorldChunkContentTests
    {
        [UnityTest] public IEnumerator All64BundledTilesLoadAtTheirOwnOriginsAndReleaseAfterTraversal()
        {
            var scene = SceneManager.CreateScene("WorldContentTraversal");
            var source = new AddressablePrefabSource();
            var watch = Stopwatch.StartNew();
            using (var stream = new WorldChunkStreamer(scene, source, new WorldChunkPlan(loadRadius: 10, keepRadius: 20, exitDelay: 0)))
            {
                for (int index = 0; index < WorldChunkPlan.Count; index++)
                {
                    float2 origin = WorldChunkPlan.Origin(index), position = origin + 64;
                    while (!stream.IsReady(position) && watch.Elapsed.TotalSeconds < 60)
                    {
                        stream.Pump(position, 0, watch.Elapsed.TotalSeconds);
                        Assert.That(stream.Error(position), Is.Null, $"Chunk {index} must exist in built content.");
                        yield return null;
                    }
                    Assert.That(stream.IsReady(position), Is.True, $"Chunk {index} timed out.");
                    var root = GameObject.Find("WorldChunk_" + index);
                    Assert.That(root, Is.Not.Null);
                    Assert.That(root.scene, Is.EqualTo(scene));
                    Assert.That(root.transform.position, Is.EqualTo(new Vector3(origin.x, 0, origin.y)));
                    var surface = root.GetComponentInChildren<BoxCollider>();
                    Assert.That(surface, Is.Not.Null);
                    Physics.SyncTransforms();
                    Assert.That(surface.bounds.min.x, Is.EqualTo(origin.x).Within(0.001));
                    Assert.That(surface.bounds.max.x, Is.EqualTo(origin.x + 128).Within(0.001));
                    Assert.That(surface.bounds.min.z, Is.EqualTo(origin.y).Within(0.001));
                    Assert.That(surface.bounds.max.z, Is.EqualTo(origin.y + 128).Within(0.001));
                    Assert.That(stream.ReadyCount, Is.EqualTo(1));
                }
                Assert.That(source.Started, Is.EqualTo(64));
                Assert.That(AssetBundle.GetAllLoadedAssetBundles(), Is.Not.Empty);
            }
            yield return null; yield return null;
            Assert.That(source.ActiveHandles, Is.Zero);
            Assert.That(source.Released, Is.EqualTo(64));
            yield return SceneManager.UnloadSceneAsync(scene);
        }
    }
}
