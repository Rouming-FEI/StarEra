using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class AoiObserverTests
    {
        private readonly AoiPoint player = new AoiPoint(1, 1, new float2(100));
        private static AoiObserver Observer(int capacity = 16) => new AoiObserver(10, 15, 3, 4, capacity);
        private static AoiQuadtree Index(params AoiPoint[] points)
        {
            var tree = new AoiQuadtree(0, 1024);
            foreach (var point in points) tree.Add(point);
            return tree;
        }
        private AoiPoint Target(float distance, uint generation = 1, int region = 0, float height = 0)
            => new AoiPoint(2, generation, player.Position + new float2(distance, 0), region, height);
        private static int[] Ids(AoiObserver observer)
        {
            var ids = new List<int>();
            foreach (var point in observer.Current) ids.Add(point.Id);
            return ids.ToArray();
        }

        [Test]
        public void NewTargetsEnterOnlyTheSmallRadiusAndRetainedTargetsUseTheLargeRadius()
        {
            var observer = Observer();
            observer.Update(1, player, Index(Target(12)));
            Assert.That(observer.Current, Is.Empty);
            observer.Update(2, player, Index(Target(10)));
            Assert.That(Ids(observer), Is.EqualTo(new[] { 2 }));
            observer.Update(100, player, Index(Target(15)));
            Assert.That(Ids(observer), Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void ReturningAcrossTheExitBoundaryCancelsItsContinuousDelay()
        {
            var observer = Observer();
            observer.Update(0, player, Index(Target(5)));
            observer.Update(1, player, Index(Target(16)));
            observer.Update(3, player, Index(Target(16)));
            Assert.That(Ids(observer), Is.EqualTo(new[] { 2 }));
            observer.Update(4, player, Index(Target(14)));
            observer.Update(5, player, Index(Target(16)));
            observer.Update(7, player, Index(Target(16)));
            Assert.That(Ids(observer), Is.EqualTo(new[] { 2 }));
            observer.Update(8, player, Index(Target(16)));
            Assert.That(observer.Current, Is.Empty);
        }

        [Test]
        public void DestructionGenerationRegionAndHeightCannotReuseOldSubscriptions()
        {
            var observer = Observer();
            observer.Update(1, player, Index(Target(5)));
            observer.Update(2, player, Index(Target(12, 2)));
            Assert.That(observer.Current, Is.Empty, "New life must enter again.");
            observer.Update(3, player, Index(Target(5, 2)));
            Assert.That(observer.Current.Count, Is.EqualTo(1));
            observer.Update(4, player, Index(Target(5, 2, region: 1)));
            Assert.That(observer.Current, Is.Empty);
            observer.Update(5, player, Index(Target(5, 2, height: 4)));
            Assert.That(observer.Current.Count, Is.EqualTo(1));
            observer.Update(6, player, Index(Target(5, 2, height: 4.1f)));
            Assert.That(observer.Current, Is.Empty);
            observer.Update(7, player, Index(Target(5)));
            observer.Update(8, player, Index());
            Assert.That(observer.Current, Is.Empty);
        }

        [Test]
        public void ObserverLifeAndTeleportResetRetentionAndResultsAreStableById()
        {
            var observer = Observer();
            observer.Update(1, player, Index(Target(5), player));
            Assert.That(Ids(observer), Is.EqualTo(new[] { 1, 2 }));
            observer.Update(2, new AoiPoint(1, 2, player.Position), Index(Target(12)));
            Assert.That(observer.Current, Is.Empty);
            observer.Update(3, player, Index(Target(5)));
            observer.Update(4, new AoiPoint(1, 1, new float2(500)), Index(Target(5)));
            Assert.That(observer.Current, Is.Empty);
        }

        [Test]
        public void TimeCannotGoBackwardsAndCapacityCannotSilentlyTruncateVisibility()
        {
            var observer = Observer(1);
            observer.Update(4, player, Index(Target(5)));
            Assert.Throws<ArgumentOutOfRangeException>(() => observer.Update(3, player, Index()));
            Assert.Throws<InvalidOperationException>(() => observer.Update(5, player, Index(player, Target(5))));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiObserver(15, 10, 3, 4, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiObserver(float.NaN, 15, 3, 4, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiObserver(10, 15, 3, -1, 1));
        }
    }
}
