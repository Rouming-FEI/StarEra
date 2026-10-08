using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Streaming;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class WorldStreamingControllerTests
    {
        private static CombatSceneController Create(Scene scene)
        {
            var root = new GameObject("WorldOwner"); root.SetActive(false); SceneManager.MoveGameObjectToScene(root, scene);
            var template = new GameObject("Template"); template.transform.SetParent(root.transform); template.SetActive(false);
            var view = template.AddComponent<ActorView>();
            var source = root.AddComponent<CombatSceneController>(); source.PlayerPrefab = source.EnemyPrefab = source.ElitePrefab = view;
            root.SetActive(true); source.AutomaticTicks = false; return source;
        }
        [UnityTest] public IEnumerator OfflineLoadingHidesViewsWhileTheSimulationAndInputRemainAvailable()
        {
            var scene = SceneManager.CreateScene("WorldOffline"); var source = Create(scene); yield return null;
            var assets = new WorldChunkStreamerTests.Source();
            var controller = source.gameObject.AddComponent<WorldStreamingController>(); controller.Initialize(source, assets);
            yield return null;
            Assert.That(controller.IsLoading, Is.True); Assert.That(controller.LoadingMessage, Is.Not.Empty);
            foreach (var view in source.Views) Assert.That(view.gameObject.activeSelf, Is.False);
            Assert.That(source.GetComponent<CombatInput>().enabled, Is.True);
            ulong tick = source.Tick;
            source.AdvanceOneTick(new CombatCommand { ActorId = source.PlayerId, Tick = tick + 1, Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(source.Tick, Is.GreaterThan(tick));
            assets.Complete(source.PlayerPrefab.gameObject);
            yield return Wait(() => { assets.Complete(source.PlayerPrefab.gameObject); return !controller.IsLoading; });
            foreach (var view in source.Views) Assert.That(view.gameObject.activeSelf, Is.True);
            controller.enabled = false; yield return null; yield return null;
            Assert.That(assets.Active, Is.Zero);
            controller.enabled = true; yield return null;
            Assert.That(controller.Stream, Is.Not.Null, "Re-enabling the owner must restart streaming.");
            yield return Wait(() => { assets.Complete(source.PlayerPrefab.gameObject); return !controller.IsLoading; });
            controller.enabled = false; yield return null; yield return null;
            Assert.That(assets.Active, Is.Zero);
            yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator RealUdpClientKeepsReceivingAndMovingWhileItsRegionIsHidden()
        {
            bool background = Application.runInBackground; Application.runInBackground = true;
            var scene = SceneManager.CreateScene("WorldOnline"); NetworkSessionHost host = null;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                host = NetworkEntry.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }), _ => Assert.Fail("Unexpected exit."));
                var source = Create(scene); var online = source.GetComponent<NetworkCombatController>(); online.AutomaticInput = false;
                var assets = new WorldChunkStreamerTests.Source();
                var controller = source.gameObject.AddComponent<WorldStreamingController>(); controller.Initialize(source, assets);
                yield return Wait(() => online.HasPlayer && online.Views.Count == 10); yield return null;
                Assert.That(controller.IsLoading, Is.True);
                foreach (var view in online.Views) Assert.That(view.gameObject.activeSelf, Is.False);
                var before = online.PlayerSnapshot;
                var client = new NetworkCombatClient(host.Session);
                Assert.That(client.TrySend(new float2(1, 0), new float2(1, 0), CommandButtons.None), Is.True);
                yield return Wait(() => online.PlayerSnapshot.Position.x > before.Position.x + 0.01f);
                Assert.That(online.PlayerSnapshot.Generation, Is.EqualTo(before.Generation));
                Assert.That(controller.IsLoading, Is.True);
                yield return Wait(() => { assets.Complete(source.PlayerPrefab.gameObject); return !controller.IsLoading; });
                yield return null;
                foreach (var view in online.Views) Assert.That(view.gameObject.activeSelf, Is.True);
                host.Session.RequestDisconnect();
                yield return Wait(() => !online.HasPlayer); yield return null; yield return null; yield return null;
                Assert.That(assets.Active, Is.Zero, "A disconnected client must release its map even while its owner remains enabled.");
                Assert.That(controller.Stream.ReadyCount, Is.Zero);
                controller.enabled = false; yield return null; yield return null;
                Assert.That(assets.Active, Is.Zero);
            }
            finally
            {
                if (host != null) { host.Session.Dispose(); UnityEngine.Object.Destroy(host.gameObject); }
                Application.runInBackground = background;
            }
            yield return SceneManager.UnloadSceneAsync(scene);
        }
        private static IEnumerator Wait(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed.TotalSeconds < 12) yield return null;
            Assert.That(ready(), Is.True, "World presentation timeout.");
        }
    }
}
