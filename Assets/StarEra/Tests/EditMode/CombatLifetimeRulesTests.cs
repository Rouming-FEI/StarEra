using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class CombatLifetimeRulesTests
    {
        [Test]
        public void RetireRequiresCurrentLifeAndIsIdempotent()
        {
            var actor = Player();
            var original = actor;
            Assert.That(CombatSpawn.TryRetire(ref actor, 2), Is.False);
            Assert.That(actor, Is.EqualTo(original));
            actor.Action = ActionKind.Dash;
            actor.MotionDirection = new float2(1, 0);
            actor.BufferedAttack = true;
            Assert.That(CombatSpawn.TryRetire(ref actor, 1), Is.True);
            Assert.That(actor.Retired, Is.True);
            Assert.That(actor.Id, Is.EqualTo(original.Id));
            Assert.That(actor.Generation, Is.EqualTo(original.Generation));
            Assert.That(actor.Health, Is.EqualTo(original.Health));
            Assert.That(actor.Position, Is.EqualTo(original.Position));
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Idle));
            Assert.That(actor.MotionDirection, Is.EqualTo(float2.zero));
            Assert.That(actor.BufferedAttack, Is.False);
            var retired = actor;
            Assert.That(CombatSpawn.TryRetire(ref actor, 1), Is.False);
            Assert.That(actor, Is.EqualTo(retired));
            var empty = default(ActorState);
            Assert.That(CombatSpawn.TryRetire(ref empty, 0), Is.False);
        }

        [Test]
        public void ReuseCreatesCleanStateAndAdvancesGeneration()
        {
            var actor = Player();
            actor.Retired = true;
            actor.Health = 0;
            actor.Generation = 19;
            actor.ActionSequence = uint.MaxValue;
            actor.Action = ActionKind.Dead;
            actor.DeathTick = 900;
            actor.NextDash = 1000;
            actor.ComboIndex = 2;
            actor.BufferedAttack = true;
            Assert.That(CombatSpawn.CanReuse(actor), Is.True);
            var next = CombatSpawn.Reuse(actor, ActorKind.Elite, new float2(32));
            var expected = CombatSpawn.Create(actor.Id, ActorKind.Elite, new float2(32));
            expected.Generation = 20;
            Assert.That(next, Is.EqualTo(expected));
            Assert.That(actor.Generation, Is.EqualTo(19));
        }

        [TestCase(false, 1u)]
        [TestCase(true, uint.MaxValue)]
        public void LiveOrExhaustedSlotsCannotBeReused(bool retired, uint generation)
        {
            var actor = Player();
            actor.Retired = retired;
            actor.Generation = generation;
            Assert.That(CombatSpawn.CanReuse(actor), Is.False);
            Assert.Throws<InvalidOperationException>(() => CombatSpawn.Reuse(actor, ActorKind.Player, new float2(32)));
        }

        [Test]
        public void RetiredActorCannotStartOrAdvanceAction()
        {
            var actor = Player();
            actor.Retired = true;
            Assert.That(CombatRules.TryStartAction(ref actor, Attack(1), 1), Is.False);
            actor.Action = ActionKind.Attack1;
            actor.ActionStart = 1;
            actor.BufferedAttack = true;
            var before = actor;
            CombatRules.AdvanceAction(ref actor, 50);
            Assert.That(actor, Is.EqualTo(before));
        }

        [Test]
        public void RetiredActorCannotTakeDamageOrRespawn()
        {
            var actor = Player();
            actor.Retired = true;
            var before = actor;
            Assert.That(CombatRules.ApplyDamage(ref actor, 100, 1), Is.Zero);
            Assert.That(actor, Is.EqualTo(before));
            actor.Action = ActionKind.Dead;
            actor.Health = 0;
            before = actor;
            Assert.That(CombatRules.TryRespawn(ref actor, 1000), Is.False);
            Assert.That(actor, Is.EqualTo(before));
        }

        [TestCase(ActorKind.Player, ActionKind.Dash)]
        [TestCase(ActorKind.Enemy, ActionKind.Dead)]
        public void RetiredTickPreservesStateAndClearsBrain(ActorKind kind, ActionKind action)
        {
            var actor = CombatSpawn.Create(1, kind, new float2(16));
            actor.Retired = true;
            actor.Action = action;
            actor.ActionStart = 999;
            actor.MotionDirection = new float2(1, 0);
            actor.PreviousPosition = new float2(15);
            var brain = new EnemyState { Target = 2, Mode = EnemyMode.Chase };
            var result = ActorTick.Advance(actor, brain, Attack(1000), true, Player(), 1000);
            Assert.That(result.Actor, Is.EqualTo(actor));
            Assert.That(result.Brain, Is.EqualTo(default(EnemyState)));
            Assert.That(result.Respawned || result.ActionStarted, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EnemyIgnoresRetiredSelfOrTarget(bool retireEnemy)
        {
            var enemy = CombatSpawn.Create(2, ActorKind.Enemy, new float2(16));
            var player = Player();
            enemy.Retired = retireEnemy;
            player.Retired = !retireEnemy;
            var brain = new EnemyState { Target = player.Id, Mode = EnemyMode.Chase };
            var intent = EnemyBrain.Resolve(ref brain, enemy, player);
            Assert.That(brain.Target, Is.Zero);
            Assert.That(intent.Attack, Is.False);
            Assert.That(intent.Move, Is.EqualTo(float2.zero));
        }

        private static ActorState Player() => CombatSpawn.Create(1, ActorKind.Player, new float2(16, 17));
        private static CombatCommand Attack(ulong tick) => new CombatCommand
        {
            ActorId = 1, Tick = tick, Move = new float2(1, 0), Aim = new float2(0, 1),
            Buttons = CommandButtons.Attack | CommandButtons.Respawn
        };
    }
}
