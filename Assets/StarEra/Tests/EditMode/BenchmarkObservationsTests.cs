using System;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkObservationsTests
    {
        [Test]
        public void ConstructorRequiresANonNullEmptyBuffer()
        {
            Assert.Throws<ArgumentNullException>(() => new FtmObservationLog(null));
            var rows = new RawBuffer<FtmDatum>(2);
            rows.TryAdd(Datum(1));
            Assert.Throws<ArgumentException>(() => new FtmObservationLog(rows));
        }

        [Test]
        public void ObserverKeepsTheSuppliedFixedBufferAndStartsWithZeroCounts()
        {
            var rows = new RawBuffer<FtmDatum>(2);
            var log = new FtmObservationLog(rows);
            Assert.That(log.Rows, Is.SameAs(rows));
            Assert.That(log.Rows.Count, Is.Zero);
            Assert.That(log.DuplicateCount, Is.Zero);
            Assert.That(log.RevisionCount, Is.Zero);
        }

        [Test]
        public void RepeatingSixtyFourRawRowsForThreeThousandQueriesDoesNotConsumeMoreRows()
        {
            var rows = new RawBuffer<FtmDatum>(64);
            var original = rows.Items;
            var log = new FtmObservationLog(rows);
            for (ulong key = 1; key <= 64; key++) Assert.That(log.Record(Datum(key)), Is.True);
            bool appendedDuplicate = false;
            for (int query = 1; query <= 3000; query++)
                for (ulong key = 1; key <= 64; key++)
                    appendedDuplicate |= log.Record(Datum(key, query + 1, (query + 1) * 100));
            Assert.That(appendedDuplicate, Is.False);
            Assert.That(rows.Count, Is.EqualTo(64));
            Assert.That(rows.Items, Is.SameAs(original));
            Assert.That(rows.Overflow, Is.False);
            Assert.That(log.DuplicateCount, Is.EqualTo(192000));
            Assert.That(log.RevisionCount, Is.Zero);
            for (int row = 0; row < 64; row++)
            {
                Assert.That(log.Occurrences(row), Is.EqualTo(3001));
                Assert.That(log.LastReceiptFrame(row), Is.EqualTo(3001));
                Assert.That(log.LastReceiptQpc(row), Is.EqualTo(300100));
                Assert.That(rows.Get(row).ReceiptFrame, Is.EqualTo(1));
                Assert.That(rows.Get(row).ReceiptQpc, Is.EqualTo(100));
            }
        }

        [Test]
        public void InvalidZeroIdentityAndEveryRawRevisionRemainInArrivalOrder()
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(4));
            var invalid = new FtmDatum(0, double.NegativeInfinity, double.NaN,
                -1, double.PositiveInfinity, 0, 1, 100);
            var valid = Datum(0, 2, 200);
            var conflict = valid;
            conflict.GpuMs = 9;
            conflict.ReceiptFrame = 3;
            conflict.ReceiptQpc = 300;
            Assert.That(log.Record(invalid), Is.True);
            Assert.That(log.Record(valid), Is.True);
            Assert.That(log.Record(conflict), Is.True);
            Assert.That(log.Rows.Count, Is.EqualTo(3));
            Assert.That(log.Rows.Get(0).Start, Is.Zero);
            Assert.That(log.Rows.Get(0).CpuMs, Is.EqualTo(double.NegativeInfinity));
            Assert.That(double.IsNaN(log.Rows.Get(0).MainMs), Is.True);
            Assert.That(log.Rows.Get(0).GpuMs, Is.Zero);
            Assert.That(log.Rows.Get(1).GpuMs, Is.EqualTo(3));
            Assert.That(log.Rows.Get(2).GpuMs, Is.EqualTo(9));
            Assert.That(log.RevisionCount, Is.EqualTo(2));
            Assert.That(log.DuplicateCount, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void ChangingAnyRawDurationAppendsANewObservation(int metric)
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(2));
            var changed = Datum(1);
            switch (metric)
            {
                case 0: changed.CpuMs = -20; break;
                case 1: changed.MainMs = -20; break;
                case 2: changed.PresentMs = -20; break;
                case 3: changed.RenderMs = -20; break;
                default: changed.GpuMs = -20; break;
            }
            Assert.That(log.Record(Datum(1)), Is.True);
            Assert.That(log.Record(changed), Is.True);
            Assert.That(log.Rows.Count, Is.EqualTo(2));
            Assert.That(log.RevisionCount, Is.EqualTo(1));
        }

        [Test]
        public void EqualNanBitsAreDuplicatesButDifferentNanPayloadsAreRawChanges()
        {
            const long firstBits = 0x7ff8000000000001L;
            const long secondBits = 0x7ff8000000000002L;
            var first = Datum(1);
            first.GpuMs = BitConverter.Int64BitsToDouble(firstBits);
            var second = first;
            second.GpuMs = BitConverter.Int64BitsToDouble(secondBits);
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(2));
            Assert.That(log.Record(first), Is.True);
            Assert.That(log.Record(first), Is.False);
            Assert.That(log.Record(second), Is.True);
            Assert.That(log.DuplicateCount, Is.EqualTo(1));
            Assert.That(log.RevisionCount, Is.EqualTo(1));
            Assert.That(BitConverter.DoubleToInt64Bits(log.Rows.Get(0).GpuMs), Is.EqualTo(firstBits));
            Assert.That(BitConverter.DoubleToInt64Bits(log.Rows.Get(1).GpuMs), Is.EqualTo(secondBits));
        }

        [Test]
        public void PositiveAndNegativeZeroHaveDifferentRawPayloads()
        {
            var positive = Datum(1);
            positive.PresentMs = 0;
            var negative = positive;
            negative.PresentMs = BitConverter.Int64BitsToDouble(long.MinValue);
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(2));
            Assert.That(log.Record(positive), Is.True);
            Assert.That(log.Record(negative), Is.True);
            Assert.That(log.RevisionCount, Is.EqualTo(1));
            Assert.That(BitConverter.DoubleToInt64Bits(log.Rows.Get(0).PresentMs), Is.Zero);
            Assert.That(BitConverter.DoubleToInt64Bits(log.Rows.Get(1).PresentMs), Is.EqualTo(long.MinValue));
        }

        [Test]
        public void ReceiptChangesUpdateStatisticsWithoutOverwritingTheOriginalObservation()
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(1));
            Assert.That(log.Record(Datum(1, 8, 800)), Is.True);
            Assert.That(log.Record(Datum(1, 12, 1200)), Is.False);
            Assert.That(log.Rows.Get(0).ReceiptFrame, Is.EqualTo(8));
            Assert.That(log.Rows.Get(0).ReceiptQpc, Is.EqualTo(800));
            Assert.That(log.LastReceiptFrame(0), Is.EqualTo(12));
            Assert.That(log.LastReceiptQpc(0), Is.EqualTo(1200));
            Assert.That(log.Occurrences(0), Is.EqualTo(2));
            Assert.That(log.Rows.Overflow, Is.False);
        }

        [Test]
        public void ReappearingOlderPayloadIsANewRevisionOfTheLatestState()
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(3));
            var changed = Datum(1);
            changed.GpuMs = 7;
            Assert.That(log.Record(Datum(1)), Is.True);
            Assert.That(log.Record(changed), Is.True);
            Assert.That(log.Record(Datum(1, 3, 300)), Is.True);
            Assert.That(log.Rows.Count, Is.EqualTo(3));
            Assert.That(log.RevisionCount, Is.EqualTo(2));
            Assert.That(log.DuplicateCount, Is.Zero);
            Assert.That(log.Occurrences(0), Is.EqualTo(1));
            Assert.That(log.Occurrences(2), Is.EqualTo(1));
        }

        [Test]
        public void OverflowPreservesRowsAndStillCountsExistingIdenticalPayloads()
        {
            var rows = new RawBuffer<FtmDatum>(1);
            var original = rows.Items;
            var log = new FtmObservationLog(rows);
            Assert.That(log.Record(Datum(1)), Is.True);
            Assert.That(log.Record(Datum(2, 2, 200)), Is.False);
            Assert.That(rows.Overflow, Is.True);
            Assert.That(log.Record(Datum(1, 3, 300)), Is.False);
            Assert.That(rows.Items, Is.SameAs(original));
            Assert.That(rows.Count, Is.EqualTo(1));
            Assert.That(rows.Get(0).Start, Is.EqualTo(1ul));
            Assert.That(rows.Get(0).ReceiptFrame, Is.EqualTo(1));
            Assert.That(log.LastReceiptFrame(0), Is.EqualTo(3));
            Assert.That(log.Occurrences(0), Is.EqualTo(2));
            Assert.That(log.DuplicateCount, Is.EqualTo(1));
            Assert.That(log.RevisionCount, Is.Zero);
        }

        [Test]
        public void FailedRevisionDoesNotReplaceTheLastAcceptedRawState()
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(1));
            var changed = Datum(1, 2, 200);
            changed.GpuMs = 7;
            Assert.That(log.Record(Datum(1)), Is.True);
            Assert.That(log.Record(changed), Is.False);
            Assert.That(log.Rows.Overflow, Is.True);
            Assert.That(log.Record(Datum(1, 3, 300)), Is.False);
            Assert.That(log.DuplicateCount, Is.EqualTo(1));
            Assert.That(log.RevisionCount, Is.Zero);
            Assert.That(log.Rows.Get(0).GpuMs, Is.EqualTo(3));
            Assert.That(log.LastReceiptQpc(0), Is.EqualTo(300));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(int.MaxValue)]
        public void RowStatisticsRejectIndicesOutsideTheCountedPrefix(int index)
        {
            var log = new FtmObservationLog(new RawBuffer<FtmDatum>(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => log.LastReceiptFrame(index));
            Assert.Throws<ArgumentOutOfRangeException>(() => log.LastReceiptQpc(index));
            Assert.Throws<ArgumentOutOfRangeException>(() => log.Occurrences(index));
        }

        private static FtmDatum Datum(ulong start, long receiptFrame = 1, long receiptQpc = 100)
            => new FtmDatum(start, 10, 8, 0, 5, 3, receiptFrame, receiptQpc);
    }
}
