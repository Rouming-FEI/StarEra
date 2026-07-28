using System;
using System.IO;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkDrainTests
    {
        [Test]
        public void CompleteMappedSampleWithRequiredMetricsIsReady()
        {
            var fixture = new DrainFixture();
            DrainReadiness readiness = fixture.Check();
            Assert.That(readiness.Ready, Is.True);
            Assert.That(readiness.SampleFrames, Is.EqualTo(1));
            Assert.That(readiness.ClockUnavailable, Is.False);
            Assert.That(fixture.Marks[0].Sequence, Is.EqualTo(1));
            Assert.That(fixture.Marks[0].InSample, Is.False);
            Assert.That(fixture.Marks[1].InSample, Is.True);
            Assert.That(fixture.Marks[2].InSample, Is.False);
        }

        [Test]
        public void HigherTimestampDoesNotHideAnOlderMissingSourceBoundary()
        {
            var fixture = new DrainFixture(includeMiddle: false);
            var first = fixture.Check();
            Assert.That(first.Ready, Is.False);
            Assert.That(first.SampleFrames, Is.EqualTo(1));
            Assert.That(first.Ambiguous, Is.EqualTo(1));
            fixture.AddNative(1);
            Assert.That(fixture.Check().Ready, Is.True);
            Assert.That(fixture.Timings[1].Start, Is.EqualTo(fixture.NativeStart(1)));
            Assert.That(fixture.Data.Ledger.Get(1).Start, Is.EqualTo(fixture.NativeStart(2)));
        }

        [TestCase(0.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(-1.0)]
        public void MissingGpuDoesNotInvalidateCompleteCpuAndCanStillArriveLate(double invalid)
        {
            var fixture = new DrainFixture(gpu: invalid);
            var first = fixture.Check();
            Assert.That(first.Ready, Is.True);
            Assert.That(first.InvalidGpu, Is.EqualTo(1));
            fixture.AddNative(1);
            var completed = fixture.Check();
            Assert.That(completed.Ready, Is.True);
            Assert.That(completed.InvalidGpu, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NonFiniteCpuOrMainTimeCanBeCompletedByALaterDuplicate(bool main)
        {
            var fixture = new DrainFixture(cpu: main ? 20 : double.NaN, main: main ? double.NaN : 8);
            var first = fixture.Check();
            Assert.That(first.Ready, Is.False);
            Assert.That(first.InvalidCpu, Is.EqualTo(1));
            fixture.AddNative(1);
            Assert.That(fixture.Check().Ready, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ZeroCpuOrMainTimeIsNotACompletedRequiredMetric(bool main)
        {
            var fixture = new DrainFixture(cpu: main ? 20 : 0, main: main ? 0 : 8);
            var readiness = fixture.Check();
            Assert.That(readiness.Ready, Is.False);
            Assert.That(readiness.InvalidCpu, Is.EqualTo(1));
        }

        [Test]
        public void FinalSampleNeedsItsNativeSuccessor()
        {
            var fixture = new DrainFixture(includeTail: false);
            var readiness = fixture.Check();
            Assert.That(readiness.Ready, Is.False);
            Assert.That(readiness.NoSuccessor, Is.EqualTo(1));
        }

        [Test]
        public void NonSampleEntriesStillParticipateInIntervalAmbiguity()
        {
            var fixture = new DrainFixture();
            fixture.Data.Frames.Items[0].EntryQpc = fixture.Data.Frames.Items[1].EntryQpc - 1;
            var readiness = fixture.Check();
            Assert.That(readiness.Ready, Is.False);
            Assert.That(readiness.SampleFrames, Is.EqualTo(1));
            Assert.That(readiness.Ambiguous, Is.EqualTo(1));
        }

        [Test]
        public void ZeroFrequencyAndMissingEnvironmentMarkTheClockUnavailable()
        {
            var fixture = new DrainFixture();
            fixture.Data.Environment.ftmFrequency = 0;
            var first = fixture.Check();
            Assert.That(first.Ready, Is.False);
            Assert.That(first.ClockUnavailable, Is.True);
            fixture.Data.Environment = null;
            Assert.That(fixture.Check().ClockUnavailable, Is.True);
        }

        [Test]
        public void NoSamplingWindowCannotBeReadyOrClaimClockAvailability()
        {
            var fixture = new DrainFixture();
            fixture.Data.Frames.Items[1].Stage = BenchmarkStage.Warming;
            var readiness = fixture.Check();
            Assert.That(readiness.Ready, Is.False);
            Assert.That(readiness.SampleFrames, Is.Zero);
            Assert.That(readiness.ClockUnavailable, Is.True);
        }

        [Test]
        public void DirtyOccupancyScratchDoesNotPolluteRepeatedDrainChecks()
        {
            var fixture = new DrainFixture();
            for (int i = 0; i < fixture.Occupants.Length; i++) fixture.Occupants[i] = int.MaxValue;
            Assert.That(fixture.Check().Ready, Is.True);
            for (int i = 0; i < fixture.Occupants.Length; i++) fixture.Occupants[i] = -99;
            Assert.That(fixture.Check().Ready, Is.True);
        }

        [Test]
        public void MissingOptionalPresentAndRenderMetricsDoNotBlockReadiness()
            => Assert.That(new DrainFixture(present: double.NaN, render: double.NaN).Check().Ready, Is.True);

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void EveryScratchBufferMustHoldTheCurrentInputPrefix(int shortBuffer)
        {
            var fixture = new DrainFixture();
            Assert.Throws<ArgumentException>(() => BenchmarkDrain.Check(fixture.Data,
                shortBuffer == 0 ? new FrameMark[2] : fixture.Marks,
                shortBuffer == 1 ? new FtmDatum[3] : fixture.Timings,
                shortBuffer == 2 ? new FtmMatch[2] : fixture.Matches,
                shortBuffer == 3 ? new int[3] : fixture.Occupants));
        }

        [Test]
        public void DrainCheckCannotRunDuringSampling()
        {
            var fixture = new DrainFixture();
            fixture.Data.Frames.Items[2].Stage = BenchmarkStage.Sampling;
            Assert.Throws<InvalidOperationException>(() => fixture.Check());
        }

        [Test]
        public void DrainCheckRequiresCaptureAndScratchArrays()
        {
            var fixture = new DrainFixture();
            Assert.Throws<ArgumentNullException>(() => BenchmarkDrain.Check(null,
                fixture.Marks, fixture.Timings, fixture.Matches, fixture.Occupants));
            Assert.Throws<ArgumentNullException>(() => BenchmarkDrain.Check(fixture.Data,
                null, fixture.Timings, fixture.Matches, fixture.Occupants));
        }

        [Test]
        public void ReadinessRequiresANonemptyWindow()
        {
            Assert.That(new DrainReadiness().Ready, Is.False);
            Assert.That(new DrainReadiness { SampleFrames = 1 }.Ready, Is.True);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void AnyUnresolvedReadinessCounterBlocksCompletion(int counter)
        {
            var readiness = new DrainReadiness { SampleFrames = 1 };
            switch (counter)
            {
                case 0: readiness.Missing = 1; break;
                case 1: readiness.Ambiguous = 1; break;
                case 2: readiness.NoSuccessor = 1; break;
                case 3: readiness.InvalidCpu = 1; break;
                default: readiness.ClockUnavailable = true; break;
            }
            Assert.That(readiness.Ready, Is.False);
        }

        private sealed class DrainFixture
        {
            public readonly BenchmarkCapture Data;
            public readonly FrameMark[] Marks = new FrameMark[4];
            public readonly FtmDatum[] Timings = new FtmDatum[8];
            public readonly FtmMatch[] Matches = new FtmMatch[4];
            public readonly int[] Occupants = new int[8];
            private readonly long origin, step;

            public DrainFixture(bool includeMiddle = true, bool includeTail = true,
                double gpu = 3, double cpu = 20, double main = 8, double present = 0, double render = 4)
            {
                string output = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StarEraDrainSynthetic"));
                var options = BenchmarkOptions.Parse(new[] { "--benchmark", "--benchmark-mode", "ReferenceMain",
                    "--benchmark-count", "200", "--benchmark-id", "drain_test", "--benchmark-output", output });
                Data = new BenchmarkCapture(options, new BenchmarkClock());
                Data.Environment = new BenchmarkEnvironment { qpcFrequency = Data.Clock.Frequency,
                    ftmFrequency = (ulong)Data.Clock.Frequency };
                origin = Data.Clock.Frequency * 10;
                step = Math.Max(1, Data.Clock.Frequency / 100);
                Data.Frames.TryAdd(new BenchmarkFrame { Sequence = 1, Stage = BenchmarkStage.Warming,
                    EntryQpc = origin + step / 2 });
                Data.Frames.TryAdd(new BenchmarkFrame { Sequence = 2, Stage = BenchmarkStage.Sampling,
                    EntryQpc = origin + step + step / 2 });
                Data.Frames.TryAdd(new BenchmarkFrame { Sequence = 3, Stage = BenchmarkStage.Draining,
                    EntryQpc = origin + 2 * step + step / 2 });
                AddNative(0);
                if (includeMiddle) AddNative(1, gpu, cpu, main, present, render);
                if (includeTail) { AddNative(2); AddNative(3); }
            }

            public ulong NativeStart(int index) => (ulong)(origin + index * step);

            public void AddNative(int index, double gpu = 3, double cpu = 20,
                double main = 8, double present = 0, double render = 4)
                => Data.Ledger.Ingest(new FtmDatum(NativeStart(index), cpu, main,
                    present, render, gpu, 100, origin + 20 * step));

            public DrainReadiness Check() => BenchmarkDrain.Check(Data, Marks, Timings, Matches, Occupants);
        }
    }
}
