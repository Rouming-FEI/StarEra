using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;

namespace StarEra.NetcodeProbe
{
    public static class ImportanceProbe
    {
        public static bool Validate(World[] worlds, Entity first, Entity second, Action<int> step)
        {
            var manager = worlds[0].EntityManager;
            using var relevanceQuery = manager.CreateEntityQuery(typeof(GhostRelevancy));
            var relevance = relevanceQuery.GetSingleton<GhostRelevancy>();
            relevance.GhostRelevancyMode = GhostRelevancyMode.Disabled;
            manager.SetComponentData(relevanceQuery.GetSingletonEntity(), relevance);
            manager.SetComponentData(first, LocalTransform.FromPosition(10, 0, 10));
            manager.SetComponentData(second, LocalTransform.FromPosition(210, 0, 10));
            manager.AddSharedComponent(first, new GhostDistancePartitionShared { Index = new int3(0, 0, 0) });
            manager.AddSharedComponent(second, new GhostDistancePartitionShared { Index = new int3(4, 0, 0) });
            var config = manager.CreateEntity(typeof(GhostImportance), typeof(GhostDistanceData));
            manager.SetComponentData(config, new GhostDistanceData
            {
                TileSize = new int3(50), TileCenter = int3.zero, TileBorderWidth = new float3(1)
            });
            manager.SetComponentData(config, new GhostImportance
            {
                BatchScaleImportanceFunction = GhostDistanceImportance.BatchScaleFunctionPointer,
                GhostConnectionComponentType = ComponentType.ReadOnly<GhostConnectionPosition>(),
                GhostImportanceDataType = ComponentType.ReadOnly<GhostDistanceData>(),
                GhostImportancePerChunkDataType = ComponentType.ReadOnly<GhostDistancePartitionShared>()
            });
            using var sendQuery = manager.CreateEntityQuery(typeof(GhostSendSystemData));
            var sending = sendQuery.GetSingleton<GhostSendSystemData>();
            sending.MinDistanceScaledSendImportance = 100 * sending.ImportanceScalingMultiplier;
            manager.SetComponentData(sendQuery.GetSingletonEntity(), sending);
            using var clientIdQuery = worlds[1].EntityManager.CreateEntityQuery(typeof(NetworkId));
            int clientA = clientIdQuery.GetSingleton<NetworkId>().Value;
            using var connectionQuery = manager.CreateEntityQuery(typeof(NetworkId));
            using var connections = connectionQuery.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
            {
                bool isA = manager.GetComponentData<NetworkId>(connection).Value == clientA;
                manager.AddComponentData(connection, new GhostConnectionPosition
                    { Position = new float3(isA ? 10 : 210, 0, 10) });
                manager.AddComponentData(connection, new NetworkStreamSnapshotTargetSize { Value = 256 });
            }
            step(80);
            int firstId = manager.GetComponentData<GhostInstance>(first).ghostId;
            int secondId = manager.GetComponentData<GhostInstance>(second).ghostId;
            var initial = Measure(worlds, first, second, firstId, secondId, step);
            foreach (var connection in connections)
            {
                bool isA = manager.GetComponentData<NetworkId>(connection).Value == clientA;
                manager.SetComponentData(connection, new GhostConnectionPosition
                    { Position = new float3(isA ? 210 : 10, 0, 10) });
            }
            step(32);
            var swapped = Measure(worlds, first, second, firstId, secondId, step);
            Debug.Log($"[NetcodeProbe] Group receipts initial A={initial[0]}/{initial[1]} B={initial[2]}/{initial[3]}; swapped A={swapped[0]}/{swapped[1]} B={swapped[2]}/{swapped[3]}");
            return initial[0] > initial[1] * 2 && initial[3] > initial[2] * 2
                && swapped[1] > swapped[0] * 2 && swapped[2] > swapped[3] * 2
                && initial[1] > 0 && initial[2] > 0 && swapped[0] > 0 && swapped[3] > 0;
        }

        private static int[] Measure(World[] worlds, Entity first, Entity second,
            int firstId, int secondId, Action<int> step)
        {
            var last = new Dictionary<int, int>();
            var counts = new int[4];
            Capture(worlds, firstId, secondId, last, counts);
            Array.Clear(counts, 0, counts.Length);
            for (int frame = 0; frame < 160; frame++)
            {
                worlds[0].EntityManager.SetComponentData(first,
                    LocalTransform.FromPosition(10 + math.sin(frame * 0.27f), 0, 10));
                worlds[0].EntityManager.SetComponentData(second,
                    LocalTransform.FromPosition(210 + math.sin(frame * 0.41f), 0, 10));
                step(1);
                Capture(worlds, firstId, secondId, last, counts);
            }
            return counts;
        }

        private static void Capture(World[] worlds, int firstId, int secondId,
            Dictionary<int, int> last, int[] counts)
        {
            for (int client = 1; client <= 2; client++)
            {
                var manager = worlds[client].EntityManager;
                using var query = manager.CreateEntityQuery(typeof(GhostInstance), typeof(SnapshotData));
                using var entities = query.ToEntityArray(Allocator.Temp);
                foreach (var entity in entities)
                {
                    int id = manager.GetComponentData<GhostInstance>(entity).ghostId;
                    if (id != firstId && id != secondId) continue;
                    int key = (client - 1) * 2 + (id == firstId ? 0 : 1);
                    int index = manager.GetComponentData<SnapshotData>(entity).LatestIndex;
                    if (last.TryGetValue(key, out int previous) && previous != index) counts[key]++;
                    last[key] = index;
                }
            }
        }
    }
}
