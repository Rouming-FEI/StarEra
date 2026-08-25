using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public partial class CombatServerSystem
    {
        private readonly Dictionary<Entity, CombatEventOutbox> eventStreams = new Dictionary<Entity, CombatEventOutbox>();
        private int sentEvents, acknowledgedEvents, eventDisconnects;

        private void CaptureEvents()
        {
            foreach (var pair in eventStreams)
            {
                if (!Connected(pair.Key)) continue;
                foreach (var value in combat.Events)
                    if (!pair.Value.TryAppend(value)) { DisconnectEventStream(pair.Key); break; }
            }
        }

        private void ReceiveEventAcks()
        {
            ConsumeWrongEventMessages();
            using var query = EntityManager.CreateEntityQuery(typeof(CombatEventAck), typeof(ReceiveRpcCommandRequest));
            using var messages = query.ToEntityArray(Allocator.Temp);
            ulong sessionId = sessions.GetSingleton<SessionStatus>().SessionId;
            foreach (var message in messages)
            {
                var ack = EntityManager.GetComponentData<CombatEventAck>(message);
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                if (!EntityManager.Exists(source) || !Connected(source) || !eventStreams.TryGetValue(source, out var stream)) continue;
                var owner = EntityManager.GetComponentData<CombatPlayerConnection>(source);
                ulong before = stream.LastAcknowledged;
                if (ack.SessionId != sessionId || ack.Epoch != owner.Epoch || !stream.Acknowledge(ack.Sequence))
                { DisconnectEventStream(source); continue; }
                ulong count = stream.LastAcknowledged - before;
                acknowledgedEvents = count > (ulong)(int.MaxValue - acknowledgedEvents)
                    ? int.MaxValue : acknowledgedEvents + (int)count;
            }
        }

        private void FlushEvents()
        {
            ulong sessionId = sessions.GetSingleton<SessionStatus>().SessionId;
            foreach (var pair in eventStreams)
            {
                var source = pair.Key;
                if (!Connected(source)) continue;
                if (pair.Value.IsTimedOut(combat.Tick)) { DisconnectEventStream(source); continue; }
                ulong epoch = EntityManager.GetComponentData<CombatPlayerConnection>(source).Epoch;
                while (pair.Value.TrySend(out var value))
                {
                    var message = EntityManager.CreateEntity(typeof(CombatEventMessage), typeof(SendRpcCommandRequest));
                    EntityManager.SetComponentData(message, new CombatEventMessage { SessionId = sessionId, Epoch = epoch, Delivery = value });
                    EntityManager.SetComponentData(message, new SendRpcCommandRequest { TargetConnection = source });
                    if (sentEvents < int.MaxValue) sentEvents++;
                }
            }
        }

        private void ConsumeWrongEventMessages()
        {
            using var query = EntityManager.CreateEntityQuery(typeof(CombatEventMessage), typeof(ReceiveRpcCommandRequest));
            using var messages = query.ToEntityArray(Allocator.Temp);
            foreach (var message in messages)
            {
                var source = EntityManager.GetComponentData<ReceiveRpcCommandRequest>(message).SourceConnection;
                EntityManager.DestroyEntity(message);
                DisconnectEventStream(source);
            }
        }

        private void DisconnectEventStream(Entity source)
        {
            if (!EntityManager.Exists(source) || !EntityManager.HasComponent<NetworkStreamConnection>(source)
                || EntityManager.HasComponent<NetworkStreamRequestDisconnect>(source)) return;
            EntityManager.AddComponentData(source, new NetworkStreamRequestDisconnect { Reason = NetworkStreamDisconnectReason.ProtocolError });
            if (eventDisconnects < int.MaxValue) eventDisconnects++;
        }

        private int PendingEventCount()
        {
            int count = 0;
            foreach (var pair in eventStreams) count += pair.Value.Count;
            return count;
        }
    }
}
