using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkAoiBoundaryTests
    {
        [UnityTest]
        public IEnumerator BorderRetentionSpatialIsolationAndDisconnectUseTheActualRelevantSet()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(
                    new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                yield return Wait(() => Count(client) == 10, "Initial baseline.");
                server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
                var manager = server.World.EntityManager;
                using (var query = manager.CreateEntityQuery(typeof(CombatAoiSettings)))
                {
                    var settings = query.GetSingleton<CombatAoiSettings>();
                    settings.ExitDelayTicks = 120;
                    manager.SetComponentData(query.GetSingletonEntity(), settings);
                }
                // Wait for the configuration reset while all actors still lie in the entry radius.
                ulong tick = Status(server).Tick;
                yield return Wait(() => Status(server).Tick > tick + 4, "Configuration adoption.");
                float2 center = default;
                Entity target = Entity.Null;
                using (var query = manager.CreateEntityQuery(typeof(CombatGhostState)))
                using (var actors = query.ToEntityArray(Allocator.Temp))
                    foreach (var actor in actors)
                    {
                        var state = manager.GetComponentData<CombatGhostState>(actor);
                        if (state.OwnerEpoch == client.Status.ConnectionEpoch) center = state.State.Position;
                        if (state.State.Id == 1) target = actor;
                    }
                Assert.That(target, Is.Not.EqualTo(Entity.Null));
                Move(manager, target, center + new float2(70, 0));
                tick = Status(server).Tick;
                yield return Wait(() => Status(server).Tick >= tick + 20, "Retained annulus.");
                Assert.That(Count(client), Is.EqualTo(10));
                Move(manager, target, center + new float2(81, 0));
                tick = Status(server).Tick;
                yield return Wait(() => Status(server).Tick >= tick + 20, "Short excursion.");
                Assert.That(Status(server).RelevantPairs, Is.EqualTo(10));
                Move(manager, target, center + new float2(79, 0));
                tick = Status(server).Tick;
                yield return Wait(() => Status(server).Tick > tick + 4, "Cancel the exit timer.");
                Move(manager, target, center + new float2(81, 0));
                yield return Wait(() => Count(client) == 9 && Status(server).RelevantPairs == 9, "Continuous exit delay.");
                Move(manager, target, center + new float2(70, 0));
                tick = Status(server).Tick;
                yield return Wait(() => Status(server).Tick >= tick + 20, "Outside the entry radius.");
                Assert.That(Status(server).RelevantPairs, Is.EqualTo(9));
                Move(manager, target, center + new float2(63, 0));
                yield return Wait(() => Count(client) == 10, "Entry baseline.");
                manager.AddComponentData(target, new CombatAoiSpace { Region = 1 });
                yield return Wait(() => Count(client) == 9, "Region isolation.");
                manager.SetComponentData(target, new CombatAoiSpace { Height = 13 });
                yield return Wait(() => Status(server).RelevantPairs == 9, "Height isolation.");
                manager.RemoveComponent<CombatAoiSpace>(target);
                yield return Wait(() => Count(client) == 10, "Return to the flat region.");
                client.RequestDisconnect();
                yield return Wait(() => server.Status.ActiveConnections == 0 && Status(server).Observers == 0,
                    "Disconnect observer cleanup.");
                Assert.That(Status(server).RelevantPairs, Is.Zero);
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        private static void Move(EntityManager manager, Entity target, float2 position)
        {
            manager.CompleteAllTrackedJobs();
            var state = manager.GetComponentData<CombatGhostState>(target);
            state.State.Position = state.State.PreviousPosition = position;
            manager.SetComponentData(target, state);
        }
        private static int Count(NetworkSession client)
        {
            using var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            return query.CalculateEntityCount();
        }
        private static CombatAoiStatus Status(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatAoiStatus));
            return query.GetSingleton<CombatAoiStatus>();
        }
        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }
    }
}
