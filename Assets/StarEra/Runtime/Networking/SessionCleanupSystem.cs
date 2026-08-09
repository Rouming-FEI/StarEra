using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation | WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(SessionServerHandshakeSystem))]
    [UpdateAfter(typeof(SessionClientHandshakeSystem))]
    public partial class SessionCleanupSystem : SystemBase
    {
        private EntityQuery status, departed;

        protected override void OnCreate()
        {
            status = GetEntityQuery(typeof(SessionStatus));
            departed = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<SessionConnection>() },
                None = new[] { ComponentType.ReadOnly<NetworkId>() }
            });
            RequireForUpdate(status);
        }

        protected override void OnUpdate()
        {
            var state = status.GetSingleton<SessionStatus>();
            using var connections = departed.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
            {
                if (state.ActiveConnections > 0) state.ActiveConnections--;
                if (state.LeftTotal < int.MaxValue) state.LeftTotal++;
                EntityManager.RemoveComponent<SessionConnection>(connection);
            }
            EntityManager.SetComponentData(status.GetSingletonEntity(), state);
        }
    }
}
