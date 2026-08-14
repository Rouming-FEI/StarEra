using Unity.Mathematics;

namespace StarEra.Simulation
{
    public struct ActorTickResult
    {
        public ActorState Actor;
        public EnemyState Brain;
        public bool ActionStarted, Respawned;
    }

    public static class ActorTick
    {
        public static ActorTickResult Advance(ActorState actor, EnemyState brain,
            CombatCommand command, bool controlled, ActorState target, ulong tick)
        {
            if (actor.Retired) return new ActorTickResult { Actor = actor, Brain = default };
            actor.PreviousPosition = actor.Position;
            if (actor.Action == ActionKind.Dead)
            {
                bool requested = actor.Kind != ActorKind.Player
                    || (controlled && (command.Buttons & CommandButtons.Respawn) != 0);
                bool respawned = requested && CombatRules.TryRespawn(ref actor, tick);
                return new ActorTickResult { Actor = actor, Brain = default, Respawned = respawned };
            }
            uint sequence = actor.ActionSequence;
            CombatRules.AdvanceAction(ref actor, tick);
            var intent = controlled ? command : new CombatCommand { ActorId = actor.Id, Tick = tick };
            bool hasIntent = controlled;
            if (!controlled && actor.Kind != ActorKind.Player)
            {
                var ai = EnemyBrain.Resolve(ref brain, actor, target);
                intent.Move = ai.Move;
                intent.Aim = ai.Aim;
                intent.Buttons = ai.Attack ? CommandButtons.Attack : CommandButtons.None;
                hasIntent = true;
            }
            if (hasIntent)
            {
                if (actor.Action == ActionKind.Idle && math.any(intent.Aim != 0))
                    actor.Forward = CombatMath.NormalizeDirection(intent.Aim);
                CombatRules.TryStartAction(ref actor, intent, tick);
            }
            float2 movement = float2.zero;
            if (actor.Action == ActionKind.Idle && hasIntent)
            {
                float speed = actor.Kind == ActorKind.Player ? 6 : actor.Kind == ActorKind.Enemy ? 2.5f : 2;
                movement = CombatMath.LimitMovement(intent.Move) * speed;
            }
            else if (actor.Action == ActionKind.Dodge || actor.Action == ActionKind.Dash)
            {
                var definition = CombatRules.GetDefinition(actor.Action);
                if (ActionTiming.IsActive(actor.ActionStart, tick, (uint)definition.Windup, (uint)definition.Active))
                    movement = actor.MotionDirection * definition.MoveSpeed;
            }
            actor.Position = math.clamp(actor.Position + movement / 60f, new float2(1), new float2(127));
            return new ActorTickResult { Actor = actor, Brain = brain,
                ActionStarted = actor.ActionSequence != sequence };
        }
    }
}
