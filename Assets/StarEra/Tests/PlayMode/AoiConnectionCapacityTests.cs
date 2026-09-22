using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class AoiConnectionCapacityTests
    {
        [Test]
        public void ADisconnectedCacheCannotBlockItsReplacementAtThirtyTwoObservers()
        {
            using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
            var manager = server.World.EntityManager;
            try
            {
                var first = Entity.Null;
                for (int index = 1; index <= 32; index++)
                {
                    var connection = AddParticipant(manager, server.Status.SessionId, index);
                    if (index == 1) first = connection;
                }
                Advance(server, 100);
                Assert.That(Status(manager).Observers, Is.EqualTo(32));
                manager.RemoveComponent<NetworkStreamInGame>(first);
                AddParticipant(manager, server.Status.SessionId, 33);
                Advance(server, 101);
                Assert.That(Status(manager).Observers, Is.EqualTo(32));
                using var relevance = manager.CreateEntityQuery(typeof(GhostRelevancy));
                Assert.That(relevance.GetSingleton<GhostRelevancy>().GhostRelevancySet.ContainsKey(
                    new RelevantGhostForConnection(1, 1)), Is.False, "Disconnected identities must not remain relevant.");
                Assert.That(relevance.GetSingleton<GhostRelevancy>().GhostRelevancySet.ContainsKey(
                    new RelevantGhostForConnection(33, 33)), Is.True, "The replacement must retain ownership.");
            }
            finally
            {
                // Synthetic AOI connections never acquired a transport driver; remove their marker before World disposal.
                using var synthetic = manager.CreateEntityQuery(typeof(NetworkStreamConnection));
                manager.RemoveComponent<NetworkStreamConnection>(synthetic);
            }
        }

        private static Entity AddParticipant(EntityManager manager, ulong sessionId, int id)
        {
            var ghost = manager.CreateEntity(typeof(CombatGhostState), typeof(GhostInstance), typeof(GhostOwner));
            manager.SetComponentData(ghost, new GhostInstance { ghostId = id });
            manager.SetComponentData(ghost, new GhostOwner { NetworkId = id });
            manager.SetComponentData(ghost, new CombatGhostState { SessionId = sessionId, OwnerEpoch = (ulong)id,
                State = new ActorState { Id = id, Generation = 1, Kind = ActorKind.Player, Position = new float2(64) } });
            var connection = manager.CreateEntity(typeof(CombatPlayerConnection), typeof(SessionConnection),
                typeof(NetworkId), typeof(NetworkStreamConnection), typeof(NetworkStreamInGame));
            manager.SetComponentData(connection, new NetworkId { Value = id });
            manager.SetComponentData(connection, new CombatPlayerConnection
                { ActorId = id, Generation = 1, Epoch = (ulong)id, NetworkId = id });
            manager.SetComponentData(connection, new SessionConnection { ConnectionEpoch = (ulong)id, NetworkId = id });
            return connection;
        }
        private static void Advance(NetworkSession server, uint tick)
        {
            using var time = server.World.EntityManager.CreateEntityQuery(typeof(NetworkTime));
            var value = time.GetSingleton<NetworkTime>();
            value.ServerTick = new NetworkTick(tick);
            value.SimulationStepBatchSize = 1;
            server.World.EntityManager.SetComponentData(time.GetSingletonEntity(), value);
            server.World.GetExistingSystemManaged<CombatAoiSystem>().Update();
        }
        private static CombatAoiStatus Status(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(typeof(CombatAoiStatus));
            return query.GetSingleton<CombatAoiStatus>();
        }
    }
}
