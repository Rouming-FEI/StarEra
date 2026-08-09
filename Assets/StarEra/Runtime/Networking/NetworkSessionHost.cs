using System;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace StarEra.Networking
{
    public sealed class NetworkSessionHost : MonoBehaviour
    {
        public NetworkSession Session { get; private set; }
        public NetworkLaunchOptions Options { get; private set; }
        private Action<int> quit;
        private Stopwatch watch;
        private SessionStatus last;
        private bool originalBackground, terminal, disconnectRequested;
        private double joinedAt = -1;
        private int peakActive;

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
                if (state.RejectedTotal != 0) { Finish(false, "rejected", state); return; }
                if (watch.Elapsed.TotalSeconds >= Options.TimeoutSeconds) { Finish(false, "timeout", state); return; }
                if (Options.Role == NetworkRole.Server)
                {
                    if (state.JoinedTotal == 2 && state.LeftTotal == 2 && state.ActiveConnections == 0 && peakActive >= 2)
                        Finish(true, "two_clients_left", state);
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
                    Finish(true, "client_left", state);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                terminal = true;
                quit(2);
            }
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
