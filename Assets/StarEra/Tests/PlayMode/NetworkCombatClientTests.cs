using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;
using Unity.NetCode;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkCombatClientTests
    {
        [UnityTest]
        public IEnumerator FacadeReadsOwnPlayerSendsInputAndClearsAfterDisconnect()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                var facade = new NetworkCombatClient(client);
                var actors = new List<NetworkActorSnapshot>();
                var clock = Stopwatch.StartNew();
                while ((!facade.Read(actors) || actors.Count != 10) && clock.Elapsed.TotalSeconds < 12) yield return null;
                Assert.That(actors.Count, Is.EqualTo(10),
                    $"Server joined={server.Status.JoinedTotal} active={server.Status.ActiveConnections} rejected={server.Status.RejectedTotal}; "
                    + $"Client joined={client.Status.JoinedTotal} active={client.Status.ActiveConnections} rejected={client.Status.RejectedTotal} id={client.Status.NetworkId}");
                int locals = 0;
                NetworkActorSnapshot local = default;
                foreach (var actor in actors) if (actor.IsLocal) { locals++; local = actor; }
                Assert.That(locals, Is.EqualTo(1));
                Assert.That(local.State.Kind, Is.EqualTo(ActorKind.Player));
                Assert.That(new NetworkTick { SerializedData = local.SnapshotNetworkTick }.IsValid, Is.True,
                    "The facade must expose the network anchor from the same authoritative snapshot.");
                Assert.That(facade.TrySend(new float2(1, 0), new float2(1, 0), CommandButtons.None), Is.True);
                bool moved = false;
                while (!moved && clock.Elapsed.TotalSeconds < 12)
                {
                    facade.Read(actors);
                    foreach (var actor in actors)
                        if (actor.IsLocal && actor.State.Position.x > local.State.Position.x + 0.05f) moved = true;
                    yield return null;
                }
                Assert.That(moved, Is.True);
                var anotherFacade = new NetworkCombatClient(client);
                Assert.That(anotherFacade.TrySend(float2.zero, new float2(1, 0), CommandButtons.Attack), Is.True);
                bool attacked = false;
                while (!attacked && clock.Elapsed.TotalSeconds < 12)
                {
                    facade.Read(actors);
                    foreach (var actor in actors) if (actor.IsLocal && actor.State.ActionSequence > 0) attacked = true;
                    yield return null;
                }
                Assert.That(attacked, Is.True, "Input sequence belongs to the session across facade instances.");
                client.RequestDisconnect();
                while (client.Status.ActiveConnections != 0 && clock.Elapsed.TotalSeconds < 12) yield return null;
                Assert.That(facade.Read(actors), Is.False);
                Assert.That(actors, Is.Empty);
                Assert.That(facade.TrySend(float2.zero, float2.zero, CommandButtons.Attack), Is.False);
                client.Dispose();
                Assert.DoesNotThrow(() => facade.Read(actors));
                Assert.That(actors, Is.Empty);
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
    }
}
