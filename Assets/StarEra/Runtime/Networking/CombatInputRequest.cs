using StarEra.Simulation;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct CombatInputRequest : IRpcCommand
    {
        public ulong SessionId, Epoch, Sequence, ObservedTick;
        public int ActorId;
        public uint Generation;
        public float2 Move, Aim;
        public CommandButtons Buttons;
    }
}
