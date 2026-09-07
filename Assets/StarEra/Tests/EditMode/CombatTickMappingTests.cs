using NUnit.Framework;
using StarEra.Networking;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class CombatTickMappingTests
    {
        [TestCase(-256)] [TestCase(-1)] [TestCase(0)] [TestCase(1)] [TestCase(256)]
        public void MapsRelativeNetworkTicksWithoutAssumingMatchingClockOrigins(int delta)
        {
            var anchor = new NetworkTick(1000);
            var target = Shift(anchor, delta);
            Assert.That(CombatTickMapping.TryMap(500, anchor, target, out ulong tick), Is.True);
            Assert.That(tick, Is.EqualTo((ulong)(500 + delta)));
            Assert.That(anchor, Is.EqualTo(new NetworkTick(1000)), "Mapping must not mutate the anchor.");
        }

        [TestCase(-3)] [TestCase(3)]
        public void NetworkTickWrapDoesNotResetCombatTime(int delta)
        {
            var anchor = delta > 0 ? new NetworkTick(0x7ffffffe) : new NetworkTick(1);
            Assert.That(CombatTickMapping.TryMap(700, anchor, Shift(anchor, delta), out var tick), Is.True);
            Assert.That(tick, Is.EqualTo((ulong)(700 + delta)));
        }

        [TestCase(-257)] [TestCase(257)] [TestCase(100000)]
        public void RejectsTargetsOutsideTheBoundedMappingWindow(int delta)
        {
            var anchor = new NetworkTick(1000);
            Assert.That(CombatTickMapping.TryMap(500, anchor, Shift(anchor, delta), out var tick), Is.False);
            Assert.That(tick, Is.Zero);
        }

        [TestCase(true)] [TestCase(false)]
        public void InvalidNetworkAnchorsOrTargetsAreRejected(bool invalidAnchor)
        {
            Assert.That(CombatTickMapping.TryMap(500, invalidAnchor ? default : new NetworkTick(3),
                invalidAnchor ? new NetworkTick(3) : default, out var tick), Is.False);
            Assert.That(tick, Is.Zero);
        }

        [Test]
        public void SimulationTickCannotUnderflowOverflowOrBecomeZero()
        {
            var anchor = new NetworkTick(5);
            Assert.That(CombatTickMapping.TryMap(0, anchor, anchor, out var tick), Is.False);
            Assert.That(tick, Is.Zero);
            Assert.That(CombatTickMapping.TryMap(1, anchor, Shift(anchor, -1), out tick), Is.False);
            Assert.That(tick, Is.Zero);
            Assert.That(CombatTickMapping.TryMap(1, anchor, Shift(anchor, -2), out tick), Is.False);
            Assert.That(tick, Is.Zero);
            Assert.That(CombatTickMapping.TryMap(ulong.MaxValue, anchor, Shift(anchor, 1), out tick), Is.False);
            Assert.That(tick, Is.Zero);
            Assert.That(CombatTickMapping.TryMap(ulong.MaxValue - 1, anchor, Shift(anchor, 1), out tick), Is.True);
            Assert.That(tick, Is.EqualTo(ulong.MaxValue));
            Assert.That(CombatTickMapping.TryMap(257, anchor, Shift(anchor, -256), out tick), Is.True);
            Assert.That(tick, Is.EqualTo(1));
        }

        private static NetworkTick Shift(NetworkTick tick, int delta)
        {
            if (delta >= 0) tick.Add((uint)delta); else tick.Subtract((uint)-delta);
            return tick;
        }
    }
}
