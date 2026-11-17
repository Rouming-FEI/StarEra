using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace StarEra.Networking
{
    public sealed partial class NetworkSessionHost
    {
        private bool inputProved, movementSent, attackSent;
        private NetworkCombatClient smokeInput;
        private readonly List<NetworkActorSnapshot> smokeActors = new List<NetworkActorSnapshot>(64);
        private ActorState beforeInput;

        private void DriveSmokeInput(SessionStatus status)
        {
            if (Options.Role == NetworkRole.Server)
            {
                var manager = Session.World.EntityManager;
                using var stateQuery = manager.CreateEntityQuery(typeof(CombatServerStatus));
                var state = stateQuery.GetSingleton<CombatServerStatus>();
                if (state.ActivePlayers != 2 || state.AcceptedInputs < 4) return;
                using var query = manager.CreateEntityQuery(typeof(CombatGhostState));
                using var actors = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
                int exercised = 0;
                foreach (var actor in actors)
                    if (actor.State.Kind == ActorKind.Player && actor.State.ActionSequence > 0
                        && math.distance(actor.State.Position, actor.State.SpawnPosition) > 0.1f) exercised++;
                if (exercised != 2) return;
                inputProved = true;
                Debug.Log($"[StarEra.Network] INPUT passed=True role=Server actorId=0 sequence={state.AcceptedInputs} session={status.SessionId} epoch=0");
                return;
            }
            if (status.ActiveConnections != 1) return;
            if (smokeInput == null) smokeInput = new NetworkCombatClient(Session);
            if (!smokeInput.Read(smokeActors)) return;
            foreach (var actor in smokeActors)
            {
                if (!actor.IsLocal) continue;
                if (!movementSent)
                {
                    beforeInput = actor.State;
                    movementSent = smokeInput.TrySend(new float2(1, 0), new float2(0, 1), CommandButtons.None);
                    return;
                }
                if (actor.State.Generation != beforeInput.Generation || actor.State.Id != beforeInput.Id) return;
                if (math.distance(actor.State.Position, beforeInput.Position) < 0.1f) return;
                if (!attackSent)
                {
                    attackSent = smokeInput.TrySend(float2.zero, new float2(0, 1), CommandButtons.Attack);
                    return;
                }
                if (actor.State.ActionSequence <= beforeInput.ActionSequence) return;
                if (actor.LastInputSequence != Session.InputSequence || actor.LastInputTick == 0
                    || actor.LastInputTick > actor.Tick) return;
                inputProved = true;
                Debug.Log($"[StarEra.Network] INPUT passed=True role=Client actorId={actor.State.Id} sequence={Session.InputSequence} session={status.SessionId} epoch={status.ConnectionEpoch} ack={actor.LastInputSequence} consumedTick={actor.LastInputTick} snapshotTick={actor.Tick}");
                return;
            }
        }
    }
}
