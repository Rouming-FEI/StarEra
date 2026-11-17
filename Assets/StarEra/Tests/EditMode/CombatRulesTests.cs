using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Simulation;

namespace StarEra.Tests
{
    public class CombatRulesTests
    {
        private static HitKey Hit(uint attackerGeneration = 1, uint targetGeneration = 1,
            uint sequence = 1, int target = 2)
            => new HitKey { Attacker = 1, Target = target, AttackerGeneration = attackerGeneration,
                TargetGeneration = targetGeneration, Sequence = sequence };

        [Test]
        public void SameAttackCannotRegisterTheSameTargetTwice()
        {
            var hits = new HashSet<HitKey>();
            Assert.That(hits.Add(Hit()), Is.True);
            Assert.That(hits.Add(Hit()), Is.False);
        }

        [Test]
        public void NewLifeOrAttackDoesNotInheritAnOldHit()
        {
            var hits = new HashSet<HitKey> { Hit() };
            Assert.That(hits.Add(Hit(attackerGeneration: 2)), Is.True);
            Assert.That(hits.Add(Hit(targetGeneration: 2)), Is.True);
            Assert.That(hits.Add(Hit(sequence: 2)), Is.True);
            Assert.That(hits.Add(Hit(target: 3)), Is.True);
        }
    }
}
