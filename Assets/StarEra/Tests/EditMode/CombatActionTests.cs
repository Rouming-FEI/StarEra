using System.Linq;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class CombatActionTests
    {
        private static ActorState Player()
        {
            var world = new CombatWorld();
            return world.GetActor(world.SpawnActor(ActorKind.Player, new float2(16)));
        }
        private static CombatCommand Command(ActorState actor, ulong tick, CommandButtons buttons)
            => new CombatCommand { ActorId = actor.Id, Tick = tick, Buttons = buttons,
                Aim = new float2(0, 1), Move = new float2(1, 0) };

        [Test]
        public void AttackStartsOnceAndBuffersTheNextComboDuringRecovery()
        {
            var actor = Player();
            Assert.That(CombatRules.TryStartAction(ref actor, Command(actor, 1, CommandButtons.Attack), 1), Is.True);
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Attack1));
            Assert.That(actor.ActionSequence, Is.EqualTo(1u));
            Assert.That(CombatRules.TryStartAction(ref actor, Command(actor, 18, CommandButtons.Attack), 18), Is.False);
            Assert.That(actor.BufferedAttack, Is.True);
            CombatRules.AdvanceAction(ref actor, 21);
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Attack2));
            Assert.That(actor.ActionSequence, Is.EqualTo(2u));
            CombatRules.AdvanceAction(ref actor, 43);
            CombatRules.TryStartAction(ref actor, Command(actor, 44, CommandButtons.Attack), 44);
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Attack3));
        }

        [Test]
        public void ComboResetsAfterItsIdleWindow()
        {
            var actor = Player();
            CombatRules.TryStartAction(ref actor, Command(actor, 1, CommandButtons.Attack), 1);
            CombatRules.AdvanceAction(ref actor, 21);
            CombatRules.TryStartAction(ref actor, Command(actor, 52, CommandButtons.Attack), 52);
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Attack1));
        }

        [Test]
        public void DodgeImmunityAndCooldownUseExactTickBoundaries()
        {
            var actor = Player();
            Assert.That(CombatRules.TryStartAction(ref actor, Command(actor, 1, CommandButtons.Dodge), 1), Is.True);
            Assert.That(CombatRules.ApplyDamage(ref actor, 10, 12), Is.EqualTo(0));
            Assert.That(CombatRules.ApplyDamage(ref actor, 10, 13), Is.EqualTo(10));
            CombatRules.AdvanceAction(ref actor, 19);
            Assert.That(CombatRules.TryStartAction(ref actor, Command(actor, 45, CommandButtons.Dodge), 45), Is.False);
            Assert.That(actor.NextDodge, Is.EqualTo(46ul));
            Assert.That(CombatRules.TryStartAction(ref actor, Command(actor, 46, CommandButtons.Dodge), 46), Is.True);
            Assert.That(actor.NextDodge, Is.EqualTo(91ul));
        }

        [Test]
        public void DeathClampsHealthAndRespawnStartsANewLife()
        {
            var actor = Player();
            Assert.That(CombatRules.ApplyDamage(ref actor, 200, 5), Is.EqualTo(100));
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Dead));
            Assert.That(CombatRules.ApplyDamage(ref actor, 200, 6), Is.EqualTo(0));
            Assert.That(CombatRules.TryRespawn(ref actor, 184), Is.False);
            Assert.That(CombatRules.TryRespawn(ref actor, 185), Is.True);
            Assert.That(actor.Health, Is.EqualTo(100));
            Assert.That(actor.Generation, Is.EqualTo(2u));
            Assert.That(actor.Action, Is.EqualTo(ActionKind.Idle));
        }

        [Test]
        public void OneSwingAppliesOnlyOneHitAcrossItsActiveFrames()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            int hits = 0;
            for (ulong tick = 1; tick <= 20; tick++)
            {
                world.Step(new CombatCommand { Tick = tick, ActorId = player, Aim = new float2(0, 1),
                    Buttons = tick == 1 ? CommandButtons.Attack : CommandButtons.None });
                hits += world.Events.Count(value => value.Kind == CombatEventKind.Hit && value.Target == enemy);
            }
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(40));
            Assert.That(hits, Is.EqualTo(1));
        }
    }
}
