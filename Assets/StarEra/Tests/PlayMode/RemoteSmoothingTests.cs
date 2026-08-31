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
    public class RemoteSmoothingTests
    {
        [UnityTest]
        public IEnumerator RawUdpHistoriesProduceRemotePosesWithoutChangingAuthoritativeState()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var first = Client(server.BoundPort);
                using var second = Client(server.BoundPort);
                var client = new NetworkCombatClient(first);
                var actors = new List<NetworkActorSnapshot>();
                var clock = Stopwatch.StartNew();
                bool smoothed = false;
                while (!smoothed && clock.Elapsed.TotalSeconds < 15)
                {
                    client.Read(actors);
                    foreach (var actor in actors)
                    {
                        if (actor.IsLocal) Assert.That(actor.Presentation.IsValid, Is.False, "Local players must use their independent path.");
                        else if (actor.Presentation.Mode == RemotePoseMode.CatmullRom)
                        {
                            Assert.That(math.all(math.isfinite(actor.Presentation.Position)), Is.True);
                            Assert.That(math.length(actor.Presentation.Forward), Is.EqualTo(1).Within(0.0001f));
                            smoothed = true;
                        }
                    }
                    yield return null;
                }
                Assert.That(smoothed, Is.True, "Real received ghost history must drive four-point remote smoothing.");
                var manager = first.World.EntityManager;
                var before = new List<NetworkActorSnapshot>();
                client.Read(before);
                client.Read(actors);
                using (var query = manager.CreateEntityQuery(typeof(CombatGhostState)))
                using (var states = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp))
                    foreach (var state in states)
                        foreach (var actor in actors)
                            if (actor.State.Id == state.State.Id) Assert.That(actor.State, Is.EqualTo(state.State));
                first.RequestDisconnect();
                clock.Restart();
                while (first.Status.ActiveConnections != 0 && clock.Elapsed.TotalSeconds < 12) yield return null;
                Assert.That(client.Read(actors), Is.False);
                Assert.That(actors, Is.Empty);
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
    }
}
