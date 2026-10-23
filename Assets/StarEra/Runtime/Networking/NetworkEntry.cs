using System;
using UnityEngine;

namespace StarEra.Networking
{
    public static class NetworkEntry
    {
        public static NetworkSessionHost Current { get; private set; }
        public static bool IsOnline => Current != null;
        public static NetworkRole Role => Current == null ? NetworkRole.Offline : Current.Options.Role;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Current = null;

        public static NetworkSessionHost Start(NetworkLaunchOptions options, Action<int> quit, SessionCompatibility compatibility = null)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (quit == null) throw new ArgumentNullException(nameof(quit));
            if (options.Role == NetworkRole.Offline) throw new ArgumentException("Online role required.", nameof(options));
            if (Current != null) throw new InvalidOperationException("An online session is already running.");
            bool background = Application.runInBackground;
            Application.runInBackground = true;
            NetworkSession session = null;
            GameObject owner = null;
            try
            {
                session = NetworkSession.Start(options, compatibility);
                owner = new GameObject("StarEra Network Session");
                UnityEngine.Object.DontDestroyOnLoad(owner);
                var host = owner.AddComponent<NetworkSessionHost>();
                host.Initialize(session, options, quit, background);
                Current = host;
                return host;
            }
            catch
            {
                if (owner != null) UnityEngine.Object.Destroy(owner);
                session?.Dispose();
                Application.runInBackground = background;
                throw;
            }
        }

        internal static void Released(NetworkSessionHost host, bool background)
        {
            if (Current != host) return;
            Current = null;
            Application.runInBackground = background;
        }
    }
}
