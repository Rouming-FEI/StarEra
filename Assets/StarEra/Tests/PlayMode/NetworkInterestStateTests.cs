using System.Collections;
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
    public class NetworkInterestStateTests
    {
        private bool originalBackground;
        [SetUp] public void SetUp()
        { originalBackground = UnityEngine.Application.runInBackground; UnityEngine.Application.runInBackground = true; }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = originalBackground;
        [UnityTest]
        public IEnumerator BufferedIntermediatePositionsAreReplacedAndSettingsCanDisableThrottling()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkInterestTests.Client(server.BoundPort);
                yield return InitialBaseline(server, client);
                server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
                NetworkInterestTests.Position(server, NetworkInterestTests.Owner(client), new float2(32, 64));
                NetworkInterestTests.Position(server, 1, new float2(84, 64));
                yield return AdvanceTicks(server, 60);
                yield return NetworkInterestTests.Wait(() => math.distance(State(client, 1).State.Position,
                    new float2(84, 64)) < 0.01f, "Current remote baseline.");
                server.World.Unmanaged.GetExistingSystemState<GhostSendSystem>().Enabled = false;
                try
                {
                    foreach (float x in new[] { 84.1f, 84.2f, 84.5f })
                    {
                        NetworkInterestTests.Position(server, 1, new float2(x, 64));
                        for (int frame = 0; frame < 8; frame++) { NetworkInterestTests.Stamp(server); yield return null; }
                    }
                    Assert.That(math.distance(State(client, 1).State.Position, new float2(84, 64)), Is.LessThan(0.01f));
                }
                finally { server.World.Unmanaged.GetExistingSystemState<GhostSendSystem>().Enabled = true; }
                yield return NetworkInterestTests.Wait(() => math.distance(State(client, 1).State.Position,
                    new float2(84.5f, 64)) < 0.01f, "The resumed snapshot must contain the latest position.");
                Assert.That(NetworkInterestTests.Count(client), Is.EqualTo(10));
                var manager = server.World.EntityManager;
                using (var config = manager.CreateEntityQuery(typeof(CombatInterestSettings)))
                {
                    var settings = config.GetSingleton<CombatInterestSettings>();
                    settings.Enabled = false; settings.SnapshotTargetBytes = 900;
                    manager.SetComponentData(config.GetSingletonEntity(), settings);
                }
                ulong tick = Status(server).Tick;
                yield return NetworkInterestTests.Wait(() => Status(server).Tick > tick + 2, "Disabled configuration.");
                using (var query = manager.CreateEntityQuery(typeof(GhostSendSystemData)))
                    Assert.That(query.GetSingleton<GhostSendSystemData>().MinDistanceScaledSendImportance, Is.Zero);
                using (var query = manager.CreateEntityQuery(typeof(NetworkStreamSnapshotTargetSize), typeof(NetworkStreamInGame)))
                    Assert.That(query.GetSingleton<NetworkStreamSnapshotTargetSize>().Value, Is.EqualTo(900));
                var previous = State(client, 1).SimulationTick;
                for (int frame = 0; frame < 10; frame++) { NetworkInterestTests.Stamp(server); yield return null; }
                yield return NetworkInterestTests.Wait(() => State(client, 1).SimulationTick > previous, "Disabled mode still replicates.");
                client.RequestDisconnect();
                yield return NetworkInterestTests.Wait(() => Status(server).Connections == 0
                    && server.Status.ActiveConnections == 0, "Disconnect releases the observed connection.");
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        [UnityTest]
        public IEnumerator PublishedMovementAndHealthChangesRegroupOnlyWhenActivityChanges()
        {
            using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
            using var client = NetworkInterestTests.Client(server.BoundPort);
            yield return InitialBaseline(server, client);
            server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
            NetworkInterestTests.Position(server, 1, new float2(84, 64));
            yield return AdvanceTicks(server, 60);
            var manager = server.World.EntityManager;
            Entity target = Find(server, 1);
            Assert.That(manager.GetSharedComponent<CombatInterestGroup>(target).Activity, Is.EqualTo(InterestActivity.Stationary));
            int previousChanges = Status(server).RegroupedTotal;
            var state = manager.GetComponentData<CombatGhostState>(target);
            state.State.PreviousPosition = state.State.Position - new float2(0.05f, 0);
            manager.SetComponentData(target, state);
            yield return NetworkInterestTests.Wait(() => manager.GetSharedComponent<CombatInterestGroup>(target).Activity == InterestActivity.Moving,
                "Published movement must select the moving group.");
            Assert.That(Status(server).RegroupedTotal, Is.GreaterThan(previousChanges));
            state = manager.GetComponentData<CombatGhostState>(target); state.State.Health--;
            manager.SetComponentData(target, state);
            yield return NetworkInterestTests.Wait(() => manager.GetSharedComponent<CombatInterestGroup>(target).Activity == InterestActivity.Combat,
                "Health changes must boost the group even outside the facing cone.");
        }
        private static IEnumerator InitialBaseline(NetworkSession server, NetworkSession client)
        {
            var watch = Stopwatch.StartNew();
            while (NetworkInterestTests.Count(client) != 10 && watch.Elapsed.TotalSeconds < 45) yield return null;
            UnityEngine.Debug.Log($"[StarEra.InterestTest] initial seconds={watch.Elapsed.TotalSeconds:F3} tick={Status(server).Tick} server={server.Status.ActiveConnections} client={client.Status.ActiveConnections}");
            Assert.That(NetworkInterestTests.Count(client), Is.EqualTo(10),
                $"Baseline: server={server.Status.ActiveConnections} client={client.Status.ActiveConnections} tick={Status(server).Tick} actors={Status(server).Actors}");
        }
        private static IEnumerator AdvanceTicks(NetworkSession server, ulong ticks)
        {
            ulong end = Status(server).Tick + ticks;
            var watch = Stopwatch.StartNew();
            while (Status(server).Tick < end && watch.Elapsed.TotalSeconds < 15)
            { NetworkInterestTests.Stamp(server); yield return null; }
            Assert.That(Status(server).Tick, Is.GreaterThanOrEqualTo(end));
        }
        private static CombatInterestStatus Status(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatInterestStatus));
            return query.GetSingleton<CombatInterestStatus>();
        }
        private static CombatGhostState State(NetworkSession session, int id)
            => session.World.EntityManager.GetComponentData<CombatGhostState>(Find(session, id));
        private static Entity Find(NetworkSession session, int id)
        {
            using var query = session.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            using var actors = query.ToEntityArray(Allocator.Temp);
            foreach (var actor in actors)
                if (session.World.EntityManager.GetComponentData<CombatGhostState>(actor).State.Id == id) return actor;
            Assert.Fail("Actor missing: " + id); return Entity.Null;
        }
    }
}
