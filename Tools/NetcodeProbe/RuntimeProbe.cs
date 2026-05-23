using System;
using System.Reflection;
using System.Threading;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Networking.Transport;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;

namespace StarEra.NetcodeProbe
{
    public static class RuntimeProbe
    {
        private static World[] worlds;
        private static double elapsed;
        private static int checks;

        private struct UdpDrivers : INetworkStreamDriverConstructor
        {
            public void CreateClientDriver(World world, ref NetworkDriverStore store, NetDebug debug)
                => DefaultDriverBuilder.RegisterClientUdpDriver(world, ref store, debug,
                    DefaultDriverBuilder.GetNetworkClientSettings());
            public void CreateServerDriver(World world, ref NetworkDriverStore store, NetDebug debug)
                => DefaultDriverBuilder.RegisterServerUdpDriver(world, ref store, debug,
                    DefaultDriverBuilder.GetNetworkServerSettings());
        }

        public static void Run()
        {
            int exit = 1;
            var previous = NetworkStreamReceiveSystem.DriverConstructor;
            var previousWorld = World.DefaultGameObjectInjectionWorld;
            try
            {
                NetworkStreamReceiveSystem.DriverConstructor = new UdpDrivers();
                worlds = new World[3];
                worlds[0] = ClientServerBootstrap.CreateServerWorld("ProbeServer");
                worlds[1] = ClientServerBootstrap.CreateClientWorld("ProbeClientA");
                worlds[2] = ClientServerBootstrap.CreateClientWorld("ProbeClientB");
                foreach (var world in worlds)
                {
                    ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(world);
                    // EditMode's engine delta is zero; retain the probe's explicit clock.
                    world.GetExistingSystemManaged<UpdateWorldTimeSystem>().Enabled = false;
                }
                Step(4);
                var prefabs = new Entity[3];
                for (int i = 0; i < worlds.Length; i++)
                {
                    var manager = worlds[i].EntityManager;
                    prefabs[i] = manager.CreateEntity(typeof(LocalTransform));
                    manager.SetComponentData(prefabs[i], LocalTransform.Identity);
                    GhostPrefabCreation.ConvertToGhostPrefab(manager, prefabs[i], new GhostPrefabCreation.Config
                    {
                        Name = "ProbeMovingEntity", Importance = 100,
                        SupportedGhostModes = GhostModeMask.Interpolated,
                        DefaultGhostMode = GhostMode.Interpolated,
                        OptimizationMode = GhostOptimizationMode.Dynamic
                    });
                }
                var driver = Get<NetworkStreamDriver>(worlds[0]);
                Check(driver.Listen(NetworkEndpoint.LoopbackIpv4.WithPort(0)), "UDP listen");
                var endpoint = driver.GetLocalEndPoint();
                Set(worlds[0], driver);
                for (int i = 1; i < worlds.Length; i++)
                {
                    driver = Get<NetworkStreamDriver>(worlds[i]);
                    driver.Connect(worlds[i].EntityManager, endpoint);
                    Set(worlds[i], driver);
                }
                Step(100);
                foreach (var world in worlds)
                    Debug.Log($"[NetcodeProbe] Clock {world.Name}: delta={world.Time.DeltaTime}, elapsed={world.Time.ElapsedTime}, tick={Get<NetworkTime>(world).ServerTick}");
                using (var connections = worlds[0].EntityManager.CreateEntityQuery(typeof(NetworkId)))
                    Check(connections.CalculateEntityCount() == 2, "two UDP connections");
                foreach (var world in worlds)
                {
                    using var query = world.EntityManager.CreateEntityQuery(typeof(NetworkId));
                    using var entities = query.ToEntityArray(Allocator.Temp);
                    foreach (var entity in entities)
                        world.EntityManager.AddComponent<NetworkStreamInGame>(entity);
                }
                var relevant = Get<GhostRelevancy>(worlds[0]);
                relevant.GhostRelevancyMode = GhostRelevancyMode.SetIsRelevant;
                Set(worlds[0], relevant);
                var first = worlds[0].EntityManager.Instantiate(prefabs[0]);
                var second = worlds[0].EntityManager.Instantiate(prefabs[0]);
                Step(10);
                int firstId = worlds[0].EntityManager.GetComponentData<GhostInstance>(first).ghostId;
                int secondId = worlds[0].EntityManager.GetComponentData<GhostInstance>(second).ghostId;
                var firstKey = new RelevantGhostForConnection(Get<NetworkId>(worlds[1]).Value, firstId);
                var secondKey = new RelevantGhostForConnection(Get<NetworkId>(worlds[2]).Value, secondId);
                relevant.GhostRelevancySet.Add(firstKey, 1);
                relevant.GhostRelevancySet.Add(secondKey, 1);
                Step(80);
                Check(HasOnlyGhost(worlds[1], firstId) && HasOnlyGhost(worlds[2], secondId),
                    "per-observer relevancy");
                relevant.GhostRelevancySet.Remove(firstKey);
                Step(80);
                Check(GhostCount(worlds[1]) == 0 && HasOnlyGhost(worlds[2], secondId)
                    && worlds[0].EntityManager.Exists(first), "irrelevant despawn preserves server entity");
                relevant.GhostRelevancySet.Add(firstKey, 1);
                Step(80);
                Check(HasOnlyGhost(worlds[1], firstId), "re-enter AOI restores ghost");
                for (int i = 0; i < 90; i++)
                {
                    worlds[0].EntityManager.SetComponentData(first, LocalTransform.FromPosition(i, 0, 0));
                    Step(1);
                }
                var snapshotProbe = worlds[1].GetOrCreateSystemManaged<SnapshotProbe>();
                snapshotProbe.Update();
                Check(snapshotProbe.ValidSampleCount >= 4 && snapshotProbe.DistinctPositions >= 4,
                    "raw snapshot history has four distinct positions");
                Check(snapshotProbe.InterpolationPassed, "four-point time-based interpolation");
                Check(ImportanceProbe.Validate(worlds, first, second, Step),
                    "group frequency follows each observer without starvation");
                Debug.Log($"[NetcodeProbe] PASS {checks} checks; history={snapshotProbe.ValidSampleCount}");
                exit = 0;
            }
            catch (Exception error) { Debug.LogException(error); }
            finally
            {
                if (worlds != null)
                    for (int i = worlds.Length - 1; i >= 0; i--)
                        if (worlds[i] != null && worlds[i].IsCreated) worlds[i].Dispose();
                World.DefaultGameObjectInjectionWorld = previousWorld;
                NetworkStreamReceiveSystem.DriverConstructor = previous;
                // Package tests invoke this EditMode cleanup internally. It is probe-only;
                // a batch executeMethod does not trigger the normal exit-PlayMode callback.
                var netcode = typeof(ClientServerBootstrap).Assembly.GetType("Unity.NetCode.Netcode", true);
                var cleanup = netcode.GetMethod("DisposeAfterEnterEditMode", BindingFlags.Static | BindingFlags.NonPublic);
                if (cleanup == null) throw new MissingMethodException("Netcode 1.14.3 EditMode cleanup changed.");
                cleanup.Invoke(null, null);
                EditorApplication.Exit(exit);
            }
        }

        private static void Step(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                elapsed += 1.0 / 60;
                foreach (var world in worlds)
                {
                    world.SetTime(new TimeData(elapsed, 1f / 60));
                    world.Update();
                    world.EntityManager.CompleteAllTrackedJobs();
                }
                Thread.Sleep(16);
            }
        }

        private static T Get<T>(World world) where T : unmanaged, IComponentData
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T));
            return query.GetSingleton<T>();
        }

        private static void Set<T>(World world, T value) where T : unmanaged, IComponentData
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(T));
            world.EntityManager.SetComponentData(query.GetSingletonEntity(), value);
        }

        private static int GhostCount(World world)
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(GhostInstance));
            return query.CalculateEntityCount();
        }

        private static bool HasOnlyGhost(World world, int id)
        {
            using var query = world.EntityManager.CreateEntityQuery(typeof(GhostInstance));
            return query.CalculateEntityCount() == 1 && query.GetSingleton<GhostInstance>().ghostId == id;
        }

        private static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("[NetcodeProbe] FAIL " + name);
            checks++;
            Debug.Log("[NetcodeProbe] PASS " + name);
        }
    }
}
