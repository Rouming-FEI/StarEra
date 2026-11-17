using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(CombatAoiSystem))]
    [UpdateBefore(typeof(GhostSendSystem))]
    public partial class CombatEventRoutingSystem : SystemBase
    {
        protected override void OnUpdate()
            => World.GetExistingSystemManaged<CombatServerSystem>()?.RouteEvents();
    }
}
