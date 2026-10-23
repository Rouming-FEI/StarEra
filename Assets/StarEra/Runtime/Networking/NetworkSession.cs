using System;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.Networking.Transport;

namespace StarEra.Networking
{
    public sealed class NetworkSession : IDisposable
    {
        private readonly World previousDefault;
        private bool disposed;
        internal ulong InputSequence;
        public World World { get; }
        public ushort BoundPort { get; }
        public SessionStatus Status
        {
            get
            {
                CheckAlive();
                using var query = World.EntityManager.CreateEntityQuery(typeof(SessionStatus));
                return query.GetSingleton<SessionStatus>();
            }
        }

        private NetworkSession(World world, World previous, ushort port)
        {
            World = world;
            previousDefault = previous;
            BoundPort = port;
        }

        public static NetworkSession Start(NetworkLaunchOptions options, SessionCompatibility compatibility = null)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (options.Role == NetworkRole.Offline) throw new ArgumentException("A network role is required.", nameof(options));
            compatibility = compatibility ?? SessionCompatibility.ControlledBuiltin;
            var previous = World.DefaultGameObjectInjectionWorld;
            var constructor = NetworkStreamReceiveSystem.DriverConstructor;
            ushort autoPort = ClientServerBootstrap.AutoConnectPort;
            string name = "StarEra " + options.Role + " " + Guid.NewGuid().ToString("N");
            World owned = null;
            try
            {
                ClientServerBootstrap.AutoConnectPort = 0;
                NetworkStreamReceiveSystem.DriverConstructor = new UdpDrivers();
                owned = options.Role == NetworkRole.Server
                    ? ClientServerBootstrap.CreateServerWorld(name) : ClientServerBootstrap.CreateClientWorld(name);
                CombatGhostFactory.Initialize(owned);
                var manager = owned.EntityManager;
                var config = manager.CreateEntity(typeof(SessionConfiguration), typeof(SessionStatus));
                uint nonce = unchecked((uint)Guid.NewGuid().GetHashCode());
                manager.SetComponentData(config, new SessionConfiguration
                {
                    Role = options.Role, ProtocolVersion = options.ProtocolVersion, Nonce = nonce == 0 ? 1u : nonce,
                    Presentation = compatibility.Presentation, Script = compatibility.Script,
                    MinimumScript = compatibility.MinimumScript, Resources = new FixedString128Bytes(compatibility.Resources)
                });
                ulong sessionId = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
                manager.SetComponentData(config, new SessionStatus
                {
                    SessionId = options.Role == NetworkRole.Server ? (sessionId == 0 ? 1ul : sessionId) : 0
                });
                using var query = manager.CreateEntityQuery(typeof(NetworkStreamDriver));
                var driver = query.GetSingleton<NetworkStreamDriver>();
                var endpoint = NetworkEndpoint.Parse(options.Address, options.Port, NetworkFamily.Ipv4);
                ushort bound = 0;
                if (options.Role == NetworkRole.Server)
                {
                    if (!driver.Listen(endpoint)) throw new InvalidOperationException("UDP listen failed: " + endpoint);
                    bound = driver.GetLocalEndPoint().Port;
                }
                else if (driver.Connect(manager, endpoint) == Entity.Null)
                    throw new InvalidOperationException("UDP connect could not start: " + endpoint);
                manager.SetComponentData(query.GetSingletonEntity(), driver);
                return new NetworkSession(owned, previous, bound);
            }
            catch
            {
                if (owned == null)
                    foreach (var candidate in World.All)
                        if (candidate.Name == name) { owned = candidate; break; }
                Release(owned, previous);
                throw;
            }
            finally
            {
                ClientServerBootstrap.AutoConnectPort = autoPort;
                NetworkStreamReceiveSystem.DriverConstructor = constructor;
            }
        }

        public void RequestDisconnect()
        {
            CheckAlive();
            var manager = World.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(NetworkStreamConnection));
            using var connections = query.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
                if (!manager.HasComponent<NetworkStreamRequestDisconnect>(connection))
                    manager.AddComponentData(connection, new NetworkStreamRequestDisconnect
                    {
                        Reason = NetworkStreamDisconnectReason.ConnectionClose
                    });
        }

        private void CheckAlive()
        {
            if (disposed || !World.IsCreated) throw new ObjectDisposedException(nameof(NetworkSession));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Release(World, previousDefault);
        }

        private static void Release(World world, World previous)
        {
            if (world == null) return;
            if (World.DefaultGameObjectInjectionWorld == world)
                World.DefaultGameObjectInjectionWorld = previous != null && previous.IsCreated ? previous : null;
            if (!world.IsCreated) return;
            ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(world);
            world.Dispose();
        }

        private sealed class UdpDrivers : INetworkStreamDriverConstructor
        {
            public void CreateClientDriver(World world, ref NetworkDriverStore store, NetDebug debug)
            {
                using var settings = DefaultDriverBuilder.GetNetworkClientSettings();
                DefaultDriverBuilder.RegisterClientUdpDriver(world, ref store, debug, settings);
            }

            public void CreateServerDriver(World world, ref NetworkDriverStore store, NetDebug debug)
            {
                using var settings = DefaultDriverBuilder.GetNetworkServerSettings();
                DefaultDriverBuilder.RegisterServerUdpDriver(world, ref store, debug, settings);
            }
        }
    }
}
