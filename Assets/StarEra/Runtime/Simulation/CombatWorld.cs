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

        public void Step(CombatCommand command)
        {
            if (Tick == ulong.MaxValue) throw new InvalidOperationException("Simulation clock exhausted.");
            if (command.Tick != Tick + 1) throw new ArgumentOutOfRangeException(nameof(command.Tick));
            var actor = GetActor(command.ActorId);
            if (!math.all(math.isfinite(command.Move)) || !math.all(math.isfinite(command.Aim)))
                throw new ArgumentException("Movement and aim must be finite.", nameof(command));
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            if ((command.Buttons & ~valid) != 0) throw new ArgumentException("Unknown input buttons.", nameof(command));

            events.Clear();
            Tick++;
            actor.PreviousPosition = actor.Position;
            if (actor.Action != ActionKind.Dead)
            {
                float2 move = LimitMovement(command.Move);
                float speed = actor.Kind == ActorKind.Player ? 6 : actor.Kind == ActorKind.Enemy ? 2.5f : 2;
                actor.Position = math.clamp(actor.Position + move * (speed / 60f), new float2(1), new float2(127));
                if (math.any(command.Aim != 0)) actor.Forward = NormalizeDirection(command.Aim);
            }
            actors[command.ActorId - 1] = actor;
        }

        private static float2 LimitMovement(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum > 1) value /= maximum;
            float squared = math.lengthsq(value);
            return squared > 1 ? value * math.rsqrt(squared) : value;
        }

        internal static float2 NormalizeDirection(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum == 0) return new float2(0, 1);
            value /= maximum;
            return value * math.rsqrt(math.lengthsq(value));
        }
    }
}
