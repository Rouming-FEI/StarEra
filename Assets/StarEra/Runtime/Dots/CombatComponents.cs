using StarEra.Simulation;
using Unity.Entities;

namespace StarEra.Dots
{
    public struct ActorComponent : IComponentData
    {
        public ActorState State;
        public EnemyState Brain;
    }

    public struct CommandSlot
    {
        public CombatCommand Value;
        public byte Present;
    }
}
