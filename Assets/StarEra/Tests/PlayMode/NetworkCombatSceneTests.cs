using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkCombatSceneTests
    {
        [UnityTest]
        public IEnumerator ClientSceneUsesOwnedGhostViewsAndReleasesThemOnDisconnectOrDisable()
        {
            bool background = Application.runInBackground;
            Application.runInBackground = true;
            var scene = SceneManager.CreateScene("OnlinePresentation");
            NetworkSessionHost host = null;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                host = NetworkEntry.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }),
                    _ => Assert.Fail("Normal online entry must not auto quit."));
                var root = new GameObject("OnlineOwner");
                root.SetActive(false);
                SceneManager.MoveGameObjectToScene(root, scene);
                var template = GameObject.CreatePrimitive(PrimitiveType.Cube);
                template.transform.SetParent(root.transform);
                var prefab = template.AddComponent<ActorView>();
                prefab.Body = template.GetComponent<Renderer>();
                template.SetActive(false);
                var source = root.AddComponent<CombatSceneController>();
                source.PlayerPrefab = source.EnemyPrefab = source.ElitePrefab = prefab;
                var camera = new GameObject("OnlineCamera");
                camera.transform.SetParent(root.transform);
                source.Orbit = camera.AddComponent<OrbitCamera>();
                root.SetActive(true);
                yield return null;
                var online = root.GetComponent<NetworkCombatController>();
                Assert.That(online, Is.Not.Null, "The online Client branch must create its presentation controller.");
                online.AutomaticInput = false;
                yield return Wait(() => online.HasPlayer && online.Views.Count == 10);
                Assert.That(source.ActorCount, Is.Zero, "No offline authoritative world may be created.");
                Assert.That(source.enabled, Is.False);
                Assert.That(root.GetComponent<CombatInput>().enabled, Is.True);
                Assert.That(source.Orbit.enabled, Is.True);
                Assert.That(source.Orbit.Target, Is.Not.Null);
                foreach (var view in online.Views)
                {
                    Assert.That(view.transform.parent, Is.Null);
                    Assert.That(view.gameObject.scene, Is.EqualTo(scene));
                    Assert.That(view.gameObject.activeInHierarchy, Is.True);
                }
                float before = online.PlayerSnapshot.Position.x;
                var client = new NetworkCombatClient(host.Session);
                Assert.That(client.TrySend(new float2(1, 0), new float2(1, 0), CommandButtons.None), Is.True);
                yield return Wait(() => online.PlayerSnapshot.Position.x > before + 0.05f);
                Assert.That(source.Orbit.Target.position.x, Is.EqualTo(online.PlayerSnapshot.Position.x).Within(0.001f));
                root.SetActive(false);
                yield return null;
                Assert.That(online.Views, Is.Empty);
                Assert.That(source.Orbit.Target, Is.Null);
                root.SetActive(true);
                yield return Wait(() => online.Views.Count == 10);
                host.Session.RequestDisconnect();
                yield return Wait(() => !online.HasPlayer && online.Views.Count == 0);
                Assert.That(source.Orbit.Target, Is.Null);
            }
            finally
            {
                if (host != null) { host.Session.Dispose(); UnityEngine.Object.Destroy(host.gameObject); }
                Application.runInBackground = background;
            }
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            Assert.That(NetworkEntry.IsOnline, Is.False);
        }

        private static IEnumerator Wait(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 12) yield return null;
            Assert.That(ready(), Is.True, "Online presentation did not reach the expected lifecycle state.");
        }
    }
}
