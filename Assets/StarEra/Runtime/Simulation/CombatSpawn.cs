using System;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public static class CombatSpawn
    {
        public static bool TryRetire(ref ActorState actor, uint generation)
        {
            if (actor.Id <= 0 || generation == 0 || actor.Generation != generation || actor.Retired) return false;
            actor.Retired = true;
            actor.Action = ActionKind.Idle;
            actor.BufferedAttack = false;
            actor.MotionDirection = float2.zero;
            return true;
        }

        public static bool CanReuse(in ActorState actor)
            => actor.Id > 0 && actor.Retired && actor.Generation > 0 && actor.Generation < uint.MaxValue;

        public static ActorState Reuse(in ActorState actor, ActorKind kind, float2 position)
        {
            if (!CanReuse(actor)) throw new InvalidOperationException("Actor slot cannot be reused.");
            var next = Create(actor.Id, kind, position);
            next.Generation = actor.Generation + 1;
            return next;
        }

        public static ActorState Create(int id, ActorKind kind, float2 position)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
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
            return new ActorState { Id = id, Generation = 1, Kind = kind, Health = health, MaxHealth = health,
                Position = position, PreviousPosition = position, SpawnPosition = position,
                Forward = new float2(0, 1), Action = ActionKind.Idle };
        }
    }
}
