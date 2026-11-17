using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class EnemyBrainTests
    {
        private static ActorState Enemy() => new ActorState { Id = 2, Kind = ActorKind.Enemy,
            Health = 60, Position = new float2(20), SpawnPosition = new float2(20), Forward = new float2(0, 1) };
        private static ActorState Player(float2 position) => new ActorState { Id = 1, Kind = ActorKind.Player,
            Health = 100, Position = position };

        [Test]
        public void NearbyLivingPlayerIsChased()
        {
            var state = new EnemyState();
            var intent = EnemyBrain.Resolve(ref state, Enemy(), Player(new float2(30, 20)));
            Assert.That(state.Mode, Is.EqualTo(EnemyMode.Chase));
            Assert.That(state.Target, Is.EqualTo(1));
            Assert.That(intent.Move, Is.EqualTo(new float2(1, 0)));
            Assert.That(intent.Attack, Is.False);
        }

        [Test]
        public void MeleeRangeStopsMovementAndRequestsAnAttack()
        {
            var state = new EnemyState();
            var intent = EnemyBrain.Resolve(ref state, Enemy(), Player(new float2(21, 20)));
            Assert.That(intent.Attack, Is.True);
            Assert.That(intent.Move, Is.EqualTo(float2.zero));
        }

        [Test]
        public void TargetMustEnterTheAcquireRadiusButCanStayInTheHysteresisBand()
        {
            var state = new EnemyState();
            EnemyBrain.Resolve(ref state, Enemy(), Player(new float2(40, 20)));
            Assert.That(state.Mode, Is.EqualTo(EnemyMode.Idle));
            state = new EnemyState { Mode = EnemyMode.Chase, Target = 1 };
            EnemyBrain.Resolve(ref state, Enemy(), Player(new float2(40, 20)));
            Assert.That(state.Mode, Is.EqualTo(EnemyMode.Chase));
        }

        [Test]
        public void LeashedOrDeadTargetReturnsTheEnemyHome()
        {
            var enemy = Enemy();
            enemy.Position = new float2(60, 20);
            var state = new EnemyState { Mode = EnemyMode.Chase, Target = 1 };
            var intent = EnemyBrain.Resolve(ref state, enemy, Player(new float2(61, 20)));
            Assert.That(state.Mode, Is.EqualTo(EnemyMode.Return));
            Assert.That(intent.Move, Is.EqualTo(new float2(-1, 0)));
            var dead = Player(new float2(21, 20));
            dead.Health = 0;
            intent = EnemyBrain.Resolve(ref state, enemy, dead);
            Assert.That(intent.Attack, Is.False);
            Assert.That(state.Target, Is.EqualTo(0));
        }

        [Test]
        public void DeadEnemyCannotGenerateAnAttack()
        {
            var enemy = Enemy();
            enemy.Health = 0;
            var state = new EnemyState();
            var intent = EnemyBrain.Resolve(ref state, enemy, Player(new float2(21, 20)));
            Assert.That(intent.Attack, Is.False);
            Assert.That(intent.Move, Is.EqualTo(float2.zero));
        }

        [Test]
        public void WorldAdvancesUncontrolledEnemyMovement()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(26, 16));
            for (ulong tick = 1; tick <= 60; tick++) world.Step(new CombatCommand { ActorId = player, Tick = tick });
            Assert.That(world.GetActor(enemy).Position.x, Is.EqualTo(23.5f).Within(0.002f));
        }

        [Test]
        public void RespawnedEnemyMustAcquireItsTargetAgain()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            for (ulong tick = 1; tick <= 60; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(0, 1),
                    Buttons = tick == 1 || tick == 21 || tick == 43 ? CommandButtons.Attack : CommandButtons.None });
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(0));
            ulong respawn = world.GetActor(enemy).DeathTick + 600;
            while (world.Tick < respawn)
                world.Step(new CombatCommand { ActorId = player, Tick = world.Tick + 1,
                    Move = world.GetActor(player).Position.x < 36 ? new float2(1, 0) : float2.zero });
            Assert.That(world.GetActor(enemy).Generation, Is.EqualTo(2u));
            var before = world.GetActor(enemy).Position;
            Assert.That(math.distance(before, world.GetActor(player).Position), Is.InRange(18, 24));
            world.Step(new CombatCommand { ActorId = player, Tick = world.Tick + 1 });
            Assert.That(world.GetActor(enemy).Position, Is.EqualTo(before));
        }

        [Test]
        public void EnemyAttackIsResolvedByTheWorldAfterWindup()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            world.SpawnActor(ActorKind.Enemy, new float2(17, 16));
            for (ulong tick = 1; tick <= 30; tick++) world.Step(new CombatCommand { ActorId = player, Tick = tick });
            Assert.That(world.GetActor(player).Health, Is.EqualTo(88));
        }
    }
}
