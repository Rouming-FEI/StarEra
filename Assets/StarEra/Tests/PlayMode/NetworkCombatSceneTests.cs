using System;
using System.Collections;
using System.Collections.Generic;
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
        public IEnumerator LoadingTheActualOnlineSceneWaitsForItsOwnerSceneToBeReady()
        {
            bool background = Application.runInBackground;
            Application.runInBackground = true;
            NetworkSessionHost host = null;
            Scene loaded = default;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                host = NetworkEntry.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1",
                    "--port", server.BoundPort.ToString() }), _ => Assert.Fail("Unexpected automatic quit."));
                yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
                loaded = SceneManager.GetSceneByName("GrayboxCombat");
                NetworkCombatController online = null;
                foreach (var root in loaded.GetRootGameObjects())
                {
                    var candidate = root.GetComponentInChildren<NetworkCombatController>(true);
                    if (candidate != null) online = candidate;
                }
                Assert.That(online, Is.Not.Null);
                online.AutomaticInput = false;
                yield return Wait(() => online.HasPlayer && online.Views.Count == 10, "loaded scene presentation");
                foreach (var view in online.Views)
                    Assert.That(view.gameObject.scene, Is.EqualTo(loaded));
                var views = new List<ActorView>(online.Views);
                yield return SceneManager.UnloadSceneAsync(loaded);
                loaded = default;
                foreach (var view in views) Assert.That(view == null, Is.True);
            }
            finally
            {
                if (loaded.IsValid()) SceneManager.UnloadSceneAsync(loaded);
                if (host != null) { host.Session.Dispose(); UnityEngine.Object.Destroy(host.gameObject); }
                Application.runInBackground = background;
            }
            yield return null;
        }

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
                yield return Wait(() => online.HasPlayer && online.Views.Count == 10, "initial ghosts and local player");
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
                yield return Wait(() => online.PlayerSnapshot.Position.x > before + 0.05f, "authoritative movement input");
                yield return AssertLocalPose(host.Session, online, source.Orbit);
                yield return AssertRemotePose(host.Session, online);
                root.SetActive(false);
                yield return null;
                Assert.That(online.Views, Is.Empty);
                Assert.That(source.Orbit.Target, Is.Null);
                root.SetActive(true);
                yield return Wait(() => online.Views.Count == 10, "views after re-enable");
                host.Session.RequestDisconnect();
                yield return Wait(() => !online.HasPlayer && online.Views.Count == 0, "disconnect cleanup");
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

        private static IEnumerator AssertLocalPose(NetworkSession session, NetworkCombatController online, OrbitCamera orbit)
        {
            var client = new NetworkCombatClient(session);
            var snapshots = new List<NetworkActorSnapshot>();
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 12)
            {
                client.Read(snapshots);
                foreach (var actor in snapshots)
                {
                    if (!actor.IsLocal || !actor.HasPrediction
                        || math.distance(actor.LocalPrediction.Position, actor.State.Position) < 0.0001f) continue;
                    typeof(NetworkCombatController).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.NonPublic).Invoke(online, null);
                    Assert.That(online.PlayerSnapshot, Is.EqualTo(actor.State), "HUD snapshot must remain authoritative.");
                    Assert.That(orbit.Target.position.x, Is.EqualTo(actor.LocalPrediction.Position.x).Within(0.00001f));
                    Assert.That(orbit.Target.position.z, Is.EqualTo(actor.LocalPrediction.Position.y).Within(0.00001f));
                    yield break;
                }
                yield return null;
            }
            Assert.Fail("The local view must consume its predicted pose independently of the authoritative HUD snapshot.");
        }

        private static IEnumerator AssertRemotePose(NetworkSession session, NetworkCombatController online)
        {
            var client = new NetworkCombatClient(session);
            var snapshots = new List<NetworkActorSnapshot>();
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 12)
            {
                client.Read(snapshots);
                foreach (var actor in snapshots)
                {
                    if (actor.IsLocal || !actor.Presentation.IsValid
                        || math.distance(actor.State.Position, actor.Presentation.Position) < 0.0001f) continue;
                    // Run the actual view consumer before another network update changes the sampled frame.
                    typeof(NetworkCombatController).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.NonPublic).Invoke(online, null);
                    foreach (var view in online.Views)
                    {
                        if (view.ActorId != actor.State.Id) continue;
                        Assert.That(view.transform.position.x, Is.EqualTo(actor.Presentation.Position.x).Within(0.00001f));
                        Assert.That(view.transform.position.z, Is.EqualTo(actor.Presentation.Position.y).Within(0.00001f));
                        Assert.That(view.transform.forward.x, Is.EqualTo(actor.Presentation.Forward.x).Within(0.0001f));
                        Assert.That(view.transform.forward.z, Is.EqualTo(actor.Presentation.Forward.y).Within(0.0001f));
                        yield break;
                    }
                }
                yield return null;
            }
            Assert.Fail("A moving remote view must consume its independent timestamp-smoothed pose.");
        }

        private static IEnumerator Wait(Func<bool> ready, string expected)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 12) yield return null;
            Assert.That(ready(), Is.True, "Online presentation did not reach: " + expected);
        }
    }
}
