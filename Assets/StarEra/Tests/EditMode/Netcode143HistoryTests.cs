using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarEra.Networking;
using Unity.Entities;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class Netcode143HistoryTests
    {
        [Test]
        public void SlotHeaderReadsLittleEndianWithoutModifyingBuffer()
        {
            using var world = new World("HistoryHeaderTest");
            var buffer = world.EntityManager.AddBuffer<SnapshotDataBuffer>(world.EntityManager.CreateEntity());
            buffer.ResizeUninitialized(16);
            for (int index = 0; index < 16; index++) buffer[index] = new SnapshotDataBuffer();
            uint raw = new NetworkTick(0x12345678).SerializedData;
            for (int index = 0; index < 4; index++) buffer[8 + index] = new SnapshotDataBuffer { Value = (byte)(raw >> (8 * index)) };
            Assert.That(Netcode143SnapshotHistory.TryGetTick(new SnapshotData { SnapshotSize = 8, LatestIndex = 1 }, buffer, 1, out var tick), Is.True);
            Assert.That(tick.SerializedData, Is.EqualTo(raw));
            Assert.That(buffer[8].Value, Is.EqualTo((byte)raw));
            Assert.That(Netcode143SnapshotHistory.TryGetTick(new SnapshotData { SnapshotSize = 8, LatestIndex = 1 }, buffer, 0, out _), Is.False);
        }

        [TestCase(0, 0, 0, 8)] [TestCase(2, 0, 0, 8)] [TestCase(6, 0, 0, 12)]
        [TestCase(8, -1, 0, 16)] [TestCase(8, 2, 0, 16)] [TestCase(8, 1, 2, 16)]
        [TestCase(8, 1, -1, 16)] [TestCase(8, 1, 0, 15)] [TestCase(8, 1, 0, 520)]
        public void MalformedOrOutOfRangeLayoutIsRejected(int size, int latest, int slot, int length)
        {
            using var world = new World("InvalidHistoryHeader");
            var buffer = world.EntityManager.AddBuffer<SnapshotDataBuffer>(world.EntityManager.CreateEntity());
            buffer.ResizeUninitialized(length);
            for (int index = 0; index < length; index++) buffer[index] = new SnapshotDataBuffer { Value = 1 };
            Assert.That(Netcode143SnapshotHistory.TryGetTick(new SnapshotData { SnapshotSize = size, LatestIndex = latest },
                buffer, slot, out var tick), Is.False);
            Assert.That(tick.IsValid, Is.False);
        }

        [Test]
        public void FractionUsesFrameworkEndTickConventionAcrossWrap()
        {
            var anchor = new NetworkTick(0x7ffffffe);
            var render = anchor;
            render.Add(3);
            Assert.That(Netcode143SnapshotHistory.RelativeRenderTime(render, 0.25f, anchor), Is.EqualTo(2.25));
            Assert.That(Netcode143SnapshotHistory.RelativeRenderTime(render, 1, anchor), Is.EqualTo(3));
            render = anchor;
            render.Subtract(2);
            Assert.That(Netcode143SnapshotHistory.RelativeRenderTime(render, 0.5f, anchor), Is.EqualTo(-2.5));
        }

        [TestCase(0f)] [TestCase(1.01f)] [TestCase(float.NaN)]
        public void InvalidRenderTimelineIsRejected(float fraction)
            => Assert.That(double.IsNaN(Netcode143SnapshotHistory.RelativeRenderTime(new NetworkTick(1), fraction, new NetworkTick(1))), Is.True);

        [Test]
        public void LayoutAdapterRemainsBoundToInstalledManifestVersion()
        {
            string path = Path.Combine(UnityEngine.Application.dataPath, "../Packages/manifest.json");
            var version = Regex.Match(File.ReadAllText(path), "\"com.unity.netcode\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
            Assert.That(version, Is.EqualTo(Netcode143SnapshotHistory.PackageVersion), "Package upgrade requires revalidating the private slot header adapter.");
        }
    }
}
