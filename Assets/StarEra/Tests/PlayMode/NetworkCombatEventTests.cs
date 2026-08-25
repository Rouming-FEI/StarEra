using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkCombatEventTests
    {
        private bool background;
        [SetUp] public void SetUp() { background = UnityEngine.Application.runInBackground; UnityEngine.Application.runInBackground = true; }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = background;

        [UnityTest]
        public IEnumerator BothUdpClientsReceiveOwnAndRemoteAttackExactlyOnce()
        {
            using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
            using var first = Client(server.BoundPort);
            using var second = Client(server.BoundPort);
            var one = new NetworkCombatClient(first);
            var two = new NetworkCombatClient(second);
            var actors = new List<NetworkActorSnapshot>();
            yield return Wait(() => one.Read(actors) && actors.Count == 11 && two.Read(actors) && actors.Count == 11);
            one.Read(actors);
            ActorState own = default;
            foreach (var actor in actors) if (actor.IsLocal) own = actor.State;
            Assert.That(one.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.True);
            var local = new List<CombatEventDelivery>();
            var remote = new List<CombatEventDelivery>();
            CombatEventDelivery sent = default;
            int localCount = 0, remoteCount = 0;
            ulong finishTick = 0;
            yield return Wait(() =>
            {
                one.DrainEvents(local);
                two.DrainEvents(remote);
                foreach (var value in local)
                    if (value.Event.Source == own.Id && value.Event.Kind == CombatEventKind.ActionStarted)
                    { localCount++; sent = value; }
                foreach (var value in remote)
                    if (value.Event.Source == own.Id && value.Event.Kind == CombatEventKind.ActionStarted) remoteCount++;
                if (localCount == 1 && remoteCount == 1) { finishTick = sent.Event.Tick; return true; }
                return false;
            });
            Assert.That(sent.Event.SourceGeneration, Is.EqualTo(own.Generation));
            Assert.That(sent.Event.TargetGeneration, Is.EqualTo(own.Generation));
            Assert.That(finishTick, Is.GreaterThan(0));
            Assert.That(one.DrainEvents(local), Is.True);
            foreach (var value in local) Assert.That(value.Sequence, Is.Not.EqualTo(sent.Sequence));
            // Re-send a valid, already accepted RPC over the real server connection.
            {
                var manager = server.World.EntityManager;
                using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame));
                using var connections = query.ToEntityArray(Allocator.Temp);
                foreach (var connection in connections)
                {
                    if (manager.GetComponentData<NetworkId>(connection).Value != first.Status.NetworkId) continue;
                    var message = manager.CreateEntity(typeof(CombatEventMessage), typeof(SendRpcCommandRequest));
                    manager.SetComponentData(message, new CombatEventMessage { SessionId = first.Status.SessionId,
                        Epoch = first.Status.ConnectionEpoch, Delivery = sent });
                    manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = connection });
                }
            }
            yield return Wait(() => EventStatus(first).Duplicates > 0);
            one.DrainEvents(local);
            foreach (var value in local) Assert.That(value.Sequence, Is.Not.EqualTo(sent.Sequence));
            yield return Wait(() => ServerStatus(server).AcknowledgedEvents >= 2 && ServerStatus(server).PendingEvents == 0);
        }

        [UnityTest]
        public IEnumerator ForgedAckDisconnectsOnlyItsSenderAndPreservesOtherBacklog()
        {
            using var server = Server();
            using var first = Client(server.BoundPort);
            using var second = Client(server.BoundPort);
            var one = new NetworkCombatClient(first);
            var actors = new List<NetworkActorSnapshot>();
            yield return Wait(() => one.Read(actors) && actors.Count == 11 && second.Status.ActiveConnections == 1);
            var receiver = second.World.GetExistingSystemManaged<CombatEventClientSystem>();
            receiver.Enabled = false;
            try
            {
                Assert.That(one.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.True);
                yield return Wait(() => ServerStatus(server).SentEvents >= 2 && ServerStatus(server).PendingEvents > 0);
                SendAck(first, second.Status.ConnectionEpoch, 1);
                yield return Wait(() => first.Status.ActiveConnections == 0 && server.Status.ActiveConnections == 1);
                Assert.That(second.Status.ActiveConnections, Is.EqualTo(1));
                Assert.That(ServerStatus(server).PendingEvents, Is.GreaterThan(0));
                Assert.That(ServerStatus(server).EventDisconnects, Is.EqualTo(1));
            }
            finally { receiver.Enabled = true; }
            yield return Wait(() => EventStatus(second).Received > 0 && ServerStatus(server).PendingEvents == 0);
        }

        [UnityTest]
        public IEnumerator OldConnectionEventIsRejectedAfterRejoin()
        {
            using var server = Server();
            using var old = Client(server.BoundPort);
            yield return Wait(() => old.Status.ActiveConnections == 1);
            ulong oldEpoch = old.Status.ConnectionEpoch;
            old.RequestDisconnect();
            yield return Wait(() => server.Status.ActiveConnections == 0);
            using var next = Client(server.BoundPort);
            yield return Wait(() => next.Status.ActiveConnections == 1);
            SendEvent(server, next.Status.NetworkId, new CombatEventMessage { SessionId = next.Status.SessionId,
                Epoch = oldEpoch, Delivery = TestDelivery() });
            yield return Wait(() => next.Status.ActiveConnections == 0);
            Assert.That(EventStatus(next).Received, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ClientCannotInjectServerEventMessages()
        {
            using var server = Server();
            using var client = Client(server.BoundPort);
            yield return Wait(() => client.Status.ActiveConnections == 1);
            SendEvent(client, client.Status.NetworkId, new CombatEventMessage { SessionId = client.Status.SessionId,
                Epoch = client.Status.ConnectionEpoch, Delivery = TestDelivery() });
            yield return Wait(() => server.Status.ActiveConnections == 0 && client.Status.ActiveConnections == 0);
            Assert.That(ServerStatus(server).EventDisconnects, Is.EqualTo(1));
        }

        private static CombatEventDelivery TestDelivery() => new CombatEventDelivery { Sequence = 1,
            Event = new CombatEvent { Tick = 1, Source = 10, Target = 10, SourceGeneration = 1,
                TargetGeneration = 1, Kind = CombatEventKind.ActionStarted } };
        private static NetworkSession Server() => NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
        private static CombatServerStatus ServerStatus(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatServerStatus));
            return query.GetSingleton<CombatServerStatus>();
        }
        private static void SendAck(NetworkSession client, ulong epoch, ulong sequence)
        {
            var manager = client.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame));
            var message = manager.CreateEntity(typeof(CombatEventAck), typeof(SendRpcCommandRequest));
            manager.SetComponentData(message, new CombatEventAck { SessionId = client.Status.SessionId, Epoch = epoch, Sequence = sequence });
            manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = query.GetSingletonEntity() });
        }
        private static void SendEvent(NetworkSession session, int networkId, CombatEventMessage value)
        {
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame));
            using var connections = query.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
            {
                if (manager.GetComponentData<NetworkId>(connection).Value != networkId) continue;
                var message = manager.CreateEntity(typeof(CombatEventMessage), typeof(SendRpcCommandRequest));
                manager.SetComponentData(message, value);
                manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = connection });
            }
        }

        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        private static CombatEventClientStatus EventStatus(NetworkSession client)
        {
            using var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatEventClientStatus));
            return query.IsEmptyIgnoreFilter ? default : query.GetSingleton<CombatEventClientStatus>();
        }
        private static IEnumerator Wait(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            bool reached = ready();
            while (!reached && clock.Elapsed.TotalSeconds < 12) { yield return null; reached = ready(); }
            Assert.That(reached, Is.True, "Reliable combat events did not reach the expected state over UDP.");
        }
    }
}
