using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkAoiTests
    {
        private bool background;
        [SetUp] public void SetUp()
        {
            background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
        }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = background;

        [UnityTest]
        public IEnumerator TwoObserversReceiveDifferentSetsAndReentryRestoresTheCurrentBaseline()
        {
            using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
            using var first = Client(server.BoundPort);
            using var second = Client(server.BoundPort);
            yield return Wait(() => States(first).Count == 11 && States(second).Count == 11, "Initial baseline missing.");
            // Stop the authoritative bridge only in this fixture, then move its published snapshot.
            server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
            var one = Owned(first);
            var two = Owned(second);
            Move(server, one.State.Id, new float2(64));
            Move(server, two.State.Id, new float2(600));
            yield return Wait(() => States(first).Count == 10 && States(second).Count == 1,
                "AOI must remove the remote player, keep each owner and independently filter distant enemies.");
            Assert.That(Owned(second).State.Id, Is.EqualTo(two.State.Id));
            Assert.That(math.distance(Owned(second).State.Position, new float2(600)), Is.LessThan(0.01f));
            Move(server, two.State.Id, new float2(70, 64));
            yield return Wait(() => States(first).Count == 11 && States(second).Count == 11,
                "Reentry must spawn the same actor from its current complete baseline.");
            CombatGhostState restored = default;
            foreach (var value in States(first)) if (value.State.Id == two.State.Id) restored = value;
            Assert.That(restored.State.Generation, Is.EqualTo(two.State.Generation));
            Assert.That(math.distance(restored.State.Position, new float2(70, 64)), Is.LessThan(0.01f));
            Assert.That(restored.SessionId, Is.EqualTo(server.Status.SessionId));
        }

        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        private static List<CombatGhostState> States(NetworkSession session)
        {
            using var query = session.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            using var states = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
            return new List<CombatGhostState>(states.ToArray());
        }
        private static CombatGhostState Owned(NetworkSession client)
        {
            var manager = client.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == client.Status.NetworkId)
                    return manager.GetComponentData<CombatGhostState>(entity);
            throw new InvalidOperationException("Owner ghost missing.");
        }
        private static void Move(NetworkSession server, int id, float2 position)
        {
            var manager = server.World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var value = manager.GetComponentData<CombatGhostState>(entity);
                if (value.State.Id != id) continue;
                value.State.Position = value.State.PreviousPosition = position;
                manager.SetComponentData(entity, value);
                return;
            }
            throw new InvalidOperationException("Server actor missing.");
        }
        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }
    }
}
