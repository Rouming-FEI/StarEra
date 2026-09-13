using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public partial class CombatServerSystem
    {
        private readonly Dictionary<int, CombatTickInputState> tickInputs = new Dictionary<int, CombatTickInputState>(32);
        private readonly HashSet<int> rpcPlayers = new HashSet<int>();

        private void BindCommandTargets()
        {
            using var connections = players.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
            {
                if (!Connected(connection)) continue;
                var owner = EntityManager.GetComponentData<CombatPlayerConnection>(connection);
                if (owner.ActorId <= 0 || owner.ActorId > ghosts.Count) continue;
                var ghost = ghosts[owner.ActorId - 1];
                if (ghost == Entity.Null || !EntityManager.Exists(ghost)) continue;
                EntityManager.SetComponentData(connection, new CommandTarget { targetEntity = ghost });
            }
        }

        private bool TryConsumeTickInput(ActorState actor, NetworkTick networkTick, ulong simulationTick,
            out CombatCommand command)
        {
            command = new CombatCommand { ActorId = actor.Id, Tick = simulationTick };
            if (rpcPlayers.Contains(actor.Id) || actor.Id > ghosts.Count || !owners.TryGetValue(actor.Id, out var owner)) return false;
            var ghost = ghosts[actor.Id - 1];
            if (ghost == Entity.Null || !EntityManager.Exists(ghost)
                || !EntityManager.GetBuffer<CombatTickInput>(ghost).GetDataAtTick(networkTick, out var input)) return false;
            tickInputs.TryGetValue(actor.Id, out var state);
            ulong previous = state.HighWater;
            bool valid = CombatTickInputResolver.TryResolve(input, actor, sessions.GetSingleton<SessionStatus>().SessionId,
                owner.Epoch, networkTick, simulationTick, ref state, out command);
            if (!valid) return false;
            tickInputs[actor.Id] = state;
            if (state.HighWater > previous && acceptedInputs < int.MaxValue) acceptedInputs++;
            return true;
        }

        private void ReadInputConfirmation(ActorState actor, out ulong sequence, out ulong tick)
        {
            if (tickInputs.TryGetValue(actor.Id, out var state))
            {
                CombatTickInputResolver.RefreshLife(actor, ref state);
                tickInputs[actor.Id] = state;
                sequence = state.LastSequence; tick = state.LastTick;
                return;
            }
            sequence = tick = 0;
            if (inputs.TryGetValue(actor.Id, out var input)) input.ReadAcknowledgement(actor, out sequence, out tick);
        }
    }
}
