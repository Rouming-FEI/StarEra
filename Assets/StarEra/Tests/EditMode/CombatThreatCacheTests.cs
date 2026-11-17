using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class CombatThreatCacheTests
    {
        private readonly AoiPoint player = new AoiPoint(1, 1, new float2(100));
        private static readonly CombatEvent[] None = Array.Empty<CombatEvent>();
        private static CombatThreatCache Cache(int capacity = 2) => new CombatThreatCache(3, 256, 12, 80, capacity);
        private static AoiPoint Target(int id = 2, uint generation = 1, float distance = 100, int region = 0, float height = 0)
            => new AoiPoint(id, generation, new float2(100 + distance, 100), region, height);
        private static AoiQuadtree Index(params AoiPoint[] points)
        {
            var tree = new AoiQuadtree(0, 1024);
            foreach (var point in points) tree.Add(point);
            return tree;
        }
        private static CombatEvent Hit(int target = 1, int source = 2, uint sourceGeneration = 1, uint targetGeneration = 1)
            => new CombatEvent { Tick = 900, Kind = CombatEventKind.Hit, Source = source, Target = target, Amount = 1,
                SourceGeneration = sourceGeneration, TargetGeneration = targetGeneration };
        private static int[] Ids(CombatThreatCache cache)
        {
            var ids = new List<int>();
            foreach (var point in cache.Current) ids.Add(point.Id);
            return ids.ToArray();
        }
        [Test] public void DamageToOrFromTheObserverRetainsItsCounterpartAndExpiresAfterRefresh()
        {
            var cache = Cache(); var tree = Index(Target());
            cache.Update(1, player, tree, new[] { Hit() });
            Assert.That(Ids(cache), Is.EqualTo(new[] { 2 }));
            cache.Update(3, player, tree, None);
            Assert.That(cache.Current.Count, Is.EqualTo(1));
            cache.Update(3, player, tree, new[] { Hit(target: 2, source: 1) });
            cache.Update(5, player, tree, None);
            Assert.That(cache.Current.Count, Is.EqualTo(1));
            cache.Update(6, player, tree, None);
            Assert.That(cache.Current, Is.Empty);
        }
        [Test] public void UnrelatedActionsAndOldLivesCannotCreateThreats()
        {
            var cache = Cache(); var tree = Index(Target(), Target(3));
            var action = Hit(); action.Kind = CombatEventKind.ActionStarted;
            cache.Update(1, player, tree, new[] { action, Hit(target: 3), Hit(targetGeneration: 2), Hit(sourceGeneration: 2) });
            Assert.That(cache.Current, Is.Empty);
        }
        [Test] public void CapacityEvictsTheOldestHitAndResultsHaveStableIdentityOrder()
        {
            var cache = Cache(); var tree = Index(Target(), Target(3), Target(4));
            cache.Update(1, player, tree, new[] { Hit(source: 2), Hit(source: 3) });
            cache.Update(2, player, tree, new[] { Hit(source: 3), Hit(source: 4) });
            Assert.That(Ids(cache), Is.EqualTo(new[] { 3, 4 }));
        }
        [TestCase(2, 0, 0, 100)]
        [TestCase(1, 1, 0, 100)]
        [TestCase(1, 0, 13, 100)]
        [TestCase(1, 0, 0, 257)]
        public void AChangedOrIncompatibleTargetIsImmediatelyRemoved(int generation, int region, float height, float distance)
        {
            var cache = Cache();
            cache.Update(1, player, Index(Target()), new[] { Hit() });
            Assert.That(cache.Current.Count, Is.EqualTo(1));
            cache.Update(2, player, Index(Target(generation: (uint)generation, region: region, height: height, distance: distance)), None);
            Assert.That(cache.Current, Is.Empty);
        }
        [Test] public void RetirementTeleportAndObserverLifeResetRetention()
        {
            var cache = Cache(); var tree = Index(Target());
            cache.Update(1, player, tree, new[] { Hit() });
            cache.Update(2, player, Index(), None);
            Assert.That(cache.Current, Is.Empty);
            cache.Update(3, player, tree, new[] { Hit() });
            cache.Update(4, new AoiPoint(1, 2, player.Position), tree, None);
            Assert.That(cache.Current, Is.Empty);
            cache.Update(5, player, tree, new[] { Hit() });
            cache.Update(6, new AoiPoint(1, 1, new float2(200, 100)), tree, None);
            Assert.That(cache.Current, Is.Empty);
        }
        [Test] public void TimeAndConfigurationMustBeValid()
        {
            var cache = Cache();
            cache.Update(5, player, Index(), None);
            Assert.Throws<ArgumentOutOfRangeException>(() => cache.Update(4, player, Index(), None));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CombatThreatCache(0, 256, 12, 80));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CombatThreatCache(3, float.NaN, 12, 80));
        }
    }
}
