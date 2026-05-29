using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public sealed class CombatWorld
    {
        private readonly List<ActorState> actors = new List<ActorState>();
        private readonly List<CombatEvent> events = new List<CombatEvent>();
        private readonly ReadOnlyCollection<ActorState> actorView;
        private readonly ReadOnlyCollection<CombatEvent> eventView;

        public ulong Tick { get; private set; }
        public IReadOnlyList<ActorState> Actors => actorView;
        public IReadOnlyList<CombatEvent> Events => eventView;

        public CombatWorld()
        {
            actorView = actors.AsReadOnly();
            eventView = events.AsReadOnly();
        }

        public int SpawnActor(ActorKind kind, float2 position)
        {
            int health;
            switch (kind)
            {
                case ActorKind.Player: health = 100; break;
                case ActorKind.Enemy: health = 60; break;
                case ActorKind.Elite: health = 240; break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
            if (!math.all(math.isfinite(position)) || math.any(position < 1) || math.any(position > 127))
                throw new ArgumentOutOfRangeException(nameof(position));
            int id = actors.Count + 1;
            actors.Add(new ActorState
            {
                Id = id, Generation = 1, Kind = kind, Health = health, MaxHealth = health,
                Position = position, PreviousPosition = position, SpawnPosition = position,
                Forward = new float2(0, 1), Action = ActionKind.Idle
            });
            return id;
        }

        public ActorState GetActor(int id)
        {
            if (id <= 0 || id > actors.Count) throw new ArgumentOutOfRangeException(nameof(id));
            return actors[id - 1];
        }
    }
}
