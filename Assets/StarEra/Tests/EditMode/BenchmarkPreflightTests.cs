using System;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkPreflightTests
    {
        [Test]
        public void CompleteIrregularMarkerPatternVerifiesTheSyntheticClockRelation()
        {
            var proof = new ClockHistory().Verify();
            Assert.That(proof.verified, Is.True);
            Assert.That(proof.markers, Is.EqualTo(6));
            Assert.That(proof.matched, Is.EqualTo(6));
            Assert.That(proof.minimumBoundaryMarginUs, Is.EqualTo(2000).Within(0.001));
        }

        [Test]
        public void WholeClockOffsetLargerThanAnyNativeFrameIsNotAutomaticallyFitted()
        {
            var history = new ClockHistory();
            for (int i = 0; i < history.timings.Length; i++)
                history.timings[i].Start += 10000000ul;
            history.Map();
            AssertRejected(history.Verify());
        }

        [Test]
        public void APositiveButIncorrectFrequencyCannotBeFittedAway()
        {
            var history = new ClockHistory();
            history.ftmFrequency *= 2;
            history.Map();
            AssertRejected(history.Verify());
        }

        [Test]
        public void MarkerMappedToAnAdjacentSourceFrameFailsTheStallCoverageCheck()
        {
            var history = new ClockHistory();
            history.matches[20].TimingIndex++;
            AssertRejected(history.Verify());
        }

        [Test]
        public void MissingMarkerAndMissingMarkerFrameBothFail()
        {
            var history = new ClockHistory();
            AssertRejected(history.Verify(5));
            history.matches[20] = new FtmMatch(20, -1, FtmMatchStatus.Missing);
            AssertRejected(history.Verify());
        }

        [Test]
        public void FixedMarkerSequenceAndRequestedDurationsCannotBeSubstituted()
        {
            var history = new ClockHistory();
            history.markers[1].FrameSequence = 28;
            AssertRejected(history.Verify());
            history = new ClockHistory();
            history.markers[1].RequestedMs = 60;
            AssertRejected(history.Verify());
        }

        [Test]
        public void DuplicateMarkersCannotStandInForTheCompletePattern()
        {
            var history = new ClockHistory();
            history.markers[1] = history.markers[0];
            AssertRejected(history.Verify());
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        [TestCase(-1.0)]
        public void MarkerMainThreadTimeMustBeFiniteAndValid(double mainMs)
        {
            var history = new ClockHistory();
            history.timings[20].MainMs = mainMs;
            AssertRejected(history.Verify());
        }

        [TestCase(62.0, false)]
        [TestCase(63.5, true)]
        public void MarkerMainThreadEndAllowsAtMostTwoMillisecondsOfFieldError(double mainMs, bool valid)
        {
            var history = new ClockHistory();
            history.timings[20].MainMs = mainMs;
            Assert.That(history.Verify().verified, Is.EqualTo(valid));
        }

        [TestCase(57000L, false)]
        [TestCase(58000L, true)]
        public void ActualQpcStallMustReachRequestedDurationWithinTwoMilliseconds(long duration, bool valid)
        {
            var history = new ClockHistory();
            history.markers[0].EndQpc = history.markers[0].StartQpc + duration;
            Assert.That(history.Verify().verified, Is.EqualTo(valid));
        }

        [Test]
        public void ReversedStallEndpointsFailInsteadOfProducingNegativeDuration()
        {
            var history = new ClockHistory();
            history.markers[0].EndQpc = history.markers[0].StartQpc - 1;
            AssertRejected(history.Verify());
        }

        [TestCase(-2L, false)]
        [TestCase(-1L, true)]
        public void ReceiptCannotPrecedeNativeStartByMoreThanOneMicrosecond(long offset, bool valid)
        {
            var history = new ClockHistory();
            history.timings[20].ReceiptQpc = (long)(history.timings[20].Start / 10) + offset;
            Assert.That(history.Verify().verified, Is.EqualTo(valid));
        }

        [TestCase(0L, false)]
        [TestCase(1L, true)]
        public void SampleEntryNeedsAtLeastOneMicrosecondFromTheNativeStart(long margin, bool valid)
        {
            var history = new ClockHistory();
            history.frames[84].EntryQpc = (long)(history.timings[84].Start / 10) + margin;
            Assert.That(history.Verify().verified, Is.EqualTo(valid));
        }

        [TestCase(0L, false)]
        [TestCase(1L, true)]
        public void SampleEntryNeedsAtLeastOneMicrosecondFromTheNativeSuccessor(long margin, bool valid)
        {
            var history = new ClockHistory();
            history.frames[84].EntryQpc = (long)(history.timings[85].Start / 10) - margin;
            Assert.That(history.Verify().verified, Is.EqualTo(valid));
        }

        [TestCase(FtmMatchStatus.Missing)]
        [TestCase(FtmMatchStatus.Ambiguous)]
        [TestCase(FtmMatchStatus.NoSuccessor)]
        public void EverySampleFrameMustHaveAUniqueClosedNativeInterval(FtmMatchStatus status)
        {
            var history = new ClockHistory();
            history.matches[84] = new FtmMatch(84, -1, status);
            AssertRejected(history.Verify());
        }

        [Test]
        public void NoSampleFramesCannotProduceAClockProof()
        {
            var history = new ClockHistory();
            for (int i = 0; i < history.frames.Length; i++) history.frames[i].InSample = false;
            AssertRejected(history.Verify());
        }

        [Test]
        public void OnlySampleEntriesContributeTheRequiredBoundaryMargin()
        {
            var history = new ClockHistory();
            history.frames[0].EntryQpc = (long)(history.timings[0].Start / 10);
            Assert.That(history.Verify().verified, Is.True);
        }

        [Test]
        public void NativeStartMustNotFollowTheActualStallStart()
        {
            var history = new ClockHistory();
            history.markers[0].StartQpc = (long)(history.timings[20].Start / 10) - 1;
            AssertRejected(history.Verify());
        }

        [TestCase(0L)]
        [TestCase(-1L)]
        public void NonPositiveQpcFrequencyReturnsAnExplicitFailure(long frequency)
        {
            var history = new ClockHistory();
            history.qpcFrequency = frequency;
            AssertRejected(history.Verify());
        }

        [Test]
        public void ZeroFtmFrequencyReturnsAnExplicitFailure()
        {
            var history = new ClockHistory();
            history.ftmFrequency = 0;
            AssertRejected(history.Verify());
        }

        [Test]
        public void MissingOrTruncatedInputCannotProduceAProof()
        {
            var history = new ClockHistory();
            AssertRejected(BenchmarkPreflight.VerifyClock(null, 0, history.timings,
                history.timings.Length, history.matches, 1000000, 10000000, history.markers, 6));
            AssertRejected(BenchmarkPreflight.VerifyClock(history.frames, history.frames.Length,
                history.timings, history.timings.Length, Array.Empty<FtmMatch>(),
                1000000, 10000000, history.markers, 6));
            AssertRejected(history.Verify(7));
        }

        [Test]
        public void ShortCorrectnessPreflightRunsTheRealTwoWorldsWithoutRequiringFullCoverage()
        {
            var result = BenchmarkPreflight.RunCorrectness(200, 200);
            Assert.That(result.actors, Is.EqualTo(200));
            Assert.That(result.ticks, Is.EqualTo(200));
            Assert.That(result.hits, Is.GreaterThan(0));
            Assert.That(result.actionMask, Is.Not.Zero);
            Assert.That(result.actionMask & ~126, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(199)]
        [TestCase(201)]
        [TestCase(501)]
        public void CorrectnessPreflightRejectsUnapprovedActorCounts(int actors)
            => Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkPreflight.RunCorrectness(actors, 1));

        [TestCase(0)]
        [TestCase(-1)]
        public void CorrectnessPreflightRejectsNonPositiveTickCounts(int ticks)
            => Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkPreflight.RunCorrectness(200, ticks));

        private static void AssertRejected(BenchmarkClockProof proof)
        {
            Assert.That(proof, Is.Not.Null);
            Assert.That(proof.verified, Is.False);
            Assert.That(proof.reason, Is.Not.Null.And.Not.Empty);
        }

        private sealed class ClockHistory
        {
            public readonly FrameMark[] frames = new FrameMark[90];
            public readonly FtmDatum[] timings = new FtmDatum[91];
            public readonly FtmMatch[] matches = new FtmMatch[90];
            public readonly BenchmarkMarker[] markers = new BenchmarkMarker[6];
            public long qpcFrequency = 1000000;
            public ulong ftmFrequency = 10000000;

            public ClockHistory()
            {
                int[] sequences = { 20, 27, 39, 57, 66, 80 };
                long cursor = 1000000;
                for (int sequence = 0; sequence < frames.Length; sequence++)
                {
                    int marker = Array.IndexOf(sequences, sequence);
                    int requested = marker < 0 ? 0 : marker % 2 == 0 ? 60 : 100;
                    long width = 20000 + requested * 1000;
                    frames[sequence] = new FrameMark(sequence, cursor + 2000, sequence >= 84 && sequence <= 88);
                    timings[sequence] = new FtmDatum((ulong)cursor * 10, 20 + requested,
                        8 + requested, 0, 4, 3, sequence + 4, cursor + width + 80000);
                    if (marker >= 0)
                        markers[marker] = new BenchmarkMarker { FrameSequence = sequence,
                            StartQpc = cursor + 5000, EndQpc = cursor + 5000 + requested * 1000,
                            RequestedMs = requested };
                    cursor += width;
                }
                timings[90] = new FtmDatum((ulong)cursor * 10, 20, 8, 0, 4, 3, 94, cursor + 100000);
                Map();
            }

            public void Map() => FtmFrameMapper.Map(frames, frames.Length, timings, timings.Length,
                qpcFrequency, ftmFrequency, matches);

            public BenchmarkClockProof Verify(int markerCount = 6)
                => BenchmarkPreflight.VerifyClock(frames, frames.Length, timings, timings.Length,
                    matches, qpcFrequency, ftmFrequency, markers, markerCount);
        }
    }
}
