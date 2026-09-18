using System;
using StarEra.Simulation;
using Unity.Collections;
using Unity.NetCode;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace StarEra.Networking
{
    public sealed partial class NetworkSessionHost : MonoBehaviour
    {
        public NetworkSession Session { get; private set; }
        public NetworkLaunchOptions Options { get; private set; }
        private Action<int> quit;
        private Stopwatch watch;
        private SessionStatus last;
        private bool originalBackground, terminal, disconnectRequested;
        private double joinedAt = -1;
        private int peakActive;
        private bool combatProved;
        private ulong firstCombatTick;

        internal void Initialize(NetworkSession session, NetworkLaunchOptions options, Action<int> exit, bool background)
        {
            Session = session;
            Options = options;
            quit = exit;
            originalBackground = background;
            watch = Stopwatch.StartNew();
#if ENABLE_IL2CPP
            const string backend = "IL2CPP";
#else
            const string backend = "Mono";
#endif
#if UNITY_SERVER
            const bool dedicated = true;
#else
            const bool dedicated = false;
#endif
            string world = session.World.IsServer() ? "Server" : session.World.IsClient() ? "Client" : "Other";
            Debug.Log($"[StarEra.Network] BUILD dedicated={dedicated} world={world} graphics={SystemInfo.graphicsDeviceType}");
            int port = options.Role == NetworkRole.Server ? session.BoundPort : options.Port;
            Debug.Log($"[StarEra.Network] READY role={options.Role} port={port} transport=UDP backend={backend} guid={Application.buildGUID} protocol={options.ProtocolVersion} session={session.Status.SessionId}");
        }

        private void Update()
        {
            if (Session == null || terminal) return;
            try
            {
                var state = Session.Status;
                peakActive = Math.Max(peakActive, state.ActiveConnections);
                if (state.JoinedTotal != last.JoinedTotal || state.LeftTotal != last.LeftTotal
                    || state.RejectedTotal != last.RejectedTotal || state.ActiveConnections != last.ActiveConnections)
                {
                    Debug.Log($"[StarEra.Network] STATE role={Options.Role} joined={state.JoinedTotal} active={state.ActiveConnections} left={state.LeftTotal} rejected={state.RejectedTotal} networkId={state.NetworkId} session={state.SessionId} epoch={state.ConnectionEpoch}");
                    last = state;
                }
                if (!Options.Smoke) return;
                if (!combatProved) CaptureCombatProof(state);
                if (combatProved && !inputProved) DriveSmokeInput(state);
                if (inputProved && !eventsProved) CaptureSmokeEvents(state);
                if (combatProved && !smoothingProved && Options.Role == NetworkRole.Client) CaptureSmokeSmoothing(state);
                if (inputProved && !predictionProved && Options.Role == NetworkRole.Client) CaptureSmokePrediction(state);
                if (state.RejectedTotal != 0) { Finish(false, "rejected", state); return; }
                if (watch.Elapsed.TotalSeconds >= Options.TimeoutSeconds) { Finish(false, "timeout", state); return; }
                if (Options.Role == NetworkRole.Server)
                {
                    if (state.JoinedTotal == 2 && state.LeftTotal == 2 && state.ActiveConnections == 0 && peakActive >= 2)
                        Finish(combatProved && inputProved && eventsProved,
                            combatProved && inputProved && eventsProved ? "two_clients_left" : "missing_combat_events", state);
                    return;
                }
                if (state.JoinedTotal == 1 && joinedAt < 0) joinedAt = watch.Elapsed.TotalSeconds;
                if (joinedAt < 0) return;
                if (!disconnectRequested && state.ActiveConnections == 0)
                {
                    Finish(false, "remote_disconnect", state);
                    return;
                }
                if (!disconnectRequested && watch.Elapsed.TotalSeconds - joinedAt >= Math.Max(1, Options.TimeoutSeconds / 3d))
                {
                    Session.RequestDisconnect();
                    disconnectRequested = true;
                }
                if (disconnectRequested && state.LeftTotal == 1 && state.ActiveConnections == 0)
                    Finish(combatProved && inputProved && eventsProved && smoothingProved && predictionProved,
                        combatProved && inputProved && eventsProved && smoothingProved && predictionProved ? "client_left" : "missing_combat_evidence", state);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                terminal = true;
                quit(2);
            }
        }

        private void CaptureCombatProof(SessionStatus state)
        {
            var manager = Session.World.EntityManager;
            ulong tick = 0;
            int actorId = 0;
            uint generation = 0;
            if (Options.Role == NetworkRole.Server)
            {
                using var query = manager.CreateEntityQuery(typeof(CombatServerStatus));
                if (query.IsEmptyIgnoreFilter) return;
                var combat = query.GetSingleton<CombatServerStatus>();
                if (combat.ActivePlayers != 2 || combat.GhostCount != 11) return;
                tick = combat.Tick;
            }
            else
            {
                if (state.ActiveConnections != 1) return;
                using var query = manager.CreateEntityQuery(typeof(CombatGhostState), typeof(GhostOwner));
                using var actors = query.ToComponentDataArray<CombatGhostState>(Allocator.Temp);
                using var owners = query.ToComponentDataArray<GhostOwner>(Allocator.Temp);
                if (actors.Length != 11) return;
                tick = ulong.MaxValue;
                int enemies = 0, local = 0;
                for (int index = 0; index < actors.Length; index++)
                {
                    var actor = actors[index];
                    if (actor.SessionId != state.SessionId || actor.State.Id <= 0 || actor.State.Retired
                        || actor.State.Generation == 0 || actor.SimulationTick == 0) return;
                    tick = Math.Min(tick, actor.SimulationTick);
                    if (actor.State.Kind != ActorKind.Player) enemies++;
                    if (owners[index].NetworkId != state.NetworkId) continue;
                    if (actor.State.Kind != ActorKind.Player || actor.OwnerEpoch != state.ConnectionEpoch) return;
                    local++;
                    actorId = actor.State.Id;
                    generation = actor.State.Generation;
                }
                if (enemies != 9 || local != 1) return;
            }
            if (firstCombatTick == 0) firstCombatTick = tick;
            if (tick <= firstCombatTick || tick - firstCombatTick < 10) return;
            combatProved = true;
            ulong epoch = Options.Role == NetworkRole.Server ? 0 : state.ConnectionEpoch;
            Debug.Log($"[StarEra.Network] COMBAT passed=True role={Options.Role} actors=11 tick={tick} actorId={actorId} generation={generation} session={state.SessionId} epoch={epoch}");
        }

        private void Finish(bool passed, string reason, SessionStatus state)
        {
            terminal = true;
            Debug.Log($"[StarEra.Network] SMOKE passed={passed} role={Options.Role} reason={reason} joined={state.JoinedTotal} left={state.LeftTotal} active={state.ActiveConnections} peak={peakActive} rejected={state.RejectedTotal} networkId={state.NetworkId} session={state.SessionId} epoch={state.ConnectionEpoch}");
            quit(passed ? 0 : 2);
        }

        private void OnDestroy()
        {
            Session?.Dispose();
            NetworkEntry.Released(this, originalBackground);
        }
    }
}
