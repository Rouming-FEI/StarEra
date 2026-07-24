using System;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkTimingTests
    {
        [Test]
        public void EmptyStatisticsReturnNaNInsteadOfZero()
            => Assert.That(double.IsNaN(TimingStats.NearestRank(Array.Empty<double>(), 0, 0.95)), Is.True);

        [TestCase(0.0, 7.0)]
        [TestCase(0.5, 7.0)]
        [TestCase(1.0, 7.0)]
        public void SingleSampleDefinesEveryQuantile(double quantile, double expected)
            => Assert.That(TimingStats.NearestRank(new[] { 7.0 }, 1, quantile), Is.EqualTo(expected));

        [TestCase(0.0, 10.0)]
        [TestCase(0.5, 20.0)]
        [TestCase(0.95, 40.0)]
        [TestCase(0.99, 40.0)]
        [TestCase(1.0, 40.0)]
        public void NearestRankUsesOnlyTheCountedPrefix(double quantile, double expected)
            => Assert.That(TimingStats.NearestRank(new[] { 30.0, 10.0, 40.0, 20.0, 999.0 },
                4, quantile), Is.EqualTo(expected));

        [TestCase(-0.1)]
        [TestCase(1.1)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void StatisticsRejectInvalidQuantiles(double quantile)
            => Assert.Throws<ArgumentOutOfRangeException>(() =>
                TimingStats.NearestRank(new[] { 1.0 }, 1, quantile));

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void StatisticsRejectNonFiniteSamplesRatherThanSilentlyFiltering(double invalid)
            => Assert.Throws<ArgumentException>(() =>
                TimingStats.NearestRank(new[] { 1.0, invalid }, 2, 0.5));

        [TestCase(-1)]
        [TestCase(2)]
        public void StatisticsRejectCountOutsideTheArray(int count)
            => Assert.Throws<ArgumentOutOfRangeException>(() =>
                TimingStats.NearestRank(new[] { 1.0 }, count, 0.5));

        [Test]
        public void StatisticsRequireAnArray()
            => Assert.Throws<ArgumentNullException>(() => TimingStats.NearestRank(null, 0, 0.5));

        [Test]
        public void LedgerStartsEmptyAndRejectsNonPositiveCapacity()
        {
            var ledger = new FtmLedger(2);
            Assert.That(ledger.Count, Is.Zero);
            Assert.That(ledger.DuplicateCount, Is.Zero);
            Assert.That(ledger.RevisionCount, Is.Zero);
            Assert.That(ledger.Overflow, Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => new FtmLedger(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new FtmLedger(-1));
        }

        [Test]
        public void LedgerRetainsLateOlderFramesInArrivalOrder()
        {
            var ledger = new FtmLedger(3);
            ledger.Ingest(Datum(300));
            ledger.Ingest(Datum(100));
            ledger.Ingest(Datum(200));
            Assert.That(ledger.Count, Is.EqualTo(3));
            Assert.That(ledger.Get(0).Start, Is.EqualTo(300ul));
            Assert.That(ledger.Get(1).Start, Is.EqualTo(100ul));
            Assert.That(ledger.Get(2).Start, Is.EqualTo(200ul));
        }

        [Test]
        public void LedgerCountsDuplicatesWithoutAddingRows()
        {
            var ledger = new FtmLedger(2);
            ledger.Ingest(Datum(100));
            ledger.Ingest(Datum(100));
            Assert.That(ledger.Count, Is.EqualTo(1));
            Assert.That(ledger.DuplicateCount, Is.EqualTo(1));
            Assert.That(ledger.RevisionCount, Is.Zero);
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void AValidDuplicateCompletesAnInvalidGpuValue(double invalid)
        {
            var ledger = new FtmLedger(1);
            var first = Datum(100, invalid);
            first.ReceiptFrame = 8;
            first.ReceiptQpc = 800;
            ledger.Ingest(first);
            var completion = Datum(100, 4);
            completion.ReceiptFrame = 12;
            completion.ReceiptQpc = 1200;
            ledger.Ingest(completion);
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(4));
            Assert.That(ledger.Get(0).ReceiptFrame, Is.EqualTo(8));
            Assert.That(ledger.Get(0).ReceiptQpc, Is.EqualTo(800));
            Assert.That(ledger.Count, Is.EqualTo(1));
            Assert.That(ledger.DuplicateCount, Is.EqualTo(1));
            Assert.That(ledger.RevisionCount, Is.EqualTo(1));
            Assert.That(ledger.Overflow, Is.False);
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidDuplicatesDoNotReplaceAnAlreadyValidGpuValue(double invalid)
        {
            var ledger = new FtmLedger(1);
            ledger.Ingest(Datum(100, 4));
            ledger.Ingest(Datum(100, invalid));
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(4));
            Assert.That(ledger.RevisionCount, Is.Zero);
        }

        [Test]
        public void LedgerKeepsTheFirstValidValueOnConflictingDuplicates()
        {
            var ledger = new FtmLedger(1);
            ledger.Ingest(Datum(100, 4));
            ledger.Ingest(Datum(100, 9));
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(4));
            Assert.That(ledger.DuplicateCount, Is.EqualTo(1));
            Assert.That(ledger.RevisionCount, Is.Zero);
        }

        [Test]
        public void LedgerCompletesInvalidCpuFieldsOnceAndPreservesValidZeroPresentWait()
        {
            var ledger = new FtmLedger(1);
            var first = Datum(100, 0);
            first.CpuMs = double.NaN;
            first.MainMs = double.PositiveInfinity;
            first.PresentMs = 0;
            first.RenderMs = -1;
            ledger.Ingest(first);
            ledger.Ingest(new FtmDatum(100, 12, 8, 3, 6, 4, 9, 900));
            Assert.That(ledger.Get(0).CpuMs, Is.EqualTo(12));
            Assert.That(ledger.Get(0).MainMs, Is.EqualTo(8));
            Assert.That(ledger.Get(0).PresentMs, Is.Zero);
            Assert.That(ledger.Get(0).RenderMs, Is.EqualTo(6));
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(4));
            Assert.That(ledger.RevisionCount, Is.EqualTo(1));
        }

        [Test]
        public void LedgerPreservesRawInvalidMetricsForDiagnostics()
        {
            var ledger = new FtmLedger(1);
            var first = new FtmDatum(100, double.NaN, double.PositiveInfinity,
                -1, double.NegativeInfinity, -2, 9, 900);
            ledger.Ingest(first);
            Assert.That(double.IsNaN(ledger.Get(0).CpuMs), Is.True);
            Assert.That(ledger.Get(0).MainMs, Is.EqualTo(double.PositiveInfinity));
            Assert.That(ledger.Get(0).PresentMs, Is.EqualTo(-1));
            Assert.That(ledger.Get(0).RenderMs, Is.EqualTo(double.NegativeInfinity));
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(-2));
        }

        [Test]
        public void LedgerOverflowIsStickyAndDoesNotPreventCompletingAnExistingRow()
        {
            var ledger = new FtmLedger(1);
            ledger.Ingest(Datum(100, 0));
            ledger.Ingest(Datum(200));
            Assert.That(ledger.Overflow, Is.True);
            Assert.That(ledger.Count, Is.EqualTo(1));
            ledger.Ingest(Datum(100, 5));
            Assert.That(ledger.Overflow, Is.True);
            Assert.That(ledger.Get(0).Start, Is.EqualTo(100ul));
            Assert.That(ledger.Get(0).GpuMs, Is.EqualTo(5));
            Assert.That(ledger.DuplicateCount, Is.EqualTo(1));
            Assert.That(ledger.RevisionCount, Is.EqualTo(1));
        }

        [Test]
        public void LedgerRejectsZeroTimestampAndOutOfRangeReads()
        {
            var ledger = new FtmLedger(1);
            Assert.Throws<ArgumentOutOfRangeException>(() => ledger.Ingest(Datum(0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => ledger.Get(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => ledger.Get(0));
        }

        [Test]
        public void MapperMatchesTheSameNativeFrameForWarmSampleAndDrainEntries()
        {
            var frames = new[] { new FrameMark(10, 150, false), new FrameMark(11, 250, true),
                new FrameMark(12, 350, false) };
            var timings = new[] { Datum(100), Datum(200), Datum(300), Datum(400) };
            var matches = new FtmMatch[3];
            FtmFrameMapper.Map(frames, frames.Length, timings, timings.Length, 1000, 1000, matches);
            for (int i = 0; i < matches.Length; i++)
            {
                Assert.That(matches[i].FrameSequence, Is.EqualTo(10 + i));
                Assert.That(matches[i].Status, Is.EqualTo(FtmMatchStatus.Unique));
                Assert.That(timings[matches[i].TimingIndex].Start, Is.EqualTo((ulong)(100 + 100 * i)));
            }
        }

        [TestCase(100L, 100ul)]
        [TestCase(199L, 100ul)]
        [TestCase(200L, 200ul)]
        public void MapperUsesHalfOpenNativeFrameIntervals(long entry, ulong expectedStart)
        {
            var timings = new[] { Datum(100), Datum(200), Datum(300) };
            var match = MatchOne(entry, timings);
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(timings[match.TimingIndex].Start, Is.EqualTo(expectedStart));
        }

        [Test]
        public void MapperRequiresAPredecessorBeforeTheFirstSampleEntry()
        {
            var match = MatchOne(99, new[] { Datum(100), Datum(200) });
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Missing));
            Assert.That(match.TimingIndex, Is.EqualTo(-1));
        }

        [TestCase(200L)]
        [TestCase(250L)]
        public void MapperRequiresASuccessorToCloseTheFinalSampleFrame(long entry)
        {
            var match = MatchOne(entry, new[] { Datum(100), Datum(200) });
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.NoSuccessor));
            Assert.That(match.TimingIndex, Is.EqualTo(-1));
        }

        [Test]
        public void DrainSuccessorMakesThePreviouslyUnclosedSampleFrameUnique()
        {
            var match = MatchOne(250, new[] { Datum(100), Datum(200), Datum(300) });
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
        }

        [Test]
        public void MissingNativeBoundaryMakesAllEntriesInTheGapAmbiguous()
        {
            var frames = new[] { new FrameMark(1, 150, false), new FrameMark(2, 250, true) };
            var matches = new FtmMatch[2];
            FtmFrameMapper.Map(frames, 2, new[] { Datum(100), Datum(300) }, 2, 1000, 1000, matches);
            Assert.That(matches[0].Status, Is.EqualTo(FtmMatchStatus.Ambiguous));
            Assert.That(matches[1].Status, Is.EqualTo(FtmMatchStatus.Ambiguous));
            Assert.That(matches[0].TimingIndex, Is.EqualTo(-1));
            Assert.That(matches[1].TimingIndex, Is.EqualTo(-1));
        }

        [Test]
        public void AnEmptyNativeIntervalDoesNotShiftTheNextManagedFrame()
        {
            var timings = new[] { Datum(100), Datum(200), Datum(300), Datum(400) };
            var match = MatchOne(350, timings);
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(timings[match.TimingIndex].Start, Is.EqualTo(300ul));
        }

        [Test]
        public void MapperSortsLateAndReverseNativeRowsWithoutAssumingReceiptOrder()
        {
            var timings = new[] { Datum(300), Datum(100), Datum(200) };
            var match = MatchOne(150, timings);
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(timings[match.TimingIndex].Start, Is.EqualTo(100ul));
        }

        [Test]
        public void MapperConvertsClockUnitsWithoutRequiringEqualFrequencies()
        {
            var match = MatchOne(1500, new[] { Datum(1000000), Datum(2000000) }, 1000, 1000000);
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
        }

        [Test]
        public void MapperKeepsAdjacentTicksDistinctAboveDoubleIntegerPrecision()
        {
            const ulong start = 9007199254740992ul;
            var timings = new[] { Datum(start), Datum(start + 1), Datum(start + 2) };
            var match = MatchOne((long)start + 1, timings);
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(timings[match.TimingIndex].Start, Is.EqualTo(start + 1));
        }

        [Test]
        public void InvalidCpuAndGpuMetricsDoNotDestroyTimestampIdentity()
        {
            var first = Datum(100, double.NaN);
            first.CpuMs = double.PositiveInfinity;
            var match = MatchOne(150, new[] { first, Datum(200) });
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Unique));
        }

        [Test]
        public void MapperUsesOnlyCountedPrefixesAndLeavesDestinationTailUntouched()
        {
            var frames = new[] { new FrameMark(7, 150, true), new FrameMark(8, 150, true) };
            var timings = new[] { Datum(100), Datum(200), Datum(0) };
            var matches = new[] { default(FtmMatch), new FtmMatch(999, -1, FtmMatchStatus.Missing) };
            FtmFrameMapper.Map(frames, 1, timings, 2, 1000, 1000, matches);
            Assert.That(matches[0].FrameSequence, Is.EqualTo(7));
            Assert.That(matches[0].Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(matches[1].FrameSequence, Is.EqualTo(999));
        }

        [Test]
        public void MapperReportsMissingWhenNoNativeTimingExists()
        {
            var match = MatchOne(150, Array.Empty<FtmDatum>());
            Assert.That(match.Status, Is.EqualTo(FtmMatchStatus.Missing));
            Assert.That(match.TimingIndex, Is.EqualTo(-1));
        }

        [TestCase(0L)]
        [TestCase(-1L)]
        public void MapperRejectsNonPositiveQpcFrequency(long frequency)
            => Assert.Throws<ArgumentOutOfRangeException>(() =>
                MatchOne(150, new[] { Datum(100), Datum(200) }, frequency));

        [Test]
        public void MapperRejectsZeroFtmFrequency()
            => Assert.Throws<ArgumentOutOfRangeException>(() =>
                MatchOne(150, new[] { Datum(100), Datum(200) }, 1000, 0));

        [Test]
        public void MapperRejectsInvalidNativeKeysRatherThanInventingAnInterval()
        {
            Assert.Throws<ArgumentException>(() => MatchOne(150, new[] { Datum(0), Datum(200) }));
            Assert.Throws<ArgumentException>(() =>
                MatchOne(150, new[] { Datum(100), Datum(100), Datum(200) }));
        }

        [Test]
        public void MapperRejectsInsufficientOutputCapacity()
            => Assert.Throws<ArgumentException>(() => FtmFrameMapper.Map(
                new[] { new FrameMark(7, 150, true) }, 1,
                new[] { Datum(100), Datum(200) }, 2, 1000, 1000, Array.Empty<FtmMatch>()));

        [Test]
        public void MapperRejectsCountOutsideItsInputArray()
        {
            var frames = new[] { new FrameMark(7, 150, true) };
            var timings = new[] { Datum(100), Datum(200) };
            var matches = new FtmMatch[2];
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                FtmFrameMapper.Map(frames, 2, timings, 2, 1000, 1000, matches));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                FtmFrameMapper.Map(frames, 1, timings, 3, 1000, 1000, matches));
        }

        [Test]
        public void PreallocatedMapperClearsOnlyTheUsedOccupancyPrefixOnEveryCall()
        {
            var frames = new[] { new FrameMark(7, 150, true) };
            var timings = new[] { Datum(100), Datum(200) };
            var matches = new FtmMatch[1];
            var occupants = new[] { int.MaxValue, -5, 77 };
            FtmFrameMapper.Map(frames, 1, timings, 2, 1000, 1000, matches, occupants);
            Assert.That(matches[0].Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(occupants, Is.EqualTo(new[] { 1, 0, 77 }));
            occupants[0] = 999;
            FtmFrameMapper.Map(frames, 1, timings, 2, 1000, 1000, matches, occupants);
            Assert.That(matches[0].Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(occupants, Is.EqualTo(new[] { 1, 0, 77 }));
        }

        [Test]
        public void PreallocatedMapperRejectsMissingOrInsufficientOccupancyScratch()
        {
            var frames = new[] { new FrameMark(7, 150, true) };
            var timings = new[] { Datum(100), Datum(200) };
            var matches = new FtmMatch[1];
            Assert.Throws<ArgumentNullException>(() =>
                FtmFrameMapper.Map(frames, 1, timings, 2, 1000, 1000, matches, null));
            Assert.Throws<ArgumentException>(() =>
                FtmFrameMapper.Map(frames, 1, timings, 2, 1000, 1000, matches, new int[1]));
        }

        [Test]
        public void PreallocatedMapperRetainsExistingParameterValidationPriority()
        {
            var frames = new[] { new FrameMark(7, 150, true) };
            var timings = new[] { Datum(100), Datum(200) };
            var matches = new FtmMatch[1];
            var frequencyError = Assert.Throws<ArgumentOutOfRangeException>(() =>
                FtmFrameMapper.Map(frames, 1, timings, 2, 0, 1000, matches, Array.Empty<int>()));
            Assert.That(frequencyError.ParamName, Is.EqualTo("qpcFreq"));
            var frameError = Assert.Throws<ArgumentNullException>(() =>
                FtmFrameMapper.Map(null, 1, timings, 2, 1000, 1000, matches, null));
            Assert.That(frameError.ParamName, Is.EqualTo("frames"));
        }

        [Test]
        public void PreallocatedMapperKeepsExactIntegerTickBoundaries()
        {
            const ulong start = 9007199254740992ul;
            var timings = new[] { Datum(start), Datum(start + 1), Datum(start + 2) };
            var matches = new FtmMatch[1];
            FtmFrameMapper.Map(new[] { new FrameMark(7, (long)start + 1, true) }, 1,
                timings, 3, 997, 997, matches, new int[3]);
            Assert.That(matches[0].Status, Is.EqualTo(FtmMatchStatus.Unique));
            Assert.That(timings[matches[0].TimingIndex].Start, Is.EqualTo(start + 1));
        }

        [TestCase(0, 10.0)]
        [TestCase(1, 8.0)]
        [TestCase(2, 5.0)]
        public void ZeroCpuMainOrRenderTimeMustBeCompletedWithoutReplacingReceiptOrZeroPresent(
            int field, double expected)
        {
            var ledger = new FtmLedger(1);
            var first = Datum(100);
            if (field == 0) first.CpuMs = 0;
            else if (field == 1) first.MainMs = 0;
            else first.RenderMs = 0;
            first.ReceiptFrame = 4;
            first.ReceiptQpc = 400;
            ledger.Ingest(first);
            var completion = Datum(100);
            completion.PresentMs = 7;
            completion.ReceiptFrame = 11;
            completion.ReceiptQpc = 1100;
            ledger.Ingest(completion);
            FtmDatum actual = ledger.Get(0);
            Assert.That(field == 0 ? actual.CpuMs : field == 1 ? actual.MainMs : actual.RenderMs,
                Is.EqualTo(expected));
            Assert.That(actual.PresentMs, Is.Zero);
            Assert.That(actual.ReceiptFrame, Is.EqualTo(4));
            Assert.That(actual.ReceiptQpc, Is.EqualTo(400));
            Assert.That(ledger.RevisionCount, Is.EqualTo(1));
            Assert.That(ledger.Count, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(31)]
        [TestCase(32)]
        [TestCase(127)]
        public void NativePrefixSortHandlesReverseOrderAndHeapBoundarySizes(int count)
        {
            var starts = new ulong[count];
            for (int i = 0; i < count; i++) starts[i] = (ulong)(count - i) * 17;
            AssertNativePrefixSort(starts);
        }

        [TestCase(424242)]
        [TestCase(20261021)]
        [TestCase(8675309)]
        public void NativePrefixSortMatchesAnIndependentOracleForSeededPermutations(int seed)
        {
            var starts = new ulong[127];
            for (int i = 0; i < starts.Length; i++) starts[i] = (ulong)i * 17 + 1;
            var random = new System.Random(seed);
            for (int i = starts.Length - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                ulong value = starts[i];
                starts[i] = starts[other];
                starts[other] = value;
            }
            AssertNativePrefixSort(starts);
        }

        [Test]
        public void NativePrefixSortKeepsUnsignedLargeKeysAndTheirRawPayloadsTogether()
            => AssertNativePrefixSort(new[] { ulong.MaxValue, 1ul, (1ul << 63) + 1,
                (ulong)long.MaxValue, (1ul << 53) + 3, ulong.MaxValue - 1, 2ul });

        private static void AssertNativePrefixSort(ulong[] starts)
        {
            var timings = new FtmDatum[starts.Length + 2];
            for (int i = 0; i < starts.Length; i++) timings[i] = TaggedDatum(starts[i], i);
            // Invalid zero and small keys outside the prefix must never move into its sorted range.
            timings[starts.Length] = TaggedDatum(0, 501);
            timings[starts.Length + 1] = TaggedDatum(2, 502);
            var before = (FtmDatum[])timings.Clone();
            var expected = (ulong[])starts.Clone();
            Array.Sort(expected);
            FtmFrameMapper.Map(Array.Empty<FrameMark>(), 0, timings, starts.Length,
                1000, 1000, Array.Empty<FtmMatch>(), new int[starts.Length]);
            for (int i = 0; i < starts.Length; i++)
                AssertRawTiming(before[Array.IndexOf(starts, expected[i])], timings[i]);
            AssertRawTiming(before[starts.Length], timings[starts.Length]);
            AssertRawTiming(before[starts.Length + 1], timings[starts.Length + 1]);
        }

        private static FtmDatum TaggedDatum(ulong start, int tag)
            => new FtmDatum(start, tag + 0.125,
                tag % 2 == 0 ? tag + 0.25 : BitConverter.Int64BitsToDouble(long.MinValue),
                tag + 0.375, tag + 0.5,
                BitConverter.Int64BitsToDouble(0x7ff8000000000001L + tag), tag * 17L + 1, tag * 1000L + 5);

        private static void AssertRawTiming(FtmDatum expected, FtmDatum actual)
        {
            Assert.That(actual.Start, Is.EqualTo(expected.Start));
            Assert.That(BitConverter.DoubleToInt64Bits(actual.CpuMs), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected.CpuMs)));
            Assert.That(BitConverter.DoubleToInt64Bits(actual.MainMs), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected.MainMs)));
            Assert.That(BitConverter.DoubleToInt64Bits(actual.PresentMs), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected.PresentMs)));
            Assert.That(BitConverter.DoubleToInt64Bits(actual.RenderMs), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected.RenderMs)));
            Assert.That(BitConverter.DoubleToInt64Bits(actual.GpuMs), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected.GpuMs)));
            Assert.That(actual.ReceiptFrame, Is.EqualTo(expected.ReceiptFrame));
            Assert.That(actual.ReceiptQpc, Is.EqualTo(expected.ReceiptQpc));
        }

        private static FtmDatum Datum(ulong start, double gpu = 3)
            => new FtmDatum(start, 10, 8, 0, 5, gpu, 9, 900);

        private static FtmMatch MatchOne(long entry, FtmDatum[] timings,
            long qpcFrequency = 1000, ulong ftmFrequency = 1000)
        {
            var matches = new FtmMatch[1];
            FtmFrameMapper.Map(new[] { new FrameMark(7, entry, true) }, 1,
                timings, timings.Length, qpcFrequency, ftmFrequency, matches);
            return matches[0];
        }
    }
}
