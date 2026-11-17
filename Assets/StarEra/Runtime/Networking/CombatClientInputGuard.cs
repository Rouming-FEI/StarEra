using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class CombatClientInputGuard : SystemBase
    {
        protected override void OnUpdate()
        {
            using var query = EntityManager.CreateEntityQuery(typeof(CombatInputRequest), typeof(ReceiveRpcCommandRequest));
            using var messages = query.ToEntityArray(Allocator.Temp);
            foreach (var message in messages)
            {
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (!EntityManager.Exists(source) || !EntityManager.HasComponent<NetworkStreamConnection>(source)
                    || EntityManager.HasComponent<NetworkStreamRequestDisconnect>(source)) continue;
                EntityManager.AddComponentData(source, new NetworkStreamRequestDisconnect
                {
                    Reason = NetworkStreamDisconnectReason.ProtocolError
                });
            }
        }
    }
}
