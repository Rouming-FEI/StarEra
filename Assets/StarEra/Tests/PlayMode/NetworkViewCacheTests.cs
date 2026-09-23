using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Networking;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkViewCacheTests
    {
        [UnityTest] public IEnumerator AoiExitHidesTheViewAndReentryReusesItUntilDisconnect()
        {
            bool background = Application.runInBackground;
            Application.runInBackground = true;
            var scene = SceneManager.CreateScene("OnlineViewCache");
            NetworkSessionHost host = null;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                host = NetworkEntry.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1",
                    "--port", server.BoundPort.ToString() }), _ => Assert.Fail("Unexpected automatic quit."));
                var root = new GameObject("Owner");
                root.SetActive(false);
                SceneManager.MoveGameObjectToScene(root, scene);
                var template = new GameObject("Template");
                template.transform.SetParent(root.transform);
                template.SetActive(false);
                var prefab = template.AddComponent<ActorView>();
                var source = root.AddComponent<CombatSceneController>();
                source.PlayerPrefab = source.EnemyPrefab = source.ElitePrefab = prefab;
                root.SetActive(true);
                yield return null;
                var online = root.GetComponent<NetworkCombatController>();
                online.AutomaticInput = false;
                yield return Wait(() => online.Views.Count == 10);
                ActorView original = Find(online, 1);
                server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
                var manager = server.World.EntityManager;
                using (var query = manager.CreateEntityQuery(typeof(CombatAoiSettings)))
                {
                    var settings = query.GetSingleton<CombatAoiSettings>(); settings.ExitDelayTicks = 0;
                    manager.SetComponentData(query.GetSingletonEntity(), settings);
                }
                Move(server, new float2(200, 64));
                yield return Wait(() => online.Views.Count == 9);
                yield return null;
                Assert.That(original != null, Is.True, "An AOI exit must cache the presentation object.");
                Assert.That(original.gameObject.activeSelf, Is.False);
                Move(server, new float2(64));
                yield return Wait(() => online.Views.Count == 10);
                Assert.That(Find(online, 1), Is.SameAs(original));
                Assert.That(original.gameObject.activeInHierarchy, Is.True);
                Move(server, new float2(200, 64));
                yield return Wait(() => online.Views.Count == 9);
                host.Session.RequestDisconnect();
                yield return Wait(() => !online.HasPlayer && online.Views.Count == 0);
                yield return null;
                Assert.That(original == null, Is.True, "Disconnect must release cached and active views.");
            }
            finally
            {
                if (host != null) { host.Session.Dispose(); UnityEngine.Object.Destroy(host.gameObject); }
                Application.runInBackground = background;
            }
            yield return SceneManager.UnloadSceneAsync(scene);
        }
        private static ActorView Find(NetworkCombatController online, int id)
        {
            foreach (var view in online.Views) if (view.ActorId == id) return view;
            throw new InvalidOperationException("View missing.");
        }
        private static void Move(NetworkSession server, float2 position)
        {
            var manager = server.World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var ghost = manager.GetComponentData<CombatGhostState>(entity);
                if (ghost.State.Id != 1) continue;
                ghost.State.Position = ghost.State.PreviousPosition = position;
                manager.SetComponentData(entity, ghost);
            }
        }
        private static IEnumerator Wait(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed.TotalSeconds < 12) yield return null;
            Assert.That(ready(), Is.True, "Online AOI presentation timeout.");
        }
    }
}
