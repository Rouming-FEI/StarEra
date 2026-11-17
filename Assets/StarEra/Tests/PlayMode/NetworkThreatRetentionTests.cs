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
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class NetworkThreatRetentionTests
    {
        [UnityTest] public IEnumerator AHitRetainsItsDistantAttackerUntilTheThreatExpires() => Verify(false);
        [UnityTest] public IEnumerator RegionIsolationOverridesAnActiveCombatThreat() => Verify(true);
        private static IEnumerator Verify(bool isolate)
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1",
                    "--port", server.BoundPort.ToString() }));
                var facade = new NetworkCombatClient(client);
                var snapshots = new List<NetworkActorSnapshot>();
                yield return Wait(() => facade.Read(snapshots) && snapshots.Count == 10, "initial baseline");
                var manager = server.World.EntityManager;
                using (var query = manager.CreateEntityQuery(typeof(CombatAoiSettings)))
                {
                    var settings = query.GetSingleton<CombatAoiSettings>(); settings.ExitDelayTicks = 0;
                    manager.SetComponentData(query.GetSingletonEntity(), settings);
                }
                ActorState player = default;
                foreach (var actor in snapshots) if (actor.IsLocal) player = actor.State;
                int attacker = 0;
                var events = new List<CombatEventDelivery>();
                yield return Wait(() =>
                {
                    facade.DrainEvents(events);
                    foreach (var value in events)
                        if (value.Event.Target == player.Id && value.Event.Kind == CombatEventKind.Hit)
                        { attacker = value.Event.Source; return true; }
                    return false;
                }, "real authoritative hit");
                server.World.GetExistingSystemManaged<CombatServerSystem>().Enabled = false;
                Entity target = Entity.Null;
                using (var query = manager.CreateEntityQuery(typeof(CombatGhostState)))
                using (var entities = query.ToEntityArray(Allocator.Temp))
                    foreach (var entity in entities)
                    {
                        var ghost = manager.GetComponentData<CombatGhostState>(entity);
                        if (ghost.State.Id != attacker) continue;
                        target = entity;
                        ghost.State.Position = ghost.State.PreviousPosition = player.Position + new float2(120, 0);
                        manager.SetComponentData(entity, ghost);
                    }
                Assert.That(target, Is.Not.EqualTo(Entity.Null));
                ulong before = Tick(server);
                yield return Wait(() => Tick(server) >= before + 10, "AOI after leaving the spatial range");
                Assert.That(Present(client, attacker), Is.True, "A hit source must survive spatial AOI exit while its threat is active.");
                if (isolate) manager.AddComponentData(target, new CombatAoiSpace { Region = 1 });
                yield return Wait(() => !Present(client, attacker), isolate ? "region isolation" : "threat expiry");
                if (!isolate) Assert.That(Tick(server) - before, Is.InRange(150ul, 240ul));
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
        private static ulong Tick(NetworkSession server)
        {
            using var query = server.World.EntityManager.CreateEntityQuery(typeof(CombatAoiStatus));
            return query.GetSingleton<CombatAoiStatus>().Tick;
        }
        private static bool Present(NetworkSession client, int id)
        {
            using var query = client.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            using var states = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
            foreach (var state in states) if (state.State.Id == id) return true;
            return false;
        }
        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var watch = Stopwatch.StartNew(); bool reached = ready();
            while (!reached && watch.Elapsed.TotalSeconds < 15) { yield return null; reached = ready(); }
            Assert.That(reached, Is.True, reason);
        }
    }
}
