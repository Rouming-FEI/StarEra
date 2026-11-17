using StarEra.Simulation;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct CombatTickInput : ICommandData
    {
        public NetworkTick Tick { get; set; }
        public NetworkTick OriginTick;
        public ulong SessionId, Epoch, Sequence, ObservedTick;
        public int ActorId;
        public uint Generation;
        public float2 Move, Aim;
        public CommandButtons Buttons;
    }

    public struct CombatTickInputState
    {
        public uint Generation;
        public ulong HighWater, LastSequence, LastTick;
    }

    public static class CombatTickInputResolver
    {
        public static bool TryResolve(in CombatTickInput input, ActorState actor, ulong sessionId, ulong epoch,
            NetworkTick networkTick, ulong tick, ref CombatTickInputState state, out CombatCommand command)
        {
            command = new CombatCommand { ActorId = actor.Id, Tick = tick };
            RefreshLife(actor, ref state);
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            if (actor.Id <= 0 || actor.Generation == 0 || actor.Retired || actor.Kind != ActorKind.Player
                || sessionId == 0 || epoch == 0 || input.SessionId != sessionId || input.Epoch != epoch
                || input.ActorId != actor.Id || input.Generation != actor.Generation || input.Sequence == 0
                || input.Sequence < state.HighWater || input.Sequence == state.HighWater && state.LastSequence == 0
                || tick == 0 || input.ObservedTick == 0 || input.ObservedTick > tick || tick - input.ObservedTick > 120
                || !input.Tick.IsValid || !input.OriginTick.IsValid || !networkTick.IsValid
                || !math.all(math.isfinite(input.Move)) || !math.all(math.isfinite(input.Aim))
                || math.any(math.abs(input.Move) > 1) || math.any(math.abs(input.Aim) > 1)
                || (input.Buttons & ~valid) != 0) return false;
            int slotAge = networkTick.TicksSince(input.Tick);
            int originAge = networkTick.TicksSince(input.OriginTick);
            if (slotAge < 0 || slotAge > 6 || originAge < 0 || originAge > 120
                || input.Tick.TicksSince(input.OriginTick) < 0) return false;
            if (input.Sequence > state.HighWater)
            {
                state.HighWater = state.LastSequence = input.Sequence;
                state.LastTick = tick;
                command.Buttons = input.Buttons;
            }
            if (originAge < 6) command.Move = input.Move;
            command.Aim = input.Aim;
            return true;
        }

        public static void RefreshLife(ActorState actor, ref CombatTickInputState state)
        {
            if (actor.Generation == state.Generation && !actor.Retired && actor.Kind == ActorKind.Player) return;
            state.Generation = actor.Generation;
            state.LastSequence = state.LastTick = 0;
        }
    }
}
