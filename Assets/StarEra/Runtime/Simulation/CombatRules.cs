using Unity.Mathematics;

namespace StarEra.Simulation
{
    public static class CombatRules
    {
        private static ActionDefinition Definition(int windup, int active, int recovery, int damage,
            float range, int cooldown = 0, float speed = 0, float cosine = 0.5f)
            => new ActionDefinition { Windup = windup, Active = active, Recovery = recovery,
                Damage = damage, Range = range, Cooldown = cooldown, MoveSpeed = speed, CosHalfAngle = cosine };

        public static ActionDefinition GetDefinition(ActionKind kind)
        {
            switch (kind)
            {
                case ActionKind.Attack1: return Definition(6, 4, 10, 20, 2.4f);
                case ActionKind.Attack2: return Definition(6, 4, 12, 25, 2.4f);
                case ActionKind.Attack3: return Definition(10, 6, 18, 40, 2.4f);
                case ActionKind.Dodge: return Definition(0, 12, 6, 0, 0, 45, 12);
                case ActionKind.Dash: return Definition(3, 9, 12, 30, 0.9f, 120, 18);
                case ActionKind.Slash: return Definition(12, 6, 18, 35, 4, 180, cosine: -1);
                case ActionKind.EnemyAttack: return Definition(18, 1, 41, 12, 2);
                default: return default;
            }
        }

        public static bool IsAttack(ActionKind kind)
            => kind >= ActionKind.Attack1 && kind <= ActionKind.Attack3;

        public static bool TryStartAction(ref ActorState actor, in CombatCommand command, ulong tick)
        {
            if (actor.Retired || actor.Health <= 0 || actor.Action == ActionKind.Dead || command.ActorId != actor.Id
                || command.Tick != tick || !math.all(math.isfinite(command.Move))
                || !math.all(math.isfinite(command.Aim))) return false;
            var buttons = command.Buttons;
            ActionKind action;
            if ((buttons & CommandButtons.Dodge) != 0) action = ActionKind.Dodge;
            else if ((buttons & CommandButtons.Dash) != 0) action = ActionKind.Dash;
            else if ((buttons & CommandButtons.Slash) != 0) action = ActionKind.Slash;
            else if ((buttons & CommandButtons.Attack) != 0)
                action = actor.Kind == ActorKind.Player ? ActionKind.Attack1 : ActionKind.EnemyAttack;
            else return false;

            if (actor.Action != ActionKind.Idle)
            {
                var current = GetDefinition(actor.Action);
                ulong elapsed = tick >= actor.ActionStart ? tick - actor.ActionStart : 0;
                ulong duration = (ulong)(current.Windup + current.Active + current.Recovery);
                if (action == ActionKind.Attack1 && IsAttack(actor.Action)
                    && elapsed >= duration - 8 && elapsed < duration) actor.BufferedAttack = true;
                return false;
            }
            if (actor.Kind != ActorKind.Player && action != ActionKind.EnemyAttack) return false;
            if ((action == ActionKind.Dodge && tick < actor.NextDodge)
                || (action == ActionKind.Dash && tick < actor.NextDash)
                || (action == ActionKind.Slash && tick < actor.NextSlash)) return false;
            if (action == ActionKind.Attack1)
            {
                if (tick > actor.ComboExpires) actor.ComboIndex = 0;
                action = (ActionKind)((int)ActionKind.Attack1 + actor.ComboIndex);
            }
            var definition = GetDefinition(action);
            if (actor.ActionSequence == uint.MaxValue || tick > ulong.MaxValue - 240) return false;
            if (math.any(command.Aim != 0)) actor.Forward = CombatMath.NormalizeDirection(command.Aim);
            actor.MotionDirection = math.any(command.Move != 0)
                ? CombatMath.NormalizeDirection(command.Move) : actor.Forward;
            actor.Action = action;
            actor.ActionStart = tick;
            actor.ActionSequence++;
            actor.BufferedAttack = false;
            if (IsAttack(action)) actor.ComboIndex = (actor.ComboIndex + 1) % 3;
            if (action == ActionKind.Dodge) actor.NextDodge = tick + (ulong)definition.Cooldown;
            if (action == ActionKind.Dash) actor.NextDash = tick + (ulong)definition.Cooldown;
            if (action == ActionKind.Slash) actor.NextSlash = tick + (ulong)definition.Cooldown;
            return true;
        }

        public static void AdvanceAction(ref ActorState actor, ulong tick)
        {
            if (actor.Retired || actor.Action == ActionKind.Idle || actor.Action == ActionKind.Dead || tick < actor.ActionStart) return;
            var definition = GetDefinition(actor.Action);
            if (tick - actor.ActionStart < (ulong)(definition.Windup + definition.Active + definition.Recovery)) return;
            bool buffered = actor.BufferedAttack && IsAttack(actor.Action);
            actor.Action = ActionKind.Idle;
            actor.BufferedAttack = false;
            actor.ComboExpires = tick <= ulong.MaxValue - 30 ? tick + 30 : ulong.MaxValue;
            if (buffered) TryStartAction(ref actor, new CombatCommand { ActorId = actor.Id,
                Tick = tick, Buttons = CommandButtons.Attack, Aim = actor.Forward }, tick);
        }

        public static int ApplyDamage(ref ActorState actor, int damage, ulong tick)
        {
            if (actor.Retired || damage <= 0 || actor.Health <= 0 || actor.Action == ActionKind.Dead) return 0;
            if (actor.Action == ActionKind.Dodge && ActionTiming.IsActive(actor.ActionStart, tick, 0, 12)) return 0;
            int applied = math.min(damage, actor.Health);
            actor.Health -= applied;
            if (actor.Health == 0)
            {
                actor.Action = ActionKind.Dead;
                actor.DeathTick = tick;
                actor.BufferedAttack = false;
            }
            return applied;
        }

        public static bool TryRespawn(ref ActorState actor, ulong tick)
        {
            ulong delay = actor.Kind == ActorKind.Player ? 180ul : 600ul;
            if (actor.Retired || actor.Action != ActionKind.Dead || tick < actor.DeathTick || tick - actor.DeathTick < delay
                || actor.Generation == uint.MaxValue) return false;
            actor.Generation++;
            actor.Health = actor.MaxHealth;
            actor.Position = actor.PreviousPosition = actor.SpawnPosition;
            actor.Action = ActionKind.Idle;
            actor.ActionStart = tick;
            actor.ActionSequence = 0;
            actor.Forward = new float2(0, 1);
            actor.MotionDirection = float2.zero;
            actor.NextDodge = actor.NextDash = actor.NextSlash = tick;
            actor.ComboIndex = 0;
            actor.ComboExpires = tick;
            actor.BufferedAttack = false;
            return true;
        }

    }
}
