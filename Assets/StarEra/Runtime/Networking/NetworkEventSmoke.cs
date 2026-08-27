using UnityEngine;

namespace StarEra.Networking
{
    public sealed partial class NetworkSessionHost
    {
        private bool eventsProved;

        private void CaptureSmokeEvents(SessionStatus status)
        {
            var manager = Session.World.EntityManager;
            if (Options.Role == NetworkRole.Server)
            {
                using var query = manager.CreateEntityQuery(typeof(CombatServerStatus));
                var state = query.GetSingleton<CombatServerStatus>();
                if (state.ActivePlayers != 2 || state.AcknowledgedEvents < 4 || state.PendingEvents != 0
                    || state.EventDisconnects != 0) return;
                eventsProved = true;
                Debug.Log($"[StarEra.Network] EVENTS passed=True role=Server received={state.AcknowledgedEvents} pending=0 last={state.SentEvents} session={status.SessionId} epoch=0");
                return;
            }
            using var clientQuery = manager.CreateEntityQuery(typeof(CombatEventClientStatus));
            var received = clientQuery.GetSingleton<CombatEventClientStatus>();
            if (received.Received < 2 || received.Pending != 0 || received.LastSequence == 0) return;
            eventsProved = true;
            Debug.Log($"[StarEra.Network] EVENTS passed=True role=Client received={received.Received} pending=0 last={received.LastSequence} session={status.SessionId} epoch={status.ConnectionEpoch}");
        }
    }
}
