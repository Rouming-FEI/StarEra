using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public interface ICombatWorld
    {
        ulong Tick { get; }
        IReadOnlyList<ActorState> Actors { get; }
        IReadOnlyList<CombatEvent> Events { get; }
        int SpawnActor(ActorKind kind, float2 position);
        ActorState GetActor(int id);
        void Step(CombatCommand command);
        void Step(ulong tick, IReadOnlyList<CombatCommand> commands);
    }
}
