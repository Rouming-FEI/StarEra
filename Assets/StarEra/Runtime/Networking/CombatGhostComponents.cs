using StarEra.Simulation;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct CombatGhostState : IComponentData
    {
        [GhostField(Quantization = 0)] public ActorState State;
        [GhostField] public ulong SimulationTick;
        [GhostField] public uint SnapshotNetworkTick;
        [GhostField] public ulong SessionId;
        [GhostField] public ulong OwnerEpoch;
        [GhostField] public ulong LastInputSequence;
        [GhostField] public ulong LastInputTick;
    }

    internal struct CombatGhostPrefab : IComponentData { public Entity Value; }

    public struct CombatServerStatus : IComponentData
    {
        public ulong Tick;
        public int ActivePlayers, AllocatedSlots, GhostCount;
        public int AcceptedInputs, RejectedInputs;
        public int SentEvents, AcknowledgedEvents, PendingEvents, EventDisconnects;
    }

    internal struct CombatPlayerConnection : ICleanupComponentData
    {
        public int ActorId, NetworkId;
        public uint Generation;
        public ulong Epoch;
    }
}
