using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkCombatDeathEventTests
    {
        [UnityTest]
        public IEnumerator AuthoritativeHitsDeathAndRespawnArriveWithTheirOriginalLife()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }));
                var facade = new NetworkCombatClient(client);
                var actors = new List<NetworkActorSnapshot>();
                var events = new List<CombatEventDelivery>();
                var elapsed = Stopwatch.StartNew();
                var seen = new HashSet<ulong>();
                uint deadGeneration = 0, respawnGeneration = 0;
                int hits = 0, deaths = 0, playerId = 0;
                double nextInput = 0;
                while (respawnGeneration == 0 && elapsed.Elapsed.TotalSeconds < 30)
                {
                    facade.Read(actors);
                    foreach (var actor in actors)
                    {
                        if (!actor.IsLocal) continue;
                        playerId = actor.State.Id;
                        if (actor.State.Health <= 0 && elapsed.Elapsed.TotalSeconds >= nextInput)
                        {
                            nextInput = elapsed.Elapsed.TotalSeconds + 0.1;
                            facade.TrySend(float2.zero, new float2(0, 1), CommandButtons.Respawn);
                        }
                    }
                    facade.DrainEvents(events);
                    foreach (var delivery in events)
                    {
                        Assert.That(seen.Add(delivery.Sequence), Is.True, "Events cannot be delivered twice.");
                        var value = delivery.Event;
                        if (value.Target != playerId) continue;
                        if (value.Kind == CombatEventKind.Hit)
                        {
                            hits++;
                            Assert.That(value.Amount, Is.GreaterThan(0));
                            Assert.That(value.SourceGeneration, Is.GreaterThan(0));
                            Assert.That(value.TargetGeneration, Is.EqualTo(1));
                        }
                        if (value.Kind == CombatEventKind.Died) { deaths++; deadGeneration = value.TargetGeneration; }
                        if (value.Kind == CombatEventKind.Respawned)
                        {
                            respawnGeneration = value.TargetGeneration;
                            Assert.That(value.SourceGeneration, Is.Zero);
                        }
                    }
                    yield return null;
                }
                Assert.That(hits, Is.GreaterThan(0));
                Assert.That(deaths, Is.EqualTo(1));
                Assert.That(deadGeneration, Is.EqualTo(1));
                Assert.That(respawnGeneration, Is.EqualTo(2));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
    }
}
