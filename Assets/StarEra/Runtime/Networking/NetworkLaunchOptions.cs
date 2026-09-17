using System;
using System.Collections.Generic;
using System.Globalization;

namespace StarEra.Networking
{
    public enum NetworkRole { Offline, Server, Client }

    public sealed class NetworkLaunchOptions
    {
        public NetworkRole Role { get; }
        public string Address { get; }
        public ushort Port { get; }
        public int ProtocolVersion { get; }
        public bool Smoke { get; }
        public int TimeoutSeconds { get; }

        private NetworkLaunchOptions(NetworkRole role, string address, ushort port,
            int protocolVersion, bool smoke, int timeoutSeconds)
        {
            Role = role;
            Address = address;
            Port = port;
            ProtocolVersion = protocolVersion;
            Smoke = smoke;
            TimeoutSeconds = timeoutSeconds;
        }

        public static NetworkLaunchOptions Parse(string[] args, bool dedicatedServer = false)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            foreach (string arg in args)
                if (arg == null) throw new ArgumentException("Null launch argument.", nameof(args));
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int index = 0; index < args.Length; index++)
            {
                string key = args[index];
                bool needsValue;
                switch (key)
                {
                    case "--server":
                    case "--network-smoke":
                    case "--benchmark":
                    case "--smoke":
                        needsValue = false;
                        break;
                    case "--connect":
                    case "--listen":
                    case "--port":
                    case "--protocol-version":
                    case "--network-timeout":
                        needsValue = true;
                        break;
                    default:
                        if (key.StartsWith("--network-", StringComparison.Ordinal))
                            throw new ArgumentException("Unknown network option: " + key, nameof(args));
                        continue;
                }
                if (values.ContainsKey(key))
                    throw new ArgumentException("Duplicate option: " + key, nameof(args));
                string value = string.Empty;
                if (needsValue)
                {
                    if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index])
                        || args[index].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException("Missing value: " + key, nameof(args));
                    value = args[index];
                }
                values.Add(key, value);
            }

            bool server = dedicatedServer || values.ContainsKey("--server");
            bool client = values.ContainsKey("--connect");
            if (server && client)
                throw new ArgumentException("--server and --connect are mutually exclusive.", nameof(args));
            NetworkRole role = server ? NetworkRole.Server : client ? NetworkRole.Client : NetworkRole.Offline;
            int legacyModes = (values.ContainsKey("--benchmark") ? 1 : 0) + (values.ContainsKey("--smoke") ? 1 : 0);
            if (role == NetworkRole.Offline && values.Count > legacyModes)
                throw new ArgumentException("Network configuration requires --server or --connect.", nameof(args));
            if (role != NetworkRole.Offline && legacyModes > 0)
                throw new ArgumentException("Online mode conflicts with --benchmark and --smoke.", nameof(args));
            if (values.ContainsKey("--listen") && !server)
                throw new ArgumentException("--listen requires --server.", nameof(args));
            bool smoke = values.ContainsKey("--network-smoke");
            if (values.ContainsKey("--network-timeout") && !smoke)
                throw new ArgumentException("--network-timeout requires --network-smoke.", nameof(args));

            string address = "127.0.0.1";
            if (client) address = ParseAddress(values["--connect"], true);
            else if (values.TryGetValue("--listen", out string listen)) address = ParseAddress(listen, false);
            int port = Number(values, "--port", 7979, server ? 0 : 1, 65535);
            int version = Number(values, "--protocol-version", 1, 1, 65535);
            int timeout = Number(values, "--network-timeout", 30, 5, 120);
            return new NetworkLaunchOptions(role, address, (ushort)port, version, smoke, timeout);
        }

        private static int Number(Dictionary<string, string> values, string key, int fallback, int minimum, int maximum)
        {
            if (!values.TryGetValue(key, out string value)) return fallback;
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                || number < minimum || number > maximum)
                throw new ArgumentException(key + " must be an integer from " + minimum + " to " + maximum + ".");
            return number;
        }

        private static string ParseAddress(string value, bool client)
        {
            if (client && string.Equals(value, "localhost", StringComparison.OrdinalIgnoreCase)) return "127.0.0.1";
            string[] parts = value.Split('.');
            if (parts.Length != 4) throw new ArgumentException("Expected an IPv4 address: " + value);
            var octets = new byte[4];
            for (int index = 0; index < parts.Length; index++)
                if (parts[index].Length == 0 || parts[index].Length > 3
                    || !byte.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out octets[index]))
                    throw new ArgumentException("Expected four decimal IPv4 octets: " + value);
            bool wildcard = octets[0] == 0 && octets[1] == 0 && octets[2] == 0 && octets[3] == 0;
            bool broadcast = octets[0] == 255 && octets[1] == 255 && octets[2] == 255 && octets[3] == 255;
            bool multicast = octets[0] >= 224 && octets[0] <= 239;
            if (client && (wildcard || broadcast || multicast))
                throw new ArgumentException("Client target must be a unicast IPv4 address: " + value);
            return string.Join(".", octets);
        }
    }
}
