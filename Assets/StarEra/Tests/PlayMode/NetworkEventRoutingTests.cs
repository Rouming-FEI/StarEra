using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkEventRoutingTests
    {
        [UnityTest] public IEnumerator DistantObserverSkipsUnrelatedEventsAndItsOwnStreamRemainsContiguous()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var first = Client(server); using var second = Client(server);
                var one = new NetworkCombatClient(first); var two = new NetworkCombatClient(second);
                var snapshots = new List<NetworkActorSnapshot>();
                yield return Wait(() => one.Read(snapshots) && snapshots.Count == 11 && two.Read(snapshots) && snapshots.Count == 11);
                var near = Owned(one); var far = Owned(two);
                MoveAuthority(server, far, new float2(600));
                yield return Wait(() => two.Read(snapshots) && snapshots.Count == 1);
                ulong tick = Tick(server);
                yield return Wait(() => Tick(server) >= tick + 20);
                var local = new List<CombatEventDelivery>(); var distant = new List<CombatEventDelivery>();
                two.DrainEvents(distant);
                ulong previous = LastSequence(second);
                Assert.That(one.TrySend(0, new float2(0, 1), CommandButtons.Attack), Is.True);
                yield return Wait(() =>
                {
                    one.DrainEvents(local);
                    foreach (var value in local)
                        if (value.Event.Source == near.Id && value.Event.Kind == CombatEventKind.ActionStarted) return true;
                    return false;
                });
                tick = Tick(server);
                yield return Wait(() => Tick(server) >= tick + 30);
                two.DrainEvents(distant);
                Assert.That(distant, Is.Empty, "The distant connection must not receive unrelated combat events.");
                Assert.That(LastSequence(second), Is.EqualTo(previous));
                Assert.That(two.TrySend(0, new float2(0, 1), CommandButtons.Attack), Is.True);
                CombatEventDelivery own = default;
                yield return Wait(() =>
                {
                    two.DrainEvents(distant);
                    foreach (var value in distant)
                        if (value.Event.Source == far.Id) { own = value; return true; }
                    return false;
                });
                Assert.That(own.Sequence, Is.EqualTo(previous + 1), "Filtered events must not consume this connection's sequence.");
                MoveAuthority(server, Owned(two), near.Position);
                yield return Wait(() => two.Read(snapshots) && snapshots.Count == 11);
                Assert.That(one.TrySend(0, new float2(0, 1), CommandButtons.Attack), Is.True);
                yield return Wait(() =>
                {
                    two.DrainEvents(distant);
                    foreach (var value in distant)
                        if (value.Event.Source == near.Id && value.Event.Kind == CombatEventKind.ActionStarted) return true;
                    return false;
                });
                Assert.That(first.Status.ActiveConnections, Is.EqualTo(1));
                Assert.That(second.Status.ActiveConnections, Is.EqualTo(1));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
        private static NetworkSession Client(NetworkSession server) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
        private static ActorState Owned(NetworkCombatClient client)
        {
            var snapshots = new List<NetworkActorSnapshot>(); client.Read(snapshots);
            foreach (var value in snapshots) if (value.IsLocal) return value.State;
            throw new InvalidOperationException("Missing owner.");
        }
        private static void MoveAuthority(NetworkSession server, ActorState actor, float2 position)
        {
            var bridge = server.World.GetExistingSystemManaged<CombatServerSystem>();
            var combat = typeof(CombatServerSystem).GetField("combat", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bridge);
            actor.Position = actor.PreviousPosition = position;
            // Fixture setup changes the real simulation slot; subsequent ticks, commands and delivery remain production paths.
            combat.GetType().GetMethod("SetSlot", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(combat, new object[] { actor.Id - 1, actor });
        }
        private static ulong Tick(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatServerStatus));
            return query.GetSingleton<CombatServerStatus>().Tick;
        }
        private static ulong LastSequence(NetworkSession client)
        {
            using var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatEventClientStatus));
            return query.GetSingleton<CombatEventClientStatus>().LastSequence;
        }
        private static IEnumerator Wait(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            bool reached = ready();
            while (!reached && watch.Elapsed.TotalSeconds < 15) { yield return null; reached = ready(); }
            Assert.That(reached, Is.True, "Event routing timeout.");
        }
    }
}
