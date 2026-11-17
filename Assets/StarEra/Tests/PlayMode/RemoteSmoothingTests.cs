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

        [UnityTest]
        public IEnumerator DepartedPoseIsDiscardedAndReusedActorRequiresItsNewGeneration()
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }));
                using var observer = Client(server.BoundPort);
                using var departing = Client(server.BoundPort);
                var client = new NetworkCombatClient(observer);
                var actors = new List<NetworkActorSnapshot>();
                NetworkActorSnapshot old = default, next = default;
                yield return Wait(() =>
                {
                    client.Read(actors);
                    foreach (var actor in actors)
                        if (!actor.IsLocal && actor.State.Kind == ActorKind.Player && actor.Presentation.IsValid)
                        { old = actor; return true; }
                    return false;
                }, "The observer must first cache a remote player pose.");
                var entity = FindActor(observer, old.State.Id);
                var smoothing = observer.World.GetExistingSystemManaged<RemoteSmoothingSystem>();
                Assert.That(smoothing.TryGetPose(entity, old.State.Id, old.State.Generation, out _), Is.True);
                departing.RequestDisconnect();
                yield return Wait(() =>
                {
                    client.Read(actors);
                    foreach (var actor in actors) if (actor.State.Id == old.State.Id) return false;
                    return server.Status.ActiveConnections == 1
                        && !smoothing.TryGetPose(entity, old.State.Id, old.State.Generation, out _);
                }, "Despawn must remove the departed entity's cached pose.");
                using var rejoined = Client(server.BoundPort);
                yield return Wait(() =>
                {
                    client.Read(actors);
                    foreach (var actor in actors)
                        if (actor.State.Id == old.State.Id && actor.State.Generation > old.State.Generation
                            && actor.Presentation.IsValid) { next = actor; return true; }
                    return false;
                }, "The reused actor slot must obtain a pose for its new life.");
                var replacement = FindActor(observer, next.State.Id);
                Assert.That(smoothing.TryGetPose(replacement, next.State.Id, old.State.Generation, out _), Is.False);
                Assert.That(smoothing.TryGetPose(replacement, next.State.Id, next.State.Generation, out var pose), Is.True);
                Assert.That(math.all(math.isfinite(pose.Position)), Is.True);
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }

        private static Entity FindActor(NetworkSession session, int id)
        {
            using var query = session.World.EntityManager.CreateEntityQuery(typeof(CombatGhostState));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (session.World.EntityManager.GetComponentData<CombatGhostState>(entity).State.Id == id) return entity;
            Assert.Fail("The actor ghost is missing.");
            return Entity.Null;
        }

        private static IEnumerator Wait(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < 15) yield return null;
            Assert.That(ready(), Is.True, reason);
        }

        private static NetworkSession Client(ushort port) => NetworkSession.Start(NetworkLaunchOptions.Parse(
            new[] { "--connect", "127.0.0.1", "--port", port.ToString() }));
    }
}
