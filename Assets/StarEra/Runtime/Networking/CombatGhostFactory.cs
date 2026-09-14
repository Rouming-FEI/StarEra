using System;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    internal static class CombatGhostFactory
    {
        public static void Initialize(World world)
        {
            var manager = world.EntityManager;
            using var existing = manager.CreateEntityQuery(typeof(CombatGhostPrefab));
            if (!existing.IsEmptyIgnoreFilter) throw new InvalidOperationException("Combat prefab already registered.");
            var prefab = manager.CreateEntity(typeof(CombatGhostState), typeof(GhostOwner), typeof(CombatPredictedState));
            manager.AddBuffer<CombatTickInput>(prefab);
            GhostPrefabCreation.ConvertToGhostPrefab(manager, prefab, new GhostPrefabCreation.Config
            {
                Name = new FixedString64Bytes("StarEra.CombatActor.v5"), Importance = 1, MaxSendRate = 60,
                SupportedGhostModes = GhostModeMask.All, DefaultGhostMode = GhostMode.OwnerPredicted,
                OptimizationMode = GhostOptimizationMode.Dynamic
            });
            var holder = manager.CreateEntity(typeof(CombatGhostPrefab));
            manager.SetComponentData(holder, new CombatGhostPrefab { Value = prefab });
            if (!world.IsServer()) return;
            manager.AddComponent<CombatServerStatus>(holder);
            var rate = new ClientServerTickRate
            {
                SimulationTickRate = 60, NetworkTickRate = 60,
                MaxSimulationStepsPerFrame = 4, MaxSimulationStepBatchSize = 4
            };
            rate.ResolveDefaults();
            using var rates = manager.CreateEntityQuery(typeof(ClientServerTickRate));
            if (rates.IsEmptyIgnoreFilter) manager.AddComponentData(holder, rate);
            else manager.SetComponentData(rates.GetSingletonEntity(), rate);
        }
    }
}
