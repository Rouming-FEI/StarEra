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

        [Test]
        public void DashMovesAndDealsOnlyOneHit()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(17, 16));
            for (ulong tick = 1; tick <= 24; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick, Move = new float2(1, 0),
                    Aim = new float2(1, 0), Buttons = tick == 1 ? CommandButtons.Dash : CommandButtons.None });
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(18.7f).Within(0.002f));
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(30));
        }

        [Test]
        public void AreaSlashHitsTargetsOnBothSidesOnce()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int front = world.SpawnActor(ActorKind.Enemy, new float2(16, 18));
            int back = world.SpawnActor(ActorKind.Enemy, new float2(16, 13));
            for (ulong tick = 1; tick <= 36; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick, Aim = new float2(0, 1),
                    Buttons = tick == 1 ? CommandButtons.Slash : CommandButtons.None });
            Assert.That(world.GetActor(front).Health, Is.EqualTo(25));
            Assert.That(world.GetActor(back).Health, Is.EqualTo(25));
        }

        [Test]
        public void FullCircleSlashDoesNotMissAnObliqueTargetDirectlyBehind()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(14.500002f, 15.997382f));
            for (ulong tick = 1; tick <= 18; tick++)
                world.Step(new CombatCommand { ActorId = player, Tick = tick,
                    Aim = new float2(0.99999845f, 0.0017453284f),
                    Buttons = tick == 1 ? CommandButtons.Slash : CommandButtons.None });
            Assert.That(world.GetActor(enemy).Health, Is.EqualTo(25));
        }

        [Test]
        public void WorldDeathStopsMovementAndRespawnRestoresTheSpawnPoint()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16));
            int enemy = world.SpawnActor(ActorKind.Enemy, new float2(16, 17));
            while (world.GetActor(player).Health > 0 && world.Tick < 600)
                world.Step(new CombatCommand { ActorId = enemy, Tick = world.Tick + 1,
                    Aim = new float2(0, -1), Buttons = CommandButtons.Attack });
            Assert.That(world.GetActor(player).Health, Is.EqualTo(0));
            ulong death = world.GetActor(player).DeathTick;
            while (world.Tick < death + 179)
                world.Step(new CombatCommand { ActorId = player, Tick = world.Tick + 1,
                    Move = new float2(1, 0), Buttons = CommandButtons.Attack | CommandButtons.Respawn });
            Assert.That(world.GetActor(player).Generation, Is.EqualTo(1u));
            Assert.That(world.GetActor(player).Position, Is.EqualTo(new float2(16)));
            world.Step(new CombatCommand { ActorId = player, Tick = death + 180, Buttons = CommandButtons.Respawn });
            Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
            Assert.That(world.GetActor(player).Generation, Is.EqualTo(2u));
            Assert.That(world.Events.Count(value => value.Kind == CombatEventKind.Respawned), Is.EqualTo(1));
        }
    }
}
