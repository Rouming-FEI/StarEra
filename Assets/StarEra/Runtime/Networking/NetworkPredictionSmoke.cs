using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;
using UnityEngine;

namespace StarEra.Networking
{
    public sealed partial class NetworkSessionHost
    {
        private bool predictionProved, predictionPerturbed;
        private ulong perturbSnapshot;
        private uint perturbGeneration;

        private void CaptureSmokePrediction(SessionStatus session)
        {
            if (session.ActiveConnections != 1) return;
            var manager = Session.World.EntityManager;
            using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(CombatPredictedState), typeof(GhostOwner));
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                if (manager.GetComponentData<GhostOwner>(entity).NetworkId != session.NetworkId) continue;
                var authority = manager.GetComponentData<CombatGhostState>(entity);
                if (authority.SessionId != session.SessionId || authority.OwnerEpoch != session.ConnectionEpoch) continue;
                var prediction = manager.GetComponentData<CombatPredictedState>(entity);
                using var statusQuery = manager.CreateEntityQuery(typeof(CombatPredictionStatus));
                var state = statusQuery.GetSingleton<CombatPredictionStatus>();
                int slots = manager.GetBuffer<CombatTickInput>(entity, true).Length;
                if (state.Steps == 0 || slots == 0 || slots > 64 || !prediction.CommandDriven) return;
                if (!predictionPerturbed)
                {
                    perturbSnapshot = authority.SimulationTick;
                    perturbGeneration = authority.State.Generation;
                    prediction.State.Position += new float2(20, 0);
                    manager.SetComponentData(entity, prediction);
                    predictionPerturbed = true;
                    return;
                }
                if (authority.State.Generation != perturbGeneration) throw new System.InvalidOperationException("Prediction probe crossed a life boundary.");
                if (authority.SimulationTick <= perturbSnapshot + 10 || state.RepeatedSteps == 0
                    || prediction.State.Generation != authority.State.Generation || prediction.SimulationTick < authority.SimulationTick
                    || !math.all(math.isfinite(prediction.State.Position))
                    || math.distance(prediction.State.Position, authority.State.Position) > 1) return;
                predictionProved = true;
                Debug.Log($"[StarEra.Network] PREDICTION passed=True steps={state.Steps} repeated={state.RepeatedSteps} commandSlots={slots} restored=True tick={prediction.SimulationTick} authoritativeTick={authority.SimulationTick} networkTick={authority.SnapshotNetworkTick} session={session.SessionId} epoch={session.ConnectionEpoch}");
                return;
            }
        }
    }
}
