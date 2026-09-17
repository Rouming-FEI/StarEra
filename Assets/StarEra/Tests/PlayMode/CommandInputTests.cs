using System;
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
    public class CommandInputTests
    {
        [UnityTest]
        public IEnumerator FacadeSendsCommandHistoryAndServerConsumesItAtNetworkTicks()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(
                    new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                yield return Wait(() => Owned(client, client.Status.NetworkId) != Entity.Null, "initial player");
                var facade = new NetworkCombatClient(client);
                Assert.That(facade.TrySend(new float2(1, 0), new float2(0, 1), CommandButtons.Attack), Is.True);
                yield return Wait(() =>
                {
                    var actor = Owned(server, client.Status.NetworkId);
                    return actor != Entity.Null && server.World.EntityManager.GetBuffer<CombatTickInput>(actor).Length > 0;
                }, "Command stream must populate the actual server ghost buffer");
                var local = Owned(client, client.Status.NetworkId);
                yield return Wait(() => client.World.EntityManager.GetComponentData<CombatGhostState>(local).LastInputSequence == 1,
                    "server consumption confirmation");
                var value = client.World.EntityManager.GetComponentData<CombatGhostState>(local);
                Assert.That(value.LastInputTick, Is.GreaterThan(0));
                Assert.That(value.LastInputTick, Is.LessThanOrEqualTo(value.SimulationTick));
                var network = new NetworkTick { SerializedData = value.SnapshotNetworkTick };
                Assert.That(network.IsValid, Is.True);
                Assert.That(value.State.ActionSequence, Is.EqualTo(1));
                ulong waitUntil = value.SimulationTick + 40;
                yield return Wait(() => client.World.EntityManager.GetComponentData<CombatGhostState>(local).SimulationTick >= waitUntil,
                    "repeat command slots");
                Assert.That(client.World.EntityManager.GetComponentData<CombatGhostState>(local).State.ActionSequence, Is.EqualTo(1));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
        [UnityTest]
        public IEnumerator CommandOwnershipRejectsRpcSwitchAndRejoinStartsWithAFreshInputSource()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(
                    new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                yield return Wait(() => Owned(client, client.Status.NetworkId) != Entity.Null, "initial ownership");
                var facade = new NetworkCombatClient(client);
                Assert.That(facade.TrySend(new float2(1, 0), new float2(0, 1), CommandButtons.None), Is.True);
                yield return Wait(() => State(client).LastInputSequence == 1, "Command ownership selection");
                var previous = State(client);
                var manager = client.World.EntityManager;
                using (var connections = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame)))
                {
                    var message = manager.CreateEntity(typeof(CombatInputRequest), typeof(SendRpcCommandRequest));
                    manager.SetComponentData(message, new CombatInputRequest { SessionId = previous.SessionId,
                        Epoch = previous.OwnerEpoch, ActorId = previous.State.Id, Generation = previous.State.Generation,
                        Sequence = 99, ObservedTick = previous.SimulationTick, Move = new float2(-1, 0) });
                    manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = connections.GetSingletonEntity() });
                }
                yield return Wait(() => ServerStatus(server).RejectedInputs > 0, "RPC must be rejected after Command source selection");
                Assert.That(State(client).LastInputSequence, Is.EqualTo(1));
                client.RequestDisconnect();
                yield return Wait(() => server.Status.ActiveConnections == 0, "disconnect source cleanup");
                using var rejoined = NetworkSession.Start(NetworkLaunchOptions.Parse(
                    new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                yield return Wait(() => Owned(rejoined, rejoined.Status.NetworkId) != Entity.Null, "new connection ownership");
                Assert.That(State(rejoined).State.Id, Is.EqualTo(previous.State.Id));
                Assert.That(State(rejoined).State.Generation, Is.GreaterThan(previous.State.Generation));
                Assert.That(State(rejoined).LastInputSequence, Is.Zero);
                Assert.That(new NetworkCombatClient(rejoined).TrySend(new float2(1, 0), new float2(0, 1), CommandButtons.None), Is.True);
                yield return Wait(() => State(rejoined).LastInputSequence == 1, "fresh source and sequence");
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        [UnityTest]
        public IEnumerator FullMailboxPreservesSequenceAndRespawnDropsOldLifeQueuedButtons()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(
                    new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                yield return Wait(() => Owned(client, client.Status.NetworkId) != Entity.Null, "initial player");
                var facade = new NetworkCombatClient(client);
                for (int index = 0; index < 8; index++)
                    Assert.That(facade.TrySend(float2.zero, new float2(0, 1), CommandButtons.None), Is.True);
                Assert.That(facade.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.False);
                Assert.That(client.InputSequence, Is.EqualTo(8), "Rejected mailbox entries must not consume a sequence.");
                yield return Wait(() => State(client).LastInputSequence == 8, "queued command consumption");
                var clock = Stopwatch.StartNew();
                while (State(client).State.Health > 0 && clock.Elapsed.TotalSeconds < 30) yield return null;
                Assert.That(State(client).State.Health, Is.Zero, "The authoritative encounter must kill the idle player.");
                uint generation = State(client).State.Generation;
                ulong death = State(client).State.DeathTick;
                yield return Wait(() => State(client).SimulationTick >= death + 180, "respawn cooldown");
                Assert.That(facade.TrySend(float2.zero, new float2(0, 1), CommandButtons.Respawn), Is.True);
                for (int index = 0; index < 7; index++)
                    Assert.That(facade.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.True);
                yield return Wait(() => State(client).State.Generation > generation, "Command respawn");
                Assert.That(State(client).LastInputSequence, Is.Zero);
                Assert.That(facade.TrySend(new float2(1, 0), new float2(0, 1), CommandButtons.None), Is.True);
                Assert.That(client.InputSequence, Is.EqualTo(17));
                yield return Wait(() => State(client).LastInputSequence == 17, "new life input consumption");
                var current = State(client);
                Assert.That(current.State.ActionSequence, Is.Zero, "Old life queued attacks cannot drive the new life.");
                var predicted = client.World.EntityManager.GetComponentData<CombatPredictedState>(Owned(client, client.Status.NetworkId));
                Assert.That(predicted.State.Generation, Is.EqualTo(current.State.Generation));
                Assert.That(predicted.Input.HighWater, Is.GreaterThanOrEqualTo(9));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        private static CombatGhostState State(NetworkSession session)
            => session.World.EntityManager.GetComponentData<CombatGhostState>(Owned(session, session.Status.NetworkId));
        private static CombatServerStatus ServerStatus(NetworkSession session)
        {
            using var query = session.World.EntityManager.CreateEntityQuery(typeof(CombatServerStatus));
            return query.GetSingleton<CombatServerStatus>();
        }
        private static Entity Owned(NetworkSession session, int networkId)
        {
            if (networkId <= 0) return Entity.Null;
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == networkId) return entity;
            return Entity.Null;
        }
        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }
    }
}
