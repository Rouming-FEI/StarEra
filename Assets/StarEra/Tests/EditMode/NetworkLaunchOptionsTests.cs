using System;
using NUnit.Framework;
using StarEra.Networking;

namespace StarEra.Tests
{
    public class NetworkLaunchOptionsTests
    {
        [Test]
        public void DedicatedBuildDefaultsToServerWithoutAnExplicitRole()
        {
            var options = NetworkLaunchOptions.Parse(new[] { "server.exe", "-batchmode" }, dedicatedServer: true);
            Assert.That(options.Role, Is.EqualTo(NetworkRole.Server));
            Assert.That(options.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(options.Port, Is.EqualTo(7979));
            Assert.That(options.Smoke, Is.False);
            var smoke = NetworkLaunchOptions.Parse(new[] { "--port", "0", "--listen", "0.0.0.0",
                "--network-smoke", "--network-timeout", "60" }, dedicatedServer: true);
            Assert.That(smoke.Role, Is.EqualTo(NetworkRole.Server));
            Assert.That(smoke.Port, Is.Zero);
            Assert.That(smoke.Address, Is.EqualTo("0.0.0.0"));
            Assert.That(smoke.Smoke, Is.True);
            Assert.That(smoke.TimeoutSeconds, Is.EqualTo(60));
        }

        [Test]
        public void DedicatedBuildAllowsExplicitServerButRejectsClientAndOfflineModes()
        {
            Assert.That(NetworkLaunchOptions.Parse(new[] { "--server" }, dedicatedServer: true).Role,
                Is.EqualTo(NetworkRole.Server));
            foreach (var args in new[] { new[] { "--connect", "127.0.0.1" },
                new[] { "--benchmark" }, new[] { "--smoke" }, new[] { "--server", "--server" } })
                Assert.Throws<ArgumentException>(() => NetworkLaunchOptions.Parse(args, dedicatedServer: true));
        }

        [Test]
        public void NormalLaunchUsesOfflineDefaultsAndIgnoresUnityArguments()
        {
            foreach (var args in new[] { Array.Empty<string>(),
                new[] { "player.exe", "-batchmode", "-logFile", "log.txt", "--dots", "--unknown" },
                new[] { "--benchmark" }, new[] { "--smoke" } })
            {
                var options = NetworkLaunchOptions.Parse(args);
                Assert.That(options.Role, Is.EqualTo(NetworkRole.Offline));
                Assert.That(options.Address, Is.EqualTo("127.0.0.1"));
                Assert.That(options.Port, Is.EqualTo(7979));
                Assert.That(options.ProtocolVersion, Is.EqualTo(1));
                Assert.That(options.Smoke, Is.False);
                Assert.That(options.TimeoutSeconds, Is.EqualTo(30));
            }
        }

        [Test]
        public void RejectsNullInputAndNullArguments()
        {
            Assert.Throws<ArgumentNullException>(() => NetworkLaunchOptions.Parse(null));
            Reject(new[] { "--server", null });
        }

        [Test]
        public void ServerDefaultsToLoopbackAndAllowsDynamicWildcardListen()
        {
            var defaults = NetworkLaunchOptions.Parse(new[] { "--server" });
            Assert.That(defaults.Role, Is.EqualTo(NetworkRole.Server));
            Assert.That(defaults.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(defaults.Port, Is.EqualTo(7979));
            var options = NetworkLaunchOptions.Parse(new[] { "--port", "0", "--listen", "0.0.0.0", "--server" });
            Assert.That(options.Role, Is.EqualTo(NetworkRole.Server));
            Assert.That(options.Address, Is.EqualTo("0.0.0.0"));
            Assert.That(options.Port, Is.Zero);
        }

        [Test]
        public void ClientParsesLoopbackAndExplicitProtocolSmokeConfiguration()
        {
            var defaults = NetworkLaunchOptions.Parse(new[] { "--connect", "localhost" });
            Assert.That(defaults.Role, Is.EqualTo(NetworkRole.Client));
            Assert.That(defaults.Address, Is.EqualTo("127.0.0.1"));
            Assert.That(defaults.Port, Is.EqualTo(7979));
            var options = NetworkLaunchOptions.Parse(new[] { "--network-timeout", "45", "--port", "12000",
                "--protocol-version", "17", "--connect", "192.168.10.20", "--network-smoke" });
            Assert.That(options.Address, Is.EqualTo("192.168.10.20"));
            Assert.That(options.Port, Is.EqualTo(12000));
            Assert.That(options.ProtocolVersion, Is.EqualTo(17));
            Assert.That(options.Smoke, Is.True);
            Assert.That(options.TimeoutSeconds, Is.EqualTo(45));
        }

        [Test]
        public void ParsesNumericBoundaryValues()
        {
            foreach (string port in new[] { "1", "65535" })
                Assert.That(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", port }).Port,
                    Is.EqualTo(ushort.Parse(port)));
            foreach (string version in new[] { "1", "65535" })
                Assert.That(NetworkLaunchOptions.Parse(new[] { "--server", "--protocol-version", version }).ProtocolVersion,
                    Is.EqualTo(int.Parse(version)));
            foreach (string timeout in new[] { "5", "120" })
                Assert.That(NetworkLaunchOptions.Parse(new[] { "--server", "--network-smoke", "--network-timeout", timeout })
                    .TimeoutSeconds, Is.EqualTo(int.Parse(timeout)));
        }

        [Test]
        public void RejectsDuplicateKnownOptions()
        {
            foreach (string flag in new[] { "--server", "--network-smoke" })
                Reject(new[] { "--server", "--network-smoke", flag });
            foreach (string key in new[] { "--port", "--protocol-version", "--network-timeout" })
                Reject(new[] { "--server", "--network-smoke", key, "30", key, "30" });
            Reject(new[] { "--server", "--listen", "127.0.0.1", "--listen", "0.0.0.0" });
            Reject(new[] { "--connect", "127.0.0.1", "--connect", "localhost" });
            Reject(new[] { "--benchmark", "--benchmark" });
            Reject(new[] { "--smoke", "--smoke" });
        }

        [Test]
        public void RejectsMissingValuesAndMutuallyExclusiveRoles()
        {
            foreach (string key in new[] { "--connect", "--listen", "--port", "--protocol-version", "--network-timeout" })
            {
                Reject(new[] { "--server", key });
                Reject(new[] { key, "--server" });
                Reject(new[] { "--server", key, "" });
            }
            Reject(new[] { "--server", "--connect", "127.0.0.1" });
            Reject(new[] { "--connect", "127.0.0.1", "--server" });
        }

        [Test]
        public void RejectsOfflineNetworkConfiguration()
        {
            foreach (var args in new[] { new[] { "--listen", "127.0.0.1" }, new[] { "--port", "7979" },
                new[] { "--protocol-version", "1" }, new[] { "--network-smoke" },
                new[] { "--network-timeout", "30" } }) Reject(args);
        }

        [Test]
        public void RejectsOnlineLegacyModesAndTimeoutWithoutNetworkSmoke()
        {
            foreach (var role in new[] { new[] { "--server" }, new[] { "--connect", "127.0.0.1" } })
            {
                foreach (string flag in new[] { "--benchmark", "--smoke" })
                {
                    Reject(Append(role, flag));
                    Reject(Append(new[] { flag }, role));
                }
                Reject(Append(role, "--network-timeout", "30"));
            }
        }

        [Test]
        public void RejectsMalformedOrOutOfRangeNumbers()
        {
            foreach (string value in new[] { "-1", "+1", "65536", "999999999999", " 1", "1 ", "1.0", "one" })
                Reject(new[] { "--server", "--port", value });
            Reject(new[] { "--connect", "127.0.0.1", "--port", "0" });
            foreach (string value in new[] { "0", "65536", "-1", "+1", "1.0", " 1" })
                Reject(new[] { "--server", "--protocol-version", value });
            foreach (string value in new[] { "4", "121", "-1", "+5", "5.0", " 5" })
                Reject(new[] { "--server", "--network-smoke", "--network-timeout", value });
        }

        [Test]
        public void RejectsUnusableClientAddresses()
        {
            foreach (string address in new[] { "0.0.0.0", "255.255.255.255", "224.0.0.0", "239.255.255.255",
                "256.1.1.1", "127.1", "2130706433", "0x7f.0.0.1", "::1", "example.com", " 127.0.0.1", "127.0.0.1 " })
                Reject(new[] { "--connect", address });
        }

        [Test]
        public void CanonicalizesDecimalIpv4Addresses()
        {
            Assert.That(NetworkLaunchOptions.Parse(new[] { "--connect", "192.168.001.002" }).Address,
                Is.EqualTo("192.168.1.2"));
            Assert.That(NetworkLaunchOptions.Parse(new[] { "--server", "--listen", "010.020.030.040" }).Address,
                Is.EqualTo("10.20.30.40"));
            foreach (string address in new[] { "223.255.255.255", "240.0.0.1", "255.255.255.254" })
                Assert.That(NetworkLaunchOptions.Parse(new[] { "--connect", address }).Address, Is.EqualTo(address));
        }

        [Test]
        public void ListenAcceptsOnlyServerIpv4()
        {
            Reject(new[] { "--connect", "127.0.0.1", "--listen", "127.0.0.1" });
            foreach (string address in new[] { "localhost", "::", "256.1.1.1", "127.1", "1.2.3.4.5" })
                Reject(new[] { "--server", "--listen", address });
        }

        [Test]
        public void RejectsUnknownNetworkOptions()
        {
            foreach (string key in new[] { "--network-smkoe", "--network-timeout=30", "--network-future" })
            {
                Reject(new[] { key });
                Reject(new[] { "--server", key });
            }
        }

        [Test]
        public void ReturnedOptionsExposeOnlyGetters()
        {
            foreach (string name in new[] { "Role", "Address", "Port", "ProtocolVersion", "Smoke", "TimeoutSeconds" })
                Assert.That(typeof(NetworkLaunchOptions).GetProperty(name).GetSetMethod(true), Is.Null, name);
            Assert.That(typeof(NetworkLaunchOptions).IsSealed, Is.True);
        }

        private static void Reject(string[] args)
            => Assert.Throws<ArgumentException>(() => NetworkLaunchOptions.Parse(args), string.Join(" ", args));

        private static string[] Append(string[] prefix, params string[] suffix)
        {
            var args = new string[prefix.Length + suffix.Length];
            Array.Copy(prefix, args, prefix.Length);
            Array.Copy(suffix, 0, args, prefix.Length, suffix.Length);
            return args;
        }
    }
}
