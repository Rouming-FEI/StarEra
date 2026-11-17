using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkCombatStateTests
    {
        private bool background;
        [SetUp] public void SetUp()
        {
            background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
        }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = background;

        [UnityTest]
        public IEnumerator TwoClientsReceiveAuthoritativeActorsAndTheirOwnPlayer()
        {
            using var server = Server();
            using var first = Client(server.BoundPort);
            using var second = Client(server.BoundPort);
            yield return Wait(() => first.Status.ActiveConnections == 1 && second.Status.ActiveConnections == 1
                && States(first).Count == 11 && States(second).Count == 11,
                "Both real UDP clients must receive nine enemies and two owned players.");
            var one = Owned(first);
            var two = Owned(second);
            Assert.That(one.State.Id, Is.Not.EqualTo(two.State.Id));
            Assert.That(one.OwnerEpoch, Is.EqualTo(first.Status.ConnectionEpoch));
            Assert.That(two.OwnerEpoch, Is.EqualTo(second.Status.ConnectionEpoch));
            Assert.That(one.SessionId, Is.EqualTo(server.Status.SessionId));
            Assert.That(new NetworkTick { SerializedData = one.SnapshotNetworkTick }.IsValid, Is.True);
            foreach (var actor in States(first))
            {
                Assert.That(actor.State.Retired, Is.False);
                Assert.That(actor.State.Generation, Is.GreaterThan(0));
                Assert.That(actor.State.MaxHealth, Is.GreaterThan(0));
                Assert.That(actor.SimulationTick, Is.GreaterThan(0));
                Assert.That(actor.SessionId, Is.EqualTo(server.Status.SessionId));
                Assert.That(math.all(math.isfinite(actor.State.Position)), Is.True);
            }
            ulong tick = one.SimulationTick;
            yield return Wait(() => Owned(first).SimulationTick > tick + 10,
                "The server combat clock must continue advancing under the normal PlayerLoop.");
            var later = Owned(first);
            var oldNetwork = new NetworkTick { SerializedData = one.SnapshotNetworkTick };
            var newNetwork = new NetworkTick { SerializedData = later.SnapshotNetworkTick };
            Assert.That(newNetwork.TicksSince(oldNetwork), Is.EqualTo((long)(later.SimulationTick - one.SimulationTick)));
            Assert.That(CombatTickMapping.TryMap(one.SimulationTick, oldNetwork, newNetwork, out var mapped), Is.True);
            Assert.That(mapped, Is.EqualTo(later.SimulationTick));
            bool moved = false;
            foreach (var actor in States(first))
                if (actor.State.Kind != ActorKind.Player && math.distance(actor.State.Position, actor.State.SpawnPosition) > 0.01f)
                    moved = true;
            Assert.That(moved, Is.True, "Enemy AI must run on the server and replicate movement.");
            Assert.That(ServerStatus(server).ActivePlayers, Is.EqualTo(2));
            Assert.That(ServerStatus(server).AllocatedSlots, Is.EqualTo(11));
        }

        [UnityTest]
        public IEnumerator ServerDisposeReleasesOnlyItsOwnCombatWorld()
        {
            int before = CombatWorldCount();
            using var server = Server();
            using var client = Client(server.BoundPort);
            yield return Wait(() => ServerStatus(server).Tick > 0 && client.Status.ActiveConnections == 1,
                "The server must create and advance its own combat world.");
            Assert.That(CombatWorldCount(), Is.EqualTo(before + 1));
            using (var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatServerStatus)))
                Assert.That(query.IsEmptyIgnoreFilter, Is.True, "Clients must not run the authoritative bridge.");
            server.Dispose();
            Assert.That(CombatWorldCount(), Is.EqualTo(before));
            Assert.That(client.World.IsCreated, Is.True);
        }

        [UnityTest]
        public IEnumerator DisconnectRemovesPlayerAndRejoinReusesSlotWithNewLife()
        {
            using var server = Server();
            using var observer = Client(server.BoundPort);
            using var first = Client(server.BoundPort);
            yield return Wait(() => States(first).Count == 11 && States(observer).Count == 11,
                "Initial clients must receive the complete baseline.");
            var old = Owned(first);
            first.RequestDisconnect();
            yield return Wait(() => server.Status.ActiveConnections == 1
                && ServerStatus(server).ActivePlayers == 1 && States(observer).Count == 10,
                "Disconnect must retire the authoritative actor and despawn its ghost.");
            using var rejoined = Client(server.BoundPort);
            yield return Wait(() => States(rejoined).Count == 11 && States(observer).Count == 11,
                "A late joining client must receive the current complete baseline.");
            var next = Owned(rejoined);
            Assert.That(next.State.Id, Is.EqualTo(old.State.Id));
            Assert.That(next.State.Generation, Is.GreaterThan(old.State.Generation));
            Assert.That(next.OwnerEpoch, Is.GreaterThan(old.OwnerEpoch));
            Assert.That(ServerStatus(server).AllocatedSlots, Is.EqualTo(11));
            Assert.That(ServerStatus(server).ActivePlayers, Is.EqualTo(2));
        }

        private static NetworkSession Server() => NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
        private static int CombatWorldCount()
        {
            int count = 0;
            foreach (var world in World.All)
                if (world.IsCreated && world.Name == "StarEra Combat") count++;
            return count;
        }
        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        private static List<CombatGhostState> States(NetworkSession session)
        {
            using var query = session.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            using var values = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
            return new List<CombatGhostState>(values.ToArray());
        }
        private static CombatGhostState Owned(NetworkSession session)
        {
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == session.Status.NetworkId)
                    return manager.GetComponentData<CombatGhostState>(entity);
            Assert.Fail("The joined client must have an owned authoritative player ghost.");
            return default;
        }
        private static CombatServerStatus ServerStatus(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatServerStatus));
            return query.IsEmptyIgnoreFilter ? default : query.GetSingleton<CombatServerStatus>();
        }
        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }
    }
}
