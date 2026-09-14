using Unity.Collections;
using System.Collections.Generic;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public partial class CombatServerSystem
    {
        private readonly Dictionary<Entity, int> receiveCounts = new Dictionary<Entity, int>(32);

        private void ReceiveInputs()
        {
            using var query = EntityManager.CreateEntityQuery(typeof(CombatInputRequest), typeof(ReceiveRpcCommandRequest));
            using var messages = query.ToEntityArray(Allocator.Temp);
            receiveCounts.Clear();
            int handled = 0;
            foreach (var message in messages)
            {
                var request = EntityManager.GetComponentData<CombatInputRequest>(message);
                var connection = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                bool accepted = false;
                if (++handled <= 256 && EntityManager.Exists(connection) && Connected(connection)
                    && EntityManager.HasComponent<CombatPlayerConnection>(connection))
                {
                    receiveCounts.TryGetValue(connection, out int count);
                    if (count < 16 && (count != 0 || receiveCounts.Count < 32))
                    {
                        receiveCounts[connection] = count + 1;
                        var owner = EntityManager.GetComponentData<CombatPlayerConnection>(connection);
                        var session = EntityManager.GetComponentData<SessionConnection>(connection);
                        if (session.ConnectionEpoch == owner.Epoch && session.NetworkId == owner.NetworkId
                            && EntityManager.GetComponentData<NetworkId>(connection).Value == owner.NetworkId
                            && !tickInputs.ContainsKey(owner.ActorId) && inputs.TryGetValue(owner.ActorId, out var input))
                        {
                            accepted = input.TryEnqueue(request, combat.GetActor(owner.ActorId), combat.Tick);
                            if (accepted) rpcPlayers.Add(owner.ActorId);
                        }
                    }
                }
                if (accepted) { if (acceptedInputs < int.MaxValue) acceptedInputs++; }
                else if (rejectedInputs < int.MaxValue) rejectedInputs++;
            }
        }
    }
}
