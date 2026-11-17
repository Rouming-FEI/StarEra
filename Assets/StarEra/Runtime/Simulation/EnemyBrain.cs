using Unity.Mathematics;

namespace StarEra.Simulation
{
    public static class EnemyBrain
    {
        public static EnemyIntent Resolve(ref EnemyState state, in ActorState enemy, in ActorState player)
        {
            var intent = new EnemyIntent { ActorId = enemy.Id };
            if (enemy.Retired || enemy.Health <= 0 || enemy.Action == ActionKind.Dead)
            {
                state = default;
                return intent;
            }
            float2 home = enemy.SpawnPosition - enemy.Position;
            bool targetAlive = player.Id != 0 && !player.Retired && player.Health > 0 && player.Action != ActionKind.Dead;
            float squared = targetAlive ? math.distancesq(player.Position, enemy.Position) : float.PositiveInfinity;
            if (state.Mode == EnemyMode.Return || math.lengthsq(home) > 32 * 32 || !targetAlive
                || (state.Mode == EnemyMode.Chase && squared > 24 * 24))
            {
                state.Target = 0;
                state.Mode = math.lengthsq(home) > 0.0625f ? EnemyMode.Return : EnemyMode.Idle;
                if (state.Mode == EnemyMode.Return) intent.Move = intent.Aim = CombatMath.NormalizeDirection(home);
                return intent;
            }
            if (state.Mode == EnemyMode.Idle && squared > 18 * 18) return intent;
            state.Mode = EnemyMode.Chase;
            state.Target = player.Id;
            intent.Aim = CombatMath.NormalizeDirection(player.Position - enemy.Position);
            intent.Attack = squared <= 4;
            intent.Move = intent.Attack ? float2.zero : intent.Aim;
            return intent;
        }
    }
}
