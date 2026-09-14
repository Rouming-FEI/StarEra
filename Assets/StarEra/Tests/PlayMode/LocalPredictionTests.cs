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
    public class LocalPredictionTests
    {
        [UnityTest]
        public IEnumerator OwnerPredictsBeforeConfirmationAndSnapshotRestoresPerturbedPrediction()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var client = Client(server.BoundPort);
                using var other = Client(server.BoundPort);
                yield return Wait(() => Owned(client) != Entity.Null && Owned(other) != Entity.Null, "player ghosts");
                var manager = client.World.EntityManager;
                var local = Owned(client);
                Assert.That(manager.HasComponent<PredictedGhost>(local), Is.True);
                Assert.That(manager.HasComponent<CombatPredictedState>(local), Is.True);
                using (var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner)))
                using (var entities = query.ToEntityArray(Allocator.Temp))
                    foreach (var entity in entities)
                        if (manager.GetComponentData<GhostOwner>(entity).NetworkId != client.Status.NetworkId)
                            Assert.That(manager.HasComponent<CombatPredictedState>(entity), Is.False);
                var before = manager.GetComponentData<CombatGhostState>(local);
                SetSnapshots(server.World, false);
                Assert.That(new NetworkCombatClient(client).TrySend(new float2(1, 0), new float2(1, 0), CommandButtons.None), Is.True);
                bool ahead = false;
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 15)
                {
                    var authoritative = manager.GetComponentData<CombatGhostState>(local);
                    var prediction = manager.GetComponentData<CombatPredictedState>(local);
                    if (authoritative.LastInputSequence == 0 && prediction.State.Position.x > before.State.Position.x + 0.01f)
                    { ahead = true; break; }
                    yield return null;
                }
                Assert.That(ahead, Is.True, "A real prediction tick must move before the authoritative input acknowledgement.");
                SetSnapshots(server.World, true);
                yield return Wait(() => manager.GetComponentData<CombatGhostState>(local).LastInputSequence == 1, "input acknowledgement");
                ulong observed = manager.GetComponentData<CombatGhostState>(local).SimulationTick;
                var perturbed = manager.GetComponentData<CombatPredictedState>(local);
                perturbed.State.Position += new float2(20, 0);
                manager.SetComponentData(local, perturbed);
                yield return Wait(() =>
                {
                    var authoritative = manager.GetComponentData<CombatGhostState>(local);
                    var prediction = manager.GetComponentData<CombatPredictedState>(local);
                    return authoritative.SimulationTick > observed + 10
                        && math.distance(prediction.State.Position, authoritative.State.Position) < 1;
                }, "framework snapshot restore and replay must remove the 20 metre error");
                Assert.That(manager.GetComponentData<CombatGhostState>(local).State.Position.x, Is.LessThan(before.State.Position.x + 2));
                var snapshots = new System.Collections.Generic.List<NetworkActorSnapshot>();
                Assert.That(new NetworkCombatClient(client).Read(snapshots), Is.True);
                foreach (var snapshot in snapshots)
                {
                    Assert.That(snapshot.HasPrediction, Is.EqualTo(snapshot.IsLocal));
                    if (!snapshot.IsLocal) continue;
                    var authority = manager.GetComponentData<CombatGhostState>(local);
                    var prediction = manager.GetComponentData<CombatPredictedState>(local);
                    Assert.That(snapshot.State, Is.EqualTo(authority.State));
                    Assert.That(snapshot.LocalPrediction, Is.EqualTo(prediction.State));
                    Assert.That(snapshot.PredictionTick, Is.EqualTo(prediction.SimulationTick));
                }
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
        private static void SetSnapshots(World world, bool enabled)
            => world.Unmanaged.ResolveSystemStateRef(world.GetExistingSystem<GhostSendSystem>()).Enabled = enabled;

        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
        private static Entity Owned(NetworkSession session)
        {
            var manager = session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId == session.Status.NetworkId) return entity;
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
