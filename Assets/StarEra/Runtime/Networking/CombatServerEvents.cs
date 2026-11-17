using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public partial class CombatServerSystem
    {
        private readonly Dictionary<Entity, CombatEventOutbox> eventStreams = new Dictionary<Entity, CombatEventOutbox>();
        private readonly List<CombatEvent> capturedEvents = new List<CombatEvent>(512);
        internal IReadOnlyList<CombatEvent> CapturedEvents => capturedEvents;
        internal NetworkTick EventBatchTick { get; private set; }
        private bool eventsRouted = true;
        private int sentEvents, acknowledgedEvents, eventDisconnects;

        private void BeginEventBatch(NetworkTick tick)
        {
            // A missing routing stage must fail explicitly instead of overwriting reliable events.
            if (!eventsRouted && capturedEvents.Count != 0)
                foreach (var pair in eventStreams) DisconnectEventStream(pair.Key);
            capturedEvents.Clear(); eventsRouted = false; EventBatchTick = tick;
        }
        private void CaptureEvents()
        {
            foreach (var value in combat.Events)
            {
                if (capturedEvents.Count == 512)
                {
                    foreach (var pair in eventStreams) DisconnectEventStream(pair.Key);
                    return;
                }
                capturedEvents.Add(value);
            }
        }

        internal void RouteEvents()
        {
            if (combat == null) return;
            var aoi = World.GetExistingSystemManaged<CombatAoiSystem>();
            if (aoi == null || !EventBatchTick.IsValid || aoi.UpdatedNetworkTick != EventBatchTick) return;
            if (!eventsRouted)
            {
                foreach (var pair in eventStreams)
                {
                    if (!Connected(pair.Key)) continue;
                    foreach (var value in capturedEvents)
                        if (aoi.AllowsEvent(pair.Key, value) && !pair.Value.TryAppend(value))
                        { DisconnectEventStream(pair.Key); break; }
                }
                eventsRouted = true;
            }
            FlushEvents();
            var valueStatus = EntityManager.GetComponentData<CombatServerStatus>(status.GetSingletonEntity());
            valueStatus.SentEvents = sentEvents; valueStatus.AcknowledgedEvents = acknowledgedEvents;
            valueStatus.PendingEvents = PendingEventCount(); valueStatus.EventDisconnects = eventDisconnects;
            EntityManager.SetComponentData(status.GetSingletonEntity(), valueStatus);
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
