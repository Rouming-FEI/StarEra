using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class SessionClientHandshakeSystem : SystemBase
    {
        private EntityQuery configuration, status, connections, responses;

        protected override void OnCreate()
        {
            configuration = GetEntityQuery(typeof(SessionConfiguration));
            status = GetEntityQuery(typeof(SessionStatus));
            connections = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<NetworkId>(), ComponentType.ReadOnly<NetworkStreamConnection>() },
                None = new[] { ComponentType.ReadOnly<SessionJoinSent>(),
                    ComponentType.ReadOnly<SessionConnection>(), ComponentType.ReadOnly<NetworkStreamRequestDisconnect>() }
            });
            responses = GetEntityQuery(typeof(SessionJoinAccepted), typeof(ReceiveRpcCommandRequest));
            RequireForUpdate(configuration);
            RequireForUpdate(status);
        }

        protected override void OnUpdate()
        {
            var config = configuration.GetSingleton<SessionConfiguration>();
            var state = status.GetSingleton<SessionStatus>();
            using (var ready = connections.ToEntityArray(Allocator.Temp))
                foreach (var connection in ready)
                {
                    var request = EntityManager.CreateEntity(typeof(SessionJoinRequest), typeof(SendRpcCommandRequest));
                    EntityManager.SetComponentData(request, new SessionJoinRequest
                    {
                        Nonce = config.Nonce, ProtocolVersion = config.ProtocolVersion,
                        Presentation = config.Presentation, Script = config.Script, Resources = config.Resources
                    });
                    EntityManager.SetComponentData(request, new SendRpcCommandRequest { TargetConnection = connection });
                    EntityManager.AddComponentData(connection, new SessionJoinSent { Nonce = config.Nonce });
                }
            using var messages = responses.ToEntityArray(Allocator.Temp);
            int handled = 0;
            foreach (var message in messages)
            {
                var response = EntityManager.GetComponentData<SessionJoinAccepted>(message);
                var connection = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (++handled > 64 || !EntityManager.Exists(connection)
                    || !EntityManager.HasComponent<NetworkId>(connection)
                    || !EntityManager.HasComponent<SessionJoinSent>(connection)
                    || EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                    || EntityManager.HasComponent<SessionConnection>(connection)) continue;
                int id = EntityManager.GetComponentData<NetworkId>(connection).Value;
                if (response.Nonce != config.Nonce || response.NetworkId != id
                    || response.SessionId == 0 || response.ConnectionEpoch == 0)
                {
                    if (state.RejectedTotal < int.MaxValue) state.RejectedTotal++;
                    continue;
                }
                EntityManager.AddComponentData(connection, new SessionConnection
                {
                    Nonce = response.Nonce, NetworkId = id, ConnectionEpoch = response.ConnectionEpoch
                });
                EntityManager.AddComponent<NetworkStreamInGame>(connection);
                state.NetworkId = id;
                state.SessionId = response.SessionId;
                state.ConnectionEpoch = response.ConnectionEpoch;
                state.JoinedTotal++;
                state.ActiveConnections++;
            }
            EntityManager.SetComponentData(status.GetSingletonEntity(), state);
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial class SessionServerHandshakeSystem : SystemBase
    {
        private EntityQuery configuration, status, requests;

        protected override void OnCreate()
        {
            configuration = GetEntityQuery(typeof(SessionConfiguration));
            status = GetEntityQuery(typeof(SessionStatus));
            requests = GetEntityQuery(typeof(SessionJoinRequest), typeof(ReceiveRpcCommandRequest));
            RequireForUpdate(configuration);
            RequireForUpdate(status);
        }

        protected override void OnUpdate()
        {
            var config = configuration.GetSingleton<SessionConfiguration>();
            var state = status.GetSingleton<SessionStatus>();
            using var messages = requests.ToEntityArray(Allocator.Temp);
            int handled = 0;
            foreach (var message in messages)
            {
                var request = EntityManager.GetComponentData<SessionJoinRequest>(message);
                var connection = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (!EntityManager.Exists(connection) || !EntityManager.HasComponent<NetworkId>(connection)
                    || EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                    || EntityManager.HasComponent<SessionJoinRejected>(connection)) continue;
                if (request.ProtocolVersion != config.ProtocolVersion || request.Nonce == 0
                    || request.Presentation != config.Presentation || request.Script < config.MinimumScript
                    || request.Script < 0 || request.Resources != config.Resources)
                {
                    Reject(connection, ref state);
                    continue;
                }
                if (EntityManager.HasComponent<SessionConnection>(connection))
                {
                    // Reliable transport already retains the original acknowledgement.
                    if (EntityManager.GetComponentData<SessionConnection>(connection).Nonce != request.Nonce)
                        Reject(connection, ref state);
                    continue;
                }
                if (++handled > 64 || state.ActiveConnections >= 32 || state.ConnectionEpoch == ulong.MaxValue
                    || state.JoinedTotal == int.MaxValue)
                {
                    Reject(connection, ref state);
                    continue;
                }
                int id = EntityManager.GetComponentData<NetworkId>(connection).Value;
                ulong epoch = ++state.ConnectionEpoch;
                EntityManager.AddComponentData(connection, new SessionConnection
                {
                    Nonce = request.Nonce, NetworkId = id, ConnectionEpoch = epoch
                });
                EntityManager.AddComponent<NetworkStreamInGame>(connection);
                state.JoinedTotal++;
                state.ActiveConnections++;
                var acknowledgement = EntityManager.CreateEntity(typeof(SessionJoinAccepted), typeof(SendRpcCommandRequest));
                EntityManager.SetComponentData(acknowledgement, new SessionJoinAccepted
                {
                    Nonce = request.Nonce, NetworkId = id, SessionId = state.SessionId, ConnectionEpoch = epoch
                });
                EntityManager.SetComponentData(acknowledgement, new SendRpcCommandRequest { TargetConnection = connection });
            }
            EntityManager.SetComponentData(status.GetSingletonEntity(), state);
        }

        private void Reject(Entity connection, ref SessionStatus state)
        {
            if (state.RejectedTotal < int.MaxValue) state.RejectedTotal++;
            EntityManager.AddComponent<SessionJoinRejected>(connection);
            EntityManager.AddComponentData(connection, new NetworkStreamRequestDisconnect
            {
                Reason = NetworkStreamDisconnectReason.BadProtocolVersion
            });
        }
    }
}
