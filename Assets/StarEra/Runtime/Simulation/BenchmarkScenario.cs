using System;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    // layoutVersion=1: 32 players in eight columns and four rows, enemies on group rings.
    public static class BenchmarkScenario
    {
        public static void ValidateCount(int actorCount)
        {
            if (actorCount != 200 && actorCount != 500)
                throw new ArgumentOutOfRangeException(nameof(actorCount));
        }

        public static ActorKind KindAt(int actorCount, int index)
        {
            ValidateIndex(actorCount, index);
            int elites = actorCount == 200 ? 8 : 20;
            return index < 32 ? ActorKind.Player
                : index >= actorCount - elites ? ActorKind.Elite : ActorKind.Enemy;
        }

        public static float2 PositionAt(int actorCount, int index)
        {
            ValidateIndex(actorCount, index);
            int ordinal = index - 32;
            int group = index < 32 ? index : ordinal % 32;
            var centre = new float2(15 + 14 * (group % 8), 22 + 28 * (group / 8));
            if (index < 32) return centre;
            int members = (actorCount - 32 + 31 - group) / 32;
            int slot = ordinal / 32;
            float radius = 4.5f + 1.5f * slot / (members - 1);
            float angle = 2 * math.PI * (slot / (float)members + group / 32f);
            return centre + radius * new float2(math.cos(angle), math.sin(angle));
        }

        public static void Spawn(ICombatWorld world, int actorCount)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));
            ValidateCount(actorCount);
            if (world.Actors.Count != 0)
                throw new InvalidOperationException("Benchmark requires an empty world.");
            for (int index = 0; index < actorCount; index++)
                world.SpawnActor(KindAt(actorCount, index), PositionAt(actorCount, index));
        }

        public static void FillCommands(uint seed, ulong tick, CombatCommand[] destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (destination.Length != 32)
                throw new ArgumentException("Benchmark requires exactly 32 command slots.", nameof(destination));
            if (tick == 0) throw new ArgumentOutOfRangeException(nameof(tick));
            for (int player = 0; player < 32; player++)
            {
                // Reduce before adding the per-player offset, preserving the full ulong tick domain.
                ulong phase = (tick % 240 + (ulong)player * 7) % 240;
                var action = phase == 1 || phase == 16 || phase == 36 ? CommandButtons.Attack
                    : phase == 90 ? CommandButtons.Dodge : phase == 150 ? CommandButtons.Dash
                    : phase == 200 ? CommandButtons.Slash : CommandButtons.None;
                destination[player] = new CombatCommand { ActorId = player + 1, Tick = tick,
                    Buttons = CommandButtons.Respawn | action,
                    Move = Direction(seed, tick, player + 1, 0x68E31DA4u),
                    Aim = Direction(seed, tick, player + 1, 0xB5297A4Du) };
            }
        }

        private static void ValidateIndex(int actorCount, int index)
        {
            ValidateCount(actorCount);
            if (index < 0 || index >= actorCount) throw new ArgumentOutOfRangeException(nameof(index));
        }

        // Stateless direction hash version 1; separate streams prevent coupled move/aim draws.
        private static float2 Direction(uint seed, ulong tick, int actorId, uint stream)
        {
            uint hash;
            unchecked
            {
                hash = seed ^ (uint)tick * 0x9E3779B9u ^ (uint)(tick >> 32) * 0x85EBCA6Bu
                    ^ (uint)actorId * 0xC2B2AE35u ^ stream;
                hash ^= hash >> 16;
                hash *= 0x7FEB352Du;
                hash ^= hash >> 15;
                hash *= 0x846CA68Bu;
                hash ^= hash >> 16;
            }
            const float diagonal = 0.7071067811865475f;
            switch (hash & 7)
            {
                case 0: return new float2(1, 0);
                case 1: return new float2(diagonal, diagonal);
                case 2: return new float2(0, 1);
                case 3: return new float2(-diagonal, diagonal);
                case 4: return new float2(-1, 0);
                case 5: return new float2(-diagonal, -diagonal);
                case 6: return new float2(0, -1);
                default: return new float2(diagonal, -diagonal);
            }
        }
    }
}
