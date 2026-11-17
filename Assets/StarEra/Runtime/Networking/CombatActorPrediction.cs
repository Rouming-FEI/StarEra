using StarEra.Simulation;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [GhostComponent(PrefabType = GhostPrefabType.AllPredicted, SendTypeOptimization = GhostSendType.OnlyPredictedClients)]
    public struct CombatPredictedState : IComponentData
    {
        [GhostField(Quantization = 0)] public ActorState State;
        [GhostField] public ulong SimulationTick;
        [GhostField] public uint NetworkTick;
        [GhostField] public CombatTickInputState Input;
        [GhostField] public bool CommandDriven;
    }

    public static class CombatActorPrediction
    {
        public static bool TryAdvance(ref CombatPredictedState prediction, NetworkTick end,
            DynamicBuffer<CombatTickInput> history, ulong sessionId, ulong epoch)
        {
            var anchor = new NetworkTick { SerializedData = prediction.NetworkTick };
            if (!prediction.CommandDriven || sessionId == 0 || epoch == 0 || !anchor.IsValid || !end.IsValid
                || prediction.State.Id <= 0 || prediction.State.Generation == 0 || prediction.State.Retired
                || prediction.State.Kind != ActorKind.Player) return false;
            int steps = end.TicksSince(anchor);
            if (steps < 1 || steps > 4 || !CombatTickMapping.TryMap(prediction.SimulationTick, anchor, end, out var last)) return false;
            var result = prediction;
            for (int step = 1; step <= steps; step++)
            {
                var network = anchor;
                network.Add((uint)step);
                ulong tick = last - (ulong)(steps - step);
                var command = new CombatCommand { ActorId = result.State.Id, Tick = tick };
                if (history.GetDataAtTick(network, out var input))
                    CombatTickInputResolver.TryResolve(input, result.State, sessionId, epoch,
                        network, tick, ref result.Input, out command);
                command.Buttons &= ~CommandButtons.Respawn;
                result.State = ActorTick.Advance(result.State, default, command, true, default, tick).Actor;
                result.SimulationTick = tick;
                result.NetworkTick = network.SerializedData;
            }
            prediction = result;
            return true;
        }
    }
}
