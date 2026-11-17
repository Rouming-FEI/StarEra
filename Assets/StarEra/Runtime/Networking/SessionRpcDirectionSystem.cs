using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(SessionServerHandshakeSystem))]
    [UpdateBefore(typeof(SessionClientHandshakeSystem))]
    public partial class SessionRpcDirectionSystem : SystemBase
    {
        private EntityQuery configuration, status, joins, acknowledgements;

        protected override void OnCreate()
        {
            configuration = GetEntityQuery(typeof(SessionConfiguration));
            status = GetEntityQuery(typeof(SessionStatus));
            joins = GetEntityQuery(typeof(SessionJoinRequest), typeof(ReceiveRpcCommandRequest));
            acknowledgements = GetEntityQuery(typeof(SessionJoinAccepted), typeof(ReceiveRpcCommandRequest));
            RequireForUpdate(configuration);
            RequireForUpdate(status);
        }

        protected override void OnUpdate()
        {
            var role = configuration.GetSingleton<SessionConfiguration>().Role;
            var state = status.GetSingleton<SessionStatus>();
            var wrongDirection = role == NetworkRole.Server ? acknowledgements : joins;
            using var messages = wrongDirection.ToEntityArray(Allocator.Temp);
            foreach (var message in messages)
            {
                var connection = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (!EntityManager.Exists(connection) || !EntityManager.HasComponent<NetworkId>(connection)
                    || EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                    || EntityManager.HasComponent<SessionJoinRejected>(connection)) continue;
                EntityManager.AddComponent<SessionJoinRejected>(connection);
                EntityManager.AddComponentData(connection, new NetworkStreamRequestDisconnect
                {
                    Reason = NetworkStreamDisconnectReason.ProtocolError
                });
                if (state.RejectedTotal < int.MaxValue) state.RejectedTotal++;
            }
            EntityManager.SetComponentData(status.GetSingletonEntity(), state);
        }
    }
}
