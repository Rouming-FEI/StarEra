using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public interface ICombatWorld
    {
        ulong Tick { get; }
        // Stable allocated slots, including retired lives; IDs are never compacted.
        IReadOnlyList<ActorState> Actors { get; }
        IReadOnlyList<CombatEvent> Events { get; }
        int SpawnActor(ActorKind kind, float2 position);
        // Returns false for a stale generation or an already retired life.
        bool RetireActor(int id, uint generation);
        ActorState GetActor(int id);
        void Step(CombatCommand command);
        void Step(ulong tick, IReadOnlyList<CombatCommand> commands);
    }
}
