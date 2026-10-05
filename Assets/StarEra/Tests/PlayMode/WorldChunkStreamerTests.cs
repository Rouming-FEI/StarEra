using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Client.Streaming;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class WorldChunkStreamerTests
    {
        public sealed class Source : IAssetLoadSource<GameObject>
        {
            public sealed class Operation : IAssetLoadOperation<GameObject>
            {
                public bool IsDone { get; set; }
                public GameObject Result { get; set; }
                public string Error { get; set; }
                public int Releases;
                public Action BeforeRelease;
                public void Dispose() { BeforeRelease?.Invoke(); Assert.That(++Releases, Is.EqualTo(1)); }
            }
            public readonly List<Operation> Operations = new List<Operation>();
            public readonly List<string> Keys = new List<string>();
            public IAssetLoadOperation<GameObject> Start(string key)
            { Keys.Add(key); var value = new Operation(); Operations.Add(value); return value; }
            public void Complete(GameObject template)
            { foreach (var value in Operations) { value.Result = template; value.IsDone = true; } }
            public int Active { get { int count = 0; foreach (var value in Operations) if (value.Releases == 0) count++; return count; } }
        }
        [UnityTest] public IEnumerator CreatingAndActivationAreSeparateFramesAndUnloadingWaitsForDestruction()
        {
            var scene = SceneManager.CreateScene("ChunkOwnership");
            var template = new GameObject("Tile"); SceneManager.MoveGameObjectToScene(template, scene);
            var source = new Source();
            using (var stream = new WorldChunkStreamer(scene, source, new WorldChunkPlan(loadRadius: 10, keepRadius: 20, exitDelay: 0)))
            {
                stream.Pump(new float2(64), 0, 0);
                Assert.That(source.Keys, Is.EqualTo(new[] { "starera/v1/world/chunk-0-0" }));
                Assert.That(stream.IsReady(new float2(64)), Is.False);
                source.Complete(template); stream.Pump(new float2(64), 0, 1);
                Assert.That(stream.State(0), Is.EqualTo(WorldChunkState.Creating));
                Assert.That(stream.IsReady(new float2(64)), Is.False);
                yield return null;
                stream.Pump(new float2(64), 0, 2);
                Assert.That(stream.IsReady(new float2(64)), Is.True);
                var root = GameObject.Find("WorldChunk_0"); Assert.That(root, Is.Not.Null);
                source.Operations[0].BeforeRelease = () => Assert.That(root == null, Is.True, "Destroy must finish before Release.");
                stream.Pump(new float2(960), 0, 3);
                Assert.That(root.activeSelf, Is.False); Assert.That(source.Operations[0].Releases, Is.Zero);
                yield return null;
                stream.Pump(new float2(960), 0, 4);
                Assert.That(source.Operations[0].Releases, Is.EqualTo(1));
            }
            yield return null;
            UnityEngine.Object.Destroy(template); yield return SceneManager.UnloadSceneAsync(scene);
            Assert.That(source.Active, Is.Zero);
        }
        [UnityTest] public IEnumerator TeleportCancelsOldCreationAndLateCompletionCannotActivateIt()
        {
            var scene = SceneManager.CreateScene("ChunkTeleport");
            var template = new GameObject("Tile"); SceneManager.MoveGameObjectToScene(template, scene);
            var source = new Source();
            using (var stream = new WorldChunkStreamer(scene, source, new WorldChunkPlan(loadRadius: 10, keepRadius: 20)))
            {
                stream.Pump(new float2(64), 0, 0); source.Complete(template);
                stream.Pump(new float2(64), 0, 1);
                stream.Pump(new float2(960), 0, 2);
                source.Complete(template); yield return null;
                stream.Pump(new float2(960), 0, 3); yield return null;
                stream.Pump(new float2(960), 0, 4);
                Assert.That(stream.IsReady(new float2(64)), Is.False);
                Assert.That(GameObject.Find("WorldChunk_0"), Is.Null);
                Assert.That(stream.IsReady(new float2(960)), Is.True);
            }
            yield return null; yield return null;
            Assert.That(source.Active, Is.Zero);
            UnityEngine.Object.Destroy(template); yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator ExhaustedFailuresDoNotCreateNewAttemptsUntilTheDemandLeaves()
        {
            var scene = SceneManager.CreateScene("ChunkFailure"); var source = new Source();
            using (var stream = new WorldChunkStreamer(scene, source, new WorldChunkPlan(loadRadius: 10, keepRadius: 20)))
            {
                for (int tick = 0; tick < 8; tick++)
                {
                    stream.Pump(new float2(64), 0, tick);
                    foreach (var operation in source.Operations) { operation.IsDone = true; operation.Error = "offline"; }
                    yield return null;
                }
                Assert.That(stream.State(0), Is.EqualTo(WorldChunkState.Failed));
                Assert.That(stream.Error(new float2(64)), Does.Contain("offline"));
                Assert.That(source.Operations.Count, Is.EqualTo(3));
                Assert.That(stream.IsReady(new float2(64)), Is.False);
            }
            Assert.That(source.Active, Is.Zero); yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator DisposeTransfersDeferredDestructionToAnIndependentOwner()
        {
            var scene = SceneManager.CreateScene("ChunkDispose"); var source = new Source();
            var template = new GameObject("Tile"); SceneManager.MoveGameObjectToScene(template, scene);
            var stream = new WorldChunkStreamer(scene, source, new WorldChunkPlan(loadRadius: 10, keepRadius: 20));
            stream.Pump(new float2(64), 0, 0); source.Complete(template);
            stream.Pump(new float2(64), 0, 1); yield return null; stream.Pump(new float2(64), 0, 2);
            Assert.That(stream.ReadyCount, Is.EqualTo(1));
            var root = GameObject.Find("WorldChunk_0");
            source.Operations[0].BeforeRelease = () => Assert.That(root == null, Is.True);
            stream.Dispose(); stream.Dispose();
            Assert.That(source.Active, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => stream.Pump(0, 0, 3));
            yield return SceneManager.UnloadSceneAsync(scene); yield return null; yield return null;
            Assert.That(source.Active, Is.Zero);
        }
    }
}
