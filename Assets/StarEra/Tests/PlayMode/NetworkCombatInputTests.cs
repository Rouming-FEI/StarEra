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
    public class NetworkCombatInputTests
    {
        private bool background;
        [SetUp] public void SetUp() { background = UnityEngine.Application.runInBackground; UnityEngine.Application.runInBackground = true; }
        [TearDown] public void TearDown() => UnityEngine.Application.runInBackground = background;

        [UnityTest]
        public IEnumerator OwnInputMovesAndDuplicateAttackIsConsumedOnce()
        {
            using var server = Start(true, 0);
            using var client = Start(false, server.BoundPort);
            yield return Wait(() => Owned(client).State.Id > 0);
            var before = Owned(client);
            var request = Input(client, 1);
            request.Move = new float2(1, 0);
            Send(client, request);
            yield return Wait(() => Owned(client).State.Position.x > before.State.Position.x + 0.05f);
            request = Input(client, 2);
            request.Buttons = CommandButtons.Attack;
            Send(client, request);
            Send(client, request);
            yield return Wait(() => Owned(client).State.ActionSequence > 0);
            ulong until = Owned(client).SimulationTick + 35;
            yield return Wait(() => Owned(client).SimulationTick >= until);
            Assert.That(Owned(client).State.ActionSequence, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ForgedOtherActorAndInvalidNumbersCannotMoveEitherPlayer()
        {
            using var server = Start(true, 0);
            using var first = Start(false, server.BoundPort);
            using var second = Start(false, server.BoundPort);
            yield return Wait(() => Owned(first).State.Id > 0 && Owned(second).State.Id > 0);
            var one = Owned(first);
            var two = Owned(second);
            var forged = Input(first, 1);
            forged.ActorId = two.State.Id;
            forged.Move = new float2(1, 0);
            Send(first, forged);
            var invalid = Input(first, 1);
            invalid.Move = new float2(float.NaN, 0);
            Send(first, invalid);
            var stale = Input(first, 1);
            stale.Generation++;
            Send(first, stale);
            ulong until = one.SimulationTick + 20;
            yield return Wait(() => Owned(first).SimulationTick >= until);
            Assert.That(Owned(first).State.Position, Is.EqualTo(one.State.Position));
            Assert.That(Owned(second).State.Position, Is.EqualTo(two.State.Position));
            var valid = Input(first, 1);
            valid.Move = new float2(-1, 0);
            Send(first, valid);
            yield return Wait(() => Owned(first).State.Position.x < one.State.Position.x - 0.05f);
            Assert.That(Owned(second).State.Position, Is.EqualTo(two.State.Position));
        }

        private static NetworkSession Start(bool server, ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            server ? new[] { "--server", "--port", "0" } : new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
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
        private static CombatInputRequest Input(NetworkSession client, ulong sequence)
        {
            var own = Owned(client);
            return new CombatInputRequest { SessionId = own.SessionId, Epoch = own.OwnerEpoch,
                ActorId = own.State.Id, Generation = own.State.Generation, Sequence = sequence,
                ObservedTick = own.SimulationTick, Aim = new float2(0, 1) };
        }
        private static void Send(NetworkSession client, CombatInputRequest input)
        {
            var manager = client.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(NetworkId), typeof(NetworkStreamInGame));
            var message = manager.CreateEntity(typeof(CombatInputRequest), typeof(SendRpcCommandRequest));
            manager.SetComponentData(message, input);
            manager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = query.GetSingletonEntity() });
        }
        private static IEnumerator Wait(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 12) yield return null;
            Assert.That(ready(), Is.True, "Real UDP input must reach the authoritative simulation before timeout.");
        }
    }
}
