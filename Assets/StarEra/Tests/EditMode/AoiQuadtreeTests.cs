using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class AoiQuadtreeTests
    {
        private static AoiQuadtree Tree(int capacity = 1024) => new AoiQuadtree(0, new float2(1024), capacity);
        [Test]
        public void CircleQueryIncludesEdgesButRejectsSquareCorners()
        {
            var tree = Tree();
            tree.Add(new AoiPoint(1, 1, new float2(0, 0)));
            tree.Add(new AoiPoint(2, 1, new float2(3, 4)));
            tree.Add(new AoiPoint(3, 1, new float2(4, 4)));
            tree.Add(new AoiPoint(4, 1, new float2(1024, 1024)));
            var result = new List<AoiPoint>();
            tree.Query(0, 5, result);
            Assert.That(Ids(result), Is.EquivalentTo(new[] { 1, 2 }));
            tree.Query(new float2(1024), 0, result);
            Assert.That(Ids(result), Is.EqualTo(new[] { 4 }));
            Assert.That(tree.Count, Is.EqualTo(4));
        }

        [Test]
        public void FiveHundredPointQueriesMatchAnExactScanAcrossPartitions()
        {
            var tree = Tree();
            var random = new Unity.Mathematics.Random(7719);
            var points = new AoiPoint[500];
            for (int i = 0; i < points.Length; i++)
                tree.Add(points[i] = new AoiPoint(i + 1, 3, random.NextFloat2(0, 1024)));
            var actual = new List<AoiPoint>();
            for (int query = 0; query < 50; query++)
            {
                float2 center = random.NextFloat2(-50, 1074);
                float radius = random.NextFloat(0, 250);
                var expected = new List<int>();
                foreach (var point in points)
                    if (math.distancesq(center, point.Position) <= radius * radius) expected.Add(point.Id);
                tree.Query(center, radius, actual);
                Assert.That(Ids(actual), Is.EquivalentTo(expected), "Query " + query);
            }
        }

        [Test]
        public void ClearAllowsCapacityAndIdsToBeReusedWithoutOldPositions()
        {
            var tree = Tree(1);
            tree.Add(new AoiPoint(8, 1, new float2(100)));
            Assert.Throws<InvalidOperationException>(() => tree.Add(new AoiPoint(9, 1, new float2(50))));
            Assert.Throws<ArgumentException>(() => tree.Add(new AoiPoint(8, 2, new float2(50))));
            Assert.That(tree.TryGet(8, out var old), Is.True);
            Assert.That(old.Generation, Is.EqualTo(1));
            tree.Clear();
            Assert.That(tree.TryGet(8, out _), Is.False);
            tree.Add(new AoiPoint(8, 2, new float2(200)));
            Assert.That(tree.TryGet(8, out var next), Is.True);
            Assert.That(next.Generation, Is.EqualTo(2));
            var result = new List<AoiPoint>();
            tree.Query(new float2(100), 1, result);
            Assert.That(result, Is.Empty);
        }

        [Test]
        public void RejectsInvalidGeometryIdentityAndQueryBeforeChangingTheIndex()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiQuadtree(0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiQuadtree(0, 1024, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new AoiQuadtree(0, 1024, 2, 8));
            var tree = Tree();
            foreach (var point in new[] { new AoiPoint(0, 1, 0), new AoiPoint(1, 0, 0),
                new AoiPoint(1, 1, new float2(float.NaN)), new AoiPoint(1, 1, new float2(-1)),
                new AoiPoint(1, 1, new float2(1025)), new AoiPoint(1, 1, 0, height: float.PositiveInfinity) })
                Assert.Throws<ArgumentException>(() => tree.Add(point));
            Assert.That(tree.Count, Is.Zero);
            var result = new List<AoiPoint>();
            Assert.Throws<ArgumentOutOfRangeException>(() => tree.Query(0, -1, result));
            Assert.Throws<ArgumentOutOfRangeException>(() => tree.Query(new float2(float.NaN), 1, result));
            Assert.Throws<ArgumentNullException>(() => tree.Query(0, 1, null));
            tree.Query(0, 0, result);
            Assert.That(result, Is.Empty);
        }
        private static List<int> Ids(List<AoiPoint> points)
        {
            var ids = new List<int>();
            foreach (var point in points) ids.Add(point.Id);
            return ids;
        }
    }
}
