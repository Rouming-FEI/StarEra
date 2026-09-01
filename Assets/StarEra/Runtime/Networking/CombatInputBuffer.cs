using System;
using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Networking
{
    public sealed class CombatInputBuffer
    {
        public ulong LastConsumedSequence { get; private set; }
        private readonly ulong sessionId, epoch;
        private readonly int actorId;
        private uint generation;
        private ulong highWater, movementReceived, consumedTick;
        private float2 move, aim;
        private readonly Queue<Pending> pending = new Queue<Pending>(8);
        private struct Pending { public CombatInputRequest Value; public ulong Received; }

        public CombatInputBuffer(ulong sessionId, ulong epoch, ActorState actor)
        {
            if (sessionId == 0 || epoch == 0 || actor.Id <= 0 || actor.Generation == 0
                || actor.Retired || actor.Kind != ActorKind.Player) throw new ArgumentException("Valid player ownership required.");
            this.sessionId = sessionId;
            this.epoch = epoch;
            actorId = actor.Id;
            generation = actor.Generation;
        }

        public bool TryEnqueue(CombatInputRequest request, ActorState actor, ulong serverTick)
        {
            if (!RefreshLife(actor)) return false;
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            if (request.SessionId != sessionId || request.Epoch != epoch || request.ActorId != actorId
                || request.Generation != generation || request.Sequence == 0 || request.Sequence <= highWater
                || !Fresh(request.ObservedTick, serverTick) || pending.Count >= 8
                || !math.all(math.isfinite(request.Move)) || !math.all(math.isfinite(request.Aim))
                || math.any(math.abs(request.Move) > 1) || math.any(math.abs(request.Aim) > 1)
                || (request.Buttons & ~valid) != 0) return false;
            pending.Enqueue(new Pending { Value = request, Received = serverTick });
            highWater = request.Sequence;
            return true;
        }

        public CombatCommand Consume(ActorState actor, ulong tick)
        {
            var command = new CombatCommand { ActorId = actorId, Tick = tick };
            if (!RefreshLife(actor)) return command;
            while (pending.Count > 0)
            {
                var next = pending.Dequeue();
                if (next.Value.Generation != generation || !Fresh(next.Value.ObservedTick, tick)) continue;
                move = next.Value.Move;
                aim = next.Value.Aim;
                movementReceived = next.Received;
                command.Buttons = next.Value.Buttons;
                LastConsumedSequence = next.Value.Sequence;
                consumedTick = tick;
                break;
            }
            if (tick >= movementReceived && tick - movementReceived < 6) command.Move = move;
            command.Aim = aim;
            return command;
        }

        public void ReadAcknowledgement(ActorState actor, out ulong sequence, out ulong tick)
        {
            RefreshLife(actor);
            sequence = LastConsumedSequence;
            tick = consumedTick;
        }

        private bool RefreshLife(ActorState actor)
        {
            bool valid = actor.Id == actorId && !actor.Retired && actor.Kind == ActorKind.Player;
            if (!valid || actor.Generation != generation)
            {
                pending.Clear();
                move = aim = float2.zero;
                movementReceived = 0;
                LastConsumedSequence = 0;
                consumedTick = 0;
                generation = actor.Generation;
            }
            return valid;
        }

        private static bool Fresh(ulong observed, ulong tick)
            => observed > 0 && observed <= tick && tick - observed <= 120;
    }
}
