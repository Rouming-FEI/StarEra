using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(SessionClientHandshakeSystem))]
    public partial class CombatEventClientSystem : SystemBase
    {
        private EntityQuery sessions, messages, acknowledgements;
        private Entity statusEntity;
        private CombatEventInbox inbox;
        private ulong sessionId, epoch;

        protected override void OnCreate()
        {
            sessions = GetEntityQuery(typeof(SessionStatus));
            messages = GetEntityQuery(typeof(CombatEventMessage), typeof(ReceiveRpcCommandRequest));
            acknowledgements = GetEntityQuery(typeof(CombatEventAck), typeof(ReceiveRpcCommandRequest));
            statusEntity = EntityManager.CreateEntity(typeof(CombatEventClientStatus));
            RequireForUpdate(sessions);
        }

        protected override void OnUpdate()
        {
            var session = sessions.GetSingleton<SessionStatus>();
            var status = EntityManager.GetComponentData<CombatEventClientStatus>(statusEntity);
            if (session.ActiveConnections == 0) { inbox = null; status.Pending = 0; }
            else if (inbox == null || session.SessionId != sessionId || session.ConnectionEpoch != epoch)
            {
                sessionId = session.SessionId;
                epoch = session.ConnectionEpoch;
                inbox = new CombatEventInbox(sessionId, epoch);
                status = default;
            }
            using (var wrong = acknowledgements.ToEntityArray(Allocator.Temp))
                foreach (var message in wrong)
                {
                    var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                    EntityManager.DestroyEntity(message);
                    Disconnect(source);
                }
            Entity acceptedSource = Entity.Null;
            using var incoming = messages.ToEntityArray(Allocator.Temp);
            foreach (var message in incoming)
            {
                var value = EntityManager.GetComponentData<CombatEventMessage>(message);
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (inbox == null || !CurrentConnection(source, session)) { Disconnect(source); continue; }
                ulong before = inbox.LastSequence;
                if (!inbox.TryReceive(value.SessionId, value.Epoch, value.Delivery)) { Disconnect(source); continue; }
                acceptedSource = source;
                if (before == inbox.LastSequence) { if (status.Duplicates < int.MaxValue) status.Duplicates++; continue; }
                if (status.Received < int.MaxValue) status.Received++;
                if (value.Delivery.Event.Kind == Simulation.CombatEventKind.Hit && status.Hits < int.MaxValue) status.Hits++;
                if (value.Delivery.Event.Kind == Simulation.CombatEventKind.Died && status.Deaths < int.MaxValue) status.Deaths++;
                if (value.Delivery.Event.Kind == Simulation.CombatEventKind.Respawned && status.Respawns < int.MaxValue) status.Respawns++;
            }
            if (acceptedSource != Entity.Null && CurrentConnection(acceptedSource, session))
            {
                var ack = EntityManager.CreateEntity(typeof(CombatEventAck), typeof(SendRpcCommandRequest));
                EntityManager.SetComponentData(ack, new CombatEventAck { SessionId = sessionId, Epoch = epoch, Sequence = inbox.LastSequence });
                EntityManager.SetComponentData(ack, new SendRpcCommandRequest { TargetConnection = acceptedSource });
            }
            status.LastSequence = inbox?.LastSequence ?? 0;
            status.Pending = inbox?.Count ?? 0;
            EntityManager.SetComponentData(statusEntity, status);
        }

        public bool Drain(List<CombatEventDelivery> destination)
        {
            destination.Clear();
            if (inbox == null || sessions.IsEmptyIgnoreFilter || sessions.GetSingleton<SessionStatus>().ActiveConnections != 1) return false;
            inbox.Drain(destination);
            var status = EntityManager.GetComponentData<CombatEventClientStatus>(statusEntity);
            status.Pending = inbox.Count;
            EntityManager.SetComponentData(statusEntity, status);
            return true;
        }

        private bool CurrentConnection(Entity source, SessionStatus status)
            => EntityManager.Exists(source) && EntityManager.HasComponent<SessionConnection>(source)
                && EntityManager.HasComponent<NetworkId>(source) && EntityManager.HasComponent<NetworkStreamInGame>(source)
                && !EntityManager.HasComponent<NetworkStreamRequestDisconnect>(source)
                && EntityManager.GetComponentData<NetworkId>(source).Value == status.NetworkId
                && EntityManager.GetComponentData<SessionConnection>(source).ConnectionEpoch == status.ConnectionEpoch;

        private void Disconnect(Entity source)
        {
            if (EntityManager.Exists(source) && EntityManager.HasComponent<NetworkStreamConnection>(source)
                && !EntityManager.HasComponent<NetworkStreamRequestDisconnect>(source))
                EntityManager.AddComponentData(source, new NetworkStreamRequestDisconnect { Reason = NetworkStreamDisconnectReason.ProtocolError });
        }
    }
}
