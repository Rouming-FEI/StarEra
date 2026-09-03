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
    public class NetworkInputAcknowledgementTests
    {
        private bool background;
        [SetUp] public void SetUp() { background = UnityEngine.Application.runInBackground; UnityEngine.Application.runInBackground = true; }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = background;

        [UnityTest]
        public IEnumerator SnapshotConfirmsConsumedInputAndPreservesItsTickWhileMovementIsHeld()
        {
            using var server = Server();
            using var client = Client(server.BoundPort);
            yield return Wait(() => Owned(client).State.Id > 0, "Initial authoritative player");
            var before = Owned(client);
            Assert.That(before.LastInputSequence, Is.Zero);
            Assert.That(before.LastInputTick, Is.Zero);
            Send(client, 1, new float2(1, 0));
            yield return Wait(() => Owned(client).LastInputSequence == 1, "Consumed movement acknowledgement");
            var acknowledged = Owned(client);
            Assert.That(acknowledged.LastInputTick, Is.GreaterThan(before.SimulationTick));
            Assert.That(acknowledged.LastInputTick, Is.LessThanOrEqualTo(acknowledged.SimulationTick));
            Assert.That(acknowledged.State.Position.x, Is.GreaterThan(before.State.Position.x));
            Send(client, 2, new float2(1, 0), staleLife: before.State.Generation + 1);
            yield return Wait(() => Owned(client).SimulationTick > acknowledged.SimulationTick + 12, "Rejected input and held movement");
            Assert.That(Owned(client).LastInputSequence, Is.EqualTo(1));
            Assert.That(Owned(client).LastInputTick, Is.EqualTo(acknowledged.LastInputTick));
            Send(client, 2, float2.zero, CommandButtons.Attack);
            yield return Wait(() => Owned(client).LastInputSequence == 2, "Second consumed input");
            Assert.That(Owned(client).LastInputTick, Is.GreaterThan(acknowledged.LastInputTick));
            Assert.That(Owned(client).LastInputTick, Is.LessThanOrEqualTo(Owned(client).SimulationTick));
        }

        [UnityTest]
        public IEnumerator RejoinedSlotStartsWithoutAcknowledgementFromThePreviousConnection()
        {
            using var server = Server();
            using var first = Client(server.BoundPort);
            yield return Wait(() => Owned(first).State.Id > 0, "Initial player");
            Send(first, 1, new float2(1, 0));
            yield return Wait(() => Owned(first).LastInputSequence == 1, "Old connection consumption");
            var old = Owned(first);
            first.RequestDisconnect();
            yield return Wait(() => server.Status.ActiveConnections == 0, "Server disconnect cleanup");
            using var rejoined = Client(server.BoundPort);
            yield return Wait(() => Owned(rejoined).State.Id > 0, "Rejoined player");
            var next = Owned(rejoined);
            Assert.That(next.State.Id, Is.EqualTo(old.State.Id));
            Assert.That(next.State.Generation, Is.GreaterThan(old.State.Generation));
            Assert.That(next.OwnerEpoch, Is.GreaterThan(old.OwnerEpoch));
            Assert.That(next.LastInputSequence, Is.Zero);
            Assert.That(next.LastInputTick, Is.Zero);
            Send(rejoined, 1, new float2(1, 0));
            yield return Wait(() => Owned(rejoined).LastInputSequence == 1, "New connection sequence may restart");
            Assert.That(Owned(rejoined).LastInputTick, Is.GreaterThan(old.LastInputTick));
        }

        [UnityTest]
        public IEnumerator FacadeExposesConfirmationOnlyForItsCurrentLocalPlayer()
        {
            using var server = Server();
            using var first = Client(server.BoundPort);
            using var second = Client(server.BoundPort);
            yield return Wait(() => Owned(first).State.Id > 0 && Owned(second).State.Id > 0, "Both players");
            var one = new NetworkCombatClient(first);
            var two = new NetworkCombatClient(second);
            Assert.That(one.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.True);
            Assert.That(two.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack), Is.True);
            yield return Wait(() => Owned(first).LastInputSequence == 1 && Owned(second).LastInputSequence == 1, "Both input consumptions");
            var actors = new List<NetworkActorSnapshot>();
            Assert.That(one.Read(actors), Is.True);
            bool local = false, remote = false;
            foreach (var actor in actors)
            {
                if (actor.IsLocal)
                {
                    local = true;
                    Assert.That(actor.LastInputSequence, Is.EqualTo(1));
                    Assert.That(actor.LastInputTick, Is.EqualTo(Owned(first).LastInputTick));
                    Assert.That(actor.LastInputTick, Is.LessThanOrEqualTo(actor.Tick));
                }
                else
                {
                    if (actor.State.Kind == ActorKind.Player) remote = true;
                    Assert.That(actor.LastInputSequence, Is.Zero);
                    Assert.That(actor.LastInputTick, Is.Zero);
                }
            }
            Assert.That(local && remote, Is.True, "Both player roles must be covered.");
        }

        [UnityTest]
        public IEnumerator RespawnDoesNotAttachThePreviousLifeConsumptionToTheNewState()
        {
            using var server = Server();
            using var client = Client(server.BoundPort);
            yield return Wait(() => Owned(client).State.Id > 0, "Initial player");
            Send(client, 1, float2.zero, CommandButtons.Attack);
            yield return Wait(() => Owned(client).LastInputSequence == 1, "Old life consumption");
            uint generation = Owned(client).State.Generation;
            yield return Wait(() => Owned(client).State.Health <= 0, "Authoritative death", 30);
            ulong deathTick = Owned(client).State.DeathTick;
            Send(client, 2, float2.zero, CommandButtons.Respawn);
            yield return Wait(() => Owned(client).LastInputSequence == 2, "Early respawn input is consumed");
            Assert.That(Owned(client).State.Generation, Is.EqualTo(generation), "Consumption does not bypass the 180 tick respawn delay.");
            yield return Wait(() => Owned(client).SimulationTick >= deathTick + 180, "Respawn cooldown");
            Send(client, 3, float2.zero, CommandButtons.Respawn);
            yield return Wait(() => Owned(client).State.Generation > generation, "Authoritative respawn");
            Assert.That(Owned(client).LastInputSequence, Is.Zero);
            Assert.That(Owned(client).LastInputTick, Is.Zero);
            Send(client, 4, new float2(1, 0));
            yield return Wait(() => Owned(client).LastInputSequence == 4, "New life consumption without sequence rewind");
            Assert.That(Owned(client).LastInputTick, Is.GreaterThan(0));
        }

        private static NetworkSession Server() => NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        private static CombatGhostState Owned(NetworkSession session)
        {
            if (session.Status.NetworkId == 0) return default;
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == session.Status.NetworkId)
                    return manager.GetComponentData<CombatGhostState>(entity);
            return default;
        }
        private static void Send(NetworkSession client, ulong sequence, float2 move,
            CommandButtons buttons = CommandButtons.None, uint staleLife = 0)
        {
            var actor = Owned(client);
            var manager = client.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame));
            var entity = manager.CreateEntity(typeof(CombatInputRequest), typeof(SendRpcCommandRequest));
            manager.SetComponentData(entity, new CombatInputRequest
            {
                SessionId = actor.SessionId, Epoch = actor.OwnerEpoch, ActorId = actor.State.Id,
                Generation = staleLife == 0 ? actor.State.Generation : staleLife,
                Sequence = sequence, ObservedTick = actor.SimulationTick, Move = move,
                Aim = new float2(0, 1), Buttons = buttons
            });
            manager.SetComponentData(entity, new SendRpcCommandRequest { TargetConnection = query.GetSingletonEntity() });
        }
        private static IEnumerator Wait(Func<bool> ready, string stage, int seconds = 15)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < seconds) yield return null;
            Assert.That(ready(), Is.True, "UDP input confirmation timeout: " + stage);
        }
    }
}
