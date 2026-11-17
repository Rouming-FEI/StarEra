using StarEra.Simulation;
using Unity.NetCode;
using Unity.Entities;

namespace StarEra.Networking
{
    public struct CombatEventDelivery
    {
        public ulong Sequence;
        public CombatEvent Event;

        public static bool Valid(CombatEvent value)
        {
            if (value.Tick == 0 || value.Target <= 0 || value.TargetGeneration == 0
                || value.Kind < CombatEventKind.ActionStarted || value.Kind > CombatEventKind.Respawned) return false;
            if (value.Kind == CombatEventKind.Respawned)
                return value.Source == 0 && value.SourceGeneration == 0 && value.Amount == 0;
            if (value.Source <= 0 || value.SourceGeneration == 0) return false;
            if (value.Kind == CombatEventKind.Hit) return value.Amount > 0;
            if (value.Amount != 0) return false;
            return value.Kind != CombatEventKind.ActionStarted
                || value.Source == value.Target && value.SourceGeneration == value.TargetGeneration;
        }
    }

    public struct CombatEventMessage : IRpcCommand
    {
        public ulong SessionId, Epoch;
        public CombatEventDelivery Delivery;
    }

    public struct CombatEventAck : IRpcCommand
    {
        public ulong SessionId, Epoch, Sequence;
    }

    public struct CombatEventClientStatus : IComponentData
    {
        public ulong LastSequence;
        public int Received, Duplicates, Pending, Hits, Deaths, Respawns;
    }
}
