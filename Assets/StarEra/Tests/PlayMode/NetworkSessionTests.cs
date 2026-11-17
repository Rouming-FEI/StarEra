using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkSessionTests
    {
        private bool originalRunInBackground;

        [SetUp]
        public void EnableBackgroundNetworking()
        {
            originalRunInBackground = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
        }

        [TearDown]
        public void RestoreBackgroundSetting()
            => UnityEngine.Application.runInBackground = originalRunInBackground;

        [UnityTest]
        public IEnumerator TwoUdpClientsJoinWithDistinctIdentitiesAndDisposeOnlyTheirOwnWorlds()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            Assert.That(server.BoundPort, Is.GreaterThan((ushort)0));
            using var first = StartClient(server.BoundPort);
            using var second = StartClient(server.BoundPort);
            var serverWorld = server.World;
            var firstWorld = first.World;
            var secondWorld = second.World;

            yield return WaitFor(() => ConnectedCount(serverWorld) == 2 &&
                ConnectedCount(firstWorld) == 1 && ConnectedCount(secondWorld) == 1,
                elapsed, 8, "Real UDP connections must complete the Netcode transport handshake first.");

            yield return WaitFor(() => server.Status.ActiveConnections == 2 &&
                HasJoined(first) && HasJoined(second) &&
                InGameCount(serverWorld) == 2 && InGameCount(firstWorld) == 1 &&
                InGameCount(secondWorld) == 1, elapsed, 10,
                "Both UDP clients must complete Join and enter the Netcode in-game state.");

            Assert.That(server.Status.JoinedTotal, Is.EqualTo(2));
            Assert.That(server.Status.LeftTotal, Is.Zero);
            Assert.That(server.Status.RejectedTotal, Is.Zero);
            Assert.That(server.Status.SessionId, Is.GreaterThan(0ul));
            Assert.That(first.Status.NetworkId, Is.Not.EqualTo(second.Status.NetworkId));
            Assert.That(first.Status.ConnectionEpoch, Is.GreaterThan(0ul));
            Assert.That(second.Status.ConnectionEpoch, Is.GreaterThan(0ul));
            Assert.That(first.Status.ConnectionEpoch, Is.Not.EqualTo(second.Status.ConnectionEpoch));
            Assert.That(first.Status.SessionId, Is.EqualTo(server.Status.SessionId));
            Assert.That(second.Status.SessionId, Is.EqualTo(server.Status.SessionId));
            Assert.That(serverWorld.Flags & WorldFlags.GameServer, Is.EqualTo(WorldFlags.GameServer));
            Assert.That(firstWorld.Flags & WorldFlags.GameClient, Is.EqualTo(WorldFlags.GameClient));
            Assert.That(secondWorld.Flags & WorldFlags.GameClient, Is.EqualTo(WorldFlags.GameClient));
            Assert.That(firstWorld, Is.Not.SameAs(secondWorld));
            Assert.That(serverWorld, Is.Not.SameAs(offlineWorld));
            Assert.That(firstWorld, Is.Not.SameAs(offlineWorld));
            Assert.That(secondWorld, Is.Not.SameAs(offlineWorld));

            first.Dispose();
            Assert.DoesNotThrow(first.Dispose);
            Assert.That(firstWorld.IsCreated, Is.False);
            Assert.That(serverWorld.IsCreated, Is.True);
            Assert.That(secondWorld.IsCreated, Is.True);
            AssertOfflineWorld(offlineWorld);
            yield return null;
            second.Dispose();
            server.Dispose();
            Assert.DoesNotThrow(second.Dispose);
            Assert.DoesNotThrow(server.Dispose);
            Assert.That(secondWorld.IsCreated, Is.False);
            Assert.That(serverWorld.IsCreated, Is.False);
            yield return null;
            AssertOfflineWorld(offlineWorld);
        }

        [UnityTest]
        public IEnumerator RepeatedDisconnectLeavesOnceAndReconnectReceivesANewerEpoch()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            Assert.That(server.BoundPort, Is.GreaterThan((ushort)0));
            using var first = StartClient(server.BoundPort);
            yield return WaitFor(() => HasJoined(first) && server.Status.ActiveConnections == 1,
                elapsed, 12, "The first UDP client must Join before requesting disconnect.");
            ulong firstEpoch = first.Status.ConnectionEpoch;
            ulong sessionId = server.Status.SessionId;
            Assert.That(firstEpoch, Is.GreaterThan(0ul));
            Assert.That(first.Status.SessionId, Is.EqualTo(sessionId));

            first.RequestDisconnect();
            first.RequestDisconnect();
            yield return WaitFor(() => server.Status.LeftTotal == 1 &&
                server.Status.ActiveConnections == 0 && first.Status.ActiveConnections == 0 &&
                InGameCount(server.World) == 0 && InGameCount(first.World) == 0,
                elapsed, 12, "Repeated disconnect requests must produce exactly one server Leave.");

            first.RequestDisconnect();
            double disconnectedAt = elapsed.Elapsed.TotalSeconds;
            do
            {
                Assert.That(server.Status.LeftTotal, Is.EqualTo(1));
                Assert.That(server.Status.JoinedTotal, Is.EqualTo(1));
                Assert.That(server.Status.ActiveConnections, Is.Zero);
                yield return null;
            } while (elapsed.Elapsed.TotalSeconds - disconnectedAt < 0.25 &&
                elapsed.Elapsed.TotalSeconds < 12);

            var firstWorld = first.World;
            first.Dispose();
            Assert.That(firstWorld.IsCreated, Is.False);
            Assert.That(server.World.IsCreated, Is.True);
            AssertOfflineWorld(offlineWorld);

            using var reconnected = StartClient(server.BoundPort);
            yield return WaitFor(() => HasJoined(reconnected) && server.Status.JoinedTotal == 2 &&
                server.Status.ActiveConnections == 1 && InGameCount(server.World) == 1 &&
                InGameCount(reconnected.World) == 1, elapsed, 12,
                "A new UDP client session must Join the existing server after disconnect.");
            Assert.That(reconnected.Status.ConnectionEpoch, Is.GreaterThan(firstEpoch));
            Assert.That(reconnected.Status.SessionId, Is.EqualTo(sessionId));
            Assert.That(server.Status.SessionId, Is.EqualTo(sessionId));
            Assert.That(server.Status.LeftTotal, Is.EqualTo(1));
            Assert.That(server.Status.RejectedTotal, Is.Zero);
            AssertOfflineWorld(offlineWorld);

            reconnected.Dispose();
            server.Dispose();
            yield return null;
            AssertOfflineWorld(offlineWorld);
        }

        [UnityTest]
        public IEnumerator ClientSendingJoinAcceptedToServerIsRejectedAndItsRpcIsDestroyed()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            using var client = StartClient(server.BoundPort);
            yield return WaitFor(() => HasJoined(client) && server.Status.ActiveConnections == 1,
                elapsed, 8, "The genuine UDP session must Join before testing an RPC sent in the wrong direction.");
            var joined = client.Status;
            SendRpc(client.World, new SessionJoinAccepted
            {
                Nonce = Configuration(client.World).Nonce, NetworkId = joined.NetworkId,
                SessionId = joined.SessionId, ConnectionEpoch = joined.ConnectionEpoch
            });

            yield return WaitFor(() => server.Status.RejectedTotal == 1 &&
                server.Status.ActiveConnections == 0 && server.Status.LeftTotal == 1 &&
                client.Status.ActiveConnections == 0, elapsed, 10,
                "The server must receive the wrong-direction acknowledgement, reject it, and record one Leave.");
            Assert.That(server.Status.JoinedTotal, Is.EqualTo(1));
            AssertNoReceivedRpc<SessionJoinAccepted>(server.World);
            yield return WaitFor(() => ConnectedCount(server.World) == 0 && ConnectedCount(client.World) == 0,
                elapsed, 10, "Both real UDP connections must finish transport cleanup after rejection.");
            yield return null;
            AssertNoReceivedRpc<SessionJoinAccepted>(server.World);
            Assert.That(server.Status.RejectedTotal, Is.EqualTo(1));
            Assert.That(server.Status.LeftTotal, Is.EqualTo(1));
            AssertOfflineWorld(offlineWorld);
        }

        [UnityTest]
        public IEnumerator ServerSendingJoinRequestToClientIsRejectedAndItsRpcIsDestroyed()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            using var client = StartClient(server.BoundPort);
            yield return WaitFor(() => HasJoined(client) && server.Status.ActiveConnections == 1,
                elapsed, 8, "The genuine UDP session must Join before testing an RPC sent in the wrong direction.");
            var configuration = Configuration(client.World);
            SendRpc(server.World, new SessionJoinRequest
            {
                Nonce = configuration.Nonce, ProtocolVersion = configuration.ProtocolVersion,
                Presentation = configuration.Presentation, Script = configuration.Script, Resources = configuration.Resources
            });

            yield return WaitFor(() => client.Status.RejectedTotal == 1 &&
                client.Status.ActiveConnections == 0 && server.Status.ActiveConnections == 0,
                elapsed, 10, "The client must receive and reject a server-originated Join request, closing both ends.");
            Assert.That(client.Status.JoinedTotal, Is.EqualTo(1));
            Assert.That(client.Status.LeftTotal, Is.EqualTo(1));
            AssertNoReceivedRpc<SessionJoinRequest>(client.World);
            yield return WaitFor(() => ConnectedCount(server.World) == 0 && ConnectedCount(client.World) == 0,
                elapsed, 10, "Both real UDP connections must finish transport cleanup after rejection.");
            yield return null;
            AssertNoReceivedRpc<SessionJoinRequest>(client.World);
            Assert.That(client.Status.RejectedTotal, Is.EqualTo(1));
            Assert.That(client.Status.LeftTotal, Is.EqualTo(1));
            AssertOfflineWorld(offlineWorld);
        }

        [UnityTest]
        public IEnumerator SixtyFiveIdenticalJoinedRequestsAreIdempotentWithinOneConsumerTick()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            using var client = StartClient(server.BoundPort);
            yield return WaitFor(() => HasJoined(client) && server.Status.ActiveConnections == 1,
                elapsed, 8, "The UDP session must Join before replaying the original Join request.");
            var serverBefore = server.Status;
            var clientBefore = client.Status;
            var configuration = Configuration(client.World);
            var consumer = server.World.GetExistingSystemManaged<SessionServerHandshakeSystem>();
            Assert.That(consumer, Is.Not.Null);
            bool wasEnabled = consumer.Enabled;
            Assert.That(wasEnabled, Is.True);
            try
            {
                consumer.Enabled = false;
                SendRpc(client.World, new SessionJoinRequest
                {
                    Nonce = configuration.Nonce, ProtocolVersion = configuration.ProtocolVersion,
                    Presentation = configuration.Presentation, Script = configuration.Script, Resources = configuration.Resources
                }, 65);
                var batchElapsed = Stopwatch.StartNew();
                // Only the app consumer is paused; UDP reception and stale-RPC diagnostics keep running.
                yield return WaitFor(() => ReceivedRpcCount<SessionJoinRequest>(server.World) >= 65,
                    batchElapsed, 1, "All 65 genuine UDP RPCs must arrive before the consumer resumes.");
            }
            finally { consumer.Enabled = wasEnabled; }

            yield return WaitFor(() => ReceivedRpcCount<SessionJoinRequest>(server.World) == 0,
                elapsed, 12, "The resumed server consumer must destroy every replayed Join RPC.");
            double processedAt = elapsed.Elapsed.TotalSeconds;
            do
            {
                AssertStatusUnchanged(server, serverBefore);
                AssertStatusUnchanged(client, clientBefore);
                Assert.That(HasJoined(client), Is.True);
                Assert.That(ConnectedCount(server.World), Is.EqualTo(1));
                Assert.That(ConnectedCount(client.World), Is.EqualTo(1));
                AssertNoReceivedRpc<SessionJoinRequest>(server.World);
                yield return null;
            } while (elapsed.Elapsed.TotalSeconds - processedAt < 0.25 &&
                elapsed.Elapsed.TotalSeconds < 12);
            AssertOfflineWorld(offlineWorld);
        }

        private static SessionConfiguration Configuration(World world)
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(SessionConfiguration));
            return query.GetSingleton<SessionConfiguration>();
        }

        private static void SendRpc<T>(World sender, T payload, int count = 1) where T : unmanaged, IRpcCommand
        {
            var manager = sender.EntityManager;
            using var connections = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamConnection));
            var target = connections.GetSingletonEntity();
            for (int index = 0; index < count; index++)
            {
                var message = manager.CreateEntity(typeof(T), typeof(SendRpcCommandRequest));
                manager.SetComponentData(message, payload);
                manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = target });
            }
        }

        private static int ReceivedRpcCount<T>(World world) where T : unmanaged, IRpcCommand
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T), typeof(ReceiveRpcCommandRequest));
            return query.CalculateEntityCount();
        }

        private static void AssertNoReceivedRpc<T>(World world) where T : unmanaged, IRpcCommand
        {
            Assert.That(ReceivedRpcCount<T>(world), Is.Zero, "The consumed RPC entity must be destroyed.");
            using var received = world.EntityManager.CreateEntityQuery(typeof(ReceiveRpcCommandRequest));
            Assert.That(received.CalculateEntityCount(), Is.Zero, "No received RPC entities may remain after cleanup.");
        }

        private static void AssertStatusUnchanged(NetworkSession session, SessionStatus expected)
        {
            var actual = session.Status;
            Assert.That(actual.JoinedTotal, Is.EqualTo(expected.JoinedTotal));
            Assert.That(actual.LeftTotal, Is.EqualTo(expected.LeftTotal));
            Assert.That(actual.ActiveConnections, Is.EqualTo(expected.ActiveConnections));
            Assert.That(actual.RejectedTotal, Is.EqualTo(expected.RejectedTotal));
            Assert.That(actual.ConnectionEpoch, Is.EqualTo(expected.ConnectionEpoch));
            Assert.That(actual.SessionId, Is.EqualTo(expected.SessionId));
            Assert.That(actual.NetworkId, Is.EqualTo(expected.NetworkId));
        }

        private static NetworkSession StartServer()
            => NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));

        private static NetworkSession StartClient(ushort port, string protocolVersion = null)
        {
            string portText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var arguments = protocolVersion == null
                ? new[] { "--connect", "127.0.0.1", "--port", portText }
                : new[] { "--connect", "127.0.0.1", "--port", portText, "--protocol-version", protocolVersion };
            return NetworkSession.Start(NetworkLaunchOptions.Parse(arguments));
        }

        private static bool HasJoined(NetworkSession session)
            => session.Status.JoinedTotal == 1 && session.Status.ActiveConnections == 1 &&
                session.Status.NetworkId > 0;

        private static int InGameCount(World world)
        {
            using var query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<NetworkStreamInGame>());
            return query.CalculateEntityCount();
        }

        private static int ConnectedCount(World world)
        {
            using var query = world.EntityManager.CreateEntityQuery(
                ComponentType.ReadOnly<NetworkId>(), ComponentType.ReadOnly<NetworkStreamConnection>());
            return query.CalculateEntityCount();
        }

        private static IEnumerator WaitFor(Func<bool> condition, Stopwatch elapsed, double deadline, string message)
        {
            while (!condition() && elapsed.Elapsed.TotalSeconds < deadline) yield return null;
            Assert.That(condition(), Is.True, message + " Deadline: " + deadline + " real seconds.");
        }

        private static World RequireOfflineWorld()
        {
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null, "The existing offline default World is required for isolation checks.");
            Assert.That(world.IsCreated, Is.True);
            return world;
        }

        private static void AssertOfflineWorld(World expected)
        {
            Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(expected));
            Assert.That(expected.IsCreated, Is.True, "Network session cleanup must preserve the offline World.");
        }

        [UnityTest]
        public IEnumerator IncompatibleProtocolIsRejectedWithoutJoining()
        {
            var offlineWorld = RequireOfflineWorld();
            var elapsed = Stopwatch.StartNew();
            using var server = StartServer();
            Assert.That(server.BoundPort, Is.GreaterThan((ushort)0));
            using var client = StartClient(server.BoundPort, "1");

            yield return WaitFor(() => server.Status.RejectedTotal == 1 &&
                server.Status.ActiveConnections == 0 && client.Status.ActiveConnections == 0,
                elapsed, 8, "The server must explicitly reject the incompatible UDP Join.");

            double rejectedAt = elapsed.Elapsed.TotalSeconds;
            do
            {
                Assert.That(server.Status.RejectedTotal, Is.EqualTo(1));
                Assert.That(server.Status.JoinedTotal, Is.Zero);
                Assert.That(server.Status.LeftTotal, Is.Zero);
                Assert.That(server.Status.ActiveConnections, Is.Zero);
                Assert.That(client.Status.JoinedTotal, Is.Zero);
                Assert.That(client.Status.ActiveConnections, Is.Zero);
                Assert.That(InGameCount(server.World), Is.Zero);
                Assert.That(InGameCount(client.World), Is.Zero);
                yield return null;
            } while (elapsed.Elapsed.TotalSeconds - rejectedAt < 0.5);

            client.Dispose();
            server.Dispose();
            yield return null;
            AssertOfflineWorld(offlineWorld);
        }
    }
}
