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
    public class NetworkInterestTests
    {
        [UnityTest]
        public IEnumerator SnapshotCadenceFollowsEachObserverAndSwapsWithoutDespawn()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var first = Client(server.BoundPort);
                using var second = Client(server.BoundPort);
                yield return Wait(() => Count(first) == 11 && Count(second) == 11, "Initial baseline.");
                server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
                int ownerA = Owner(first), ownerB = Owner(second);
                Position(server, ownerA, new float2(32, 64));
                Position(server, ownerB, new float2(88, 64));
                Position(server, 1, new float2(36, 64));
                Position(server, 2, new float2(84, 64));
                for (int frame = 0; frame < 80; frame++) { Stamp(server); yield return null; }
                var one = new int[4];
                yield return Measure(server, first, second, one);
                Assert.That(one[0], Is.GreaterThan(one[1] * 2), "Observer A must receive its nearby group more often.");
                Assert.That(one[3], Is.GreaterThan(one[2] * 2), "Observer B must have an independent cadence.");
                Assert.That(one[1], Is.GreaterThan(0)); Assert.That(one[2], Is.GreaterThan(0));
                Position(server, ownerA, new float2(88, 64));
                Position(server, ownerB, new float2(32, 64));
                for (int frame = 0; frame < 80; frame++) { Stamp(server); yield return null; }
                var two = new int[4];
                yield return Measure(server, first, second, two);
                Assert.That(two[1], Is.GreaterThan(two[0] * 2));
                Assert.That(two[2], Is.GreaterThan(two[3] * 2));
                Assert.That(two[0], Is.GreaterThan(0)); Assert.That(two[3], Is.GreaterThan(0));
                UnityEngine.Debug.Log($"[StarEra.InterestTest] cadence initial={string.Join(",", one)} swapped={string.Join(",", two)}");
                Assert.That(Count(first), Is.EqualTo(11)); Assert.That(Count(second), Is.EqualTo(11));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        private static IEnumerator Measure(NetworkSession server, NetworkSession first, NetworkSession second, int[] counts)
        {
            var last = new Dictionary<int, int>();
            for (int frame = 0; frame < 180; frame++)
            {
                Stamp(server);
                yield return null;
                Capture(first, 0, last, counts); Capture(second, 2, last, counts);
            }
        }
        private static void Capture(NetworkSession client, int offset, Dictionary<int, int> last, int[] counts)
        {
            var manager = client.World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(SnapshotData));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                int id = manager.GetComponentData<CombatGhostState>(entity).State.Id;
                if (id != 1 && id != 2) continue;
                int key = offset + id - 1;
                int index = manager.GetComponentData<SnapshotData>(entity).LatestIndex;
                if (last.TryGetValue(key, out int previous) && previous != index) counts[key]++;
                last[key] = index;
            }
        }
        internal static void Stamp(NetworkSession server)
        {
            var manager = server.World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var time = manager.CreateEntityQuery(typeof(NetworkTime));
            uint rawTick = time.GetSingleton<NetworkTime>().ServerTick.SerializedData;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var state = manager.GetComponentData<CombatGhostState>(entity);
                state.SimulationTick++; state.SnapshotNetworkTick = rawTick;
                manager.SetComponentData(entity, state);
            }
        }
        internal static void Position(NetworkSession server, int id, float2 position)
        {
            var manager = server.World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var ghost = manager.GetComponentData<CombatGhostState>(entity);
                if (ghost.State.Id != id) continue;
                ghost.State.Position = ghost.State.PreviousPosition = position;
                ghost.State.Forward = new float2(1, 0); ghost.State.Action = StarEra.Simulation.ActionKind.Idle;
                manager.SetComponentData(entity, ghost);
            }
        }
        internal static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        internal static int Count(NetworkSession client)
        {
            using var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            return query.CalculateEntityCount();
        }
        internal static int Owner(NetworkSession client)
        {
            var manager = client.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == client.Status.NetworkId)
                    return manager.GetComponentData<CombatGhostState>(entity).State.Id;
            throw new InvalidOperationException("Owner ghost missing.");
        }
        internal static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }
    }
}
