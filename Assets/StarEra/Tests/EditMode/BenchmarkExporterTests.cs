using System;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using StarEra.Client.Benchmark;
using UnityEngine;

namespace StarEra.Tests
{
    public class BenchmarkExporterTests
    {
        private string directory;
        private static readonly string[] JsonNames =
            { "config", "environment", "availability", "summary", "clock-preflight" };
        private static readonly string[] CsvNames =
            { "frames", "phases", "ticks", "ftm", "ftm-observations", "marker-events" };

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "StarEraExporterTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TearDown]
        public void TearDown()
        {
            string full = Path.GetFullPath(directory);
            string root = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("StarEraExporterTests_", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing cleanup outside the owned test directory.");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }

        [Test]
        public void CaptureOwnsTheRealClockAndFixedRawBuffers()
        {
            var capture = Capture();
            Assert.That(capture.Clock.Frequency, Is.GreaterThan(0));
            Assert.That(capture.Options.OutputPath, Is.EqualTo(directory));
            Assert.That(capture.Frames.Items.Length, Is.EqualTo(131072));
            Assert.That(capture.Ticks.Items.Length, Is.EqualTo(8192));
            Assert.That(capture.Observations.Items.Length, Is.EqualTo(131072));
            Assert.That(capture.Markers.Items.Length, Is.EqualTo(16));
            Assert.That(capture.Ledger.Count, Is.Zero);
        }

        [Test]
        public void EmptyRunFailsButExportsLegalJsonCsvHeadersAndUnavailableMetrics()
        {
            File.WriteAllText(Path.Combine(directory, "host.json"), "{}");
            Assert.That(BenchmarkExporter.Export(Capture()), Is.False);
            Assert.That(Read("host.json"), Is.EqualTo("{}"));
            foreach (string name in JsonNames)
                Assert.That(JsonUtility.FromJson<SummaryProbe>(Read(name + ".json")), Is.Not.Null, name);
            foreach (string name in CsvNames)
                Assert.That(File.ReadAllLines(Path.Combine(directory, name + ".csv"))[0], Is.Not.Empty, name);
            var summary = JsonUtility.FromJson<SummaryProbe>(Read("summary.json"));
            Assert.That(summary.passed, Is.False);
            Assert.That(summary.failures, Is.Not.Empty);
            Assert.That(summary.frames, Is.Zero);
            AssertUnavailable(summary.metrics.frameWallMs);
            AssertUnavailable(summary.metrics.ftmCpuMs);
            AssertUnavailable(summary.metrics.ftmGpuMs);
            AssertUnavailable(summary.metrics.workerCpuMs);
            var availability = JsonUtility.FromJson<AvailabilityProbe>(Read("availability.json"));
            Assert.That(availability.windowMapped, Is.False);
            Assert.That(availability.sampleFrames, Is.Zero);
        }

        [Test]
        public void InvalidOverflowRunPreservesInvariantRawDataAndFailureEvidence()
        {
            var capture = Capture();
            capture.Failure = "intentional test failure";
            capture.Frames.TryAdd(new BenchmarkFrame
            {
                Stage = BenchmarkStage.Sampling, Sequence = 42, UnityFrame = 43,
                EntryQpc = 100, NextEntryQpc = 150, UpdateEndQpc = 120,
                LateStartQpc = 130, LateEndQpc = 140, TickStart = 7, TickEnd = 8,
                TickCount = 1, DebtSeconds = 1.25, Alpha = 0.5f
            });
            capture.ObservationLog.Record(new FtmDatum(100, double.NaN, 1, 0, 2,
                double.PositiveInfinity, 42, 150));
            for (int i = 0; i <= capture.Markers.Items.Length; i++)
                capture.Markers.TryAdd(default);
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                Assert.That(BenchmarkExporter.Export(capture), Is.False);
            }
            finally { CultureInfo.CurrentCulture = previous; }
            Assert.That(Read("frames.csv"), Does.Contain("Sampling,42,43,100,150"));
            Assert.That(Read("frames.csv"), Does.Contain(",1.25,0.5,"));
            Assert.That(Read("ftm-observations.csv"), Does.Contain("NaN"));
            Assert.That(Read("ftm-observations.csv"), Does.Contain("Infinity"));
            var summary = JsonUtility.FromJson<SummaryProbe>(Read("summary.json"));
            Assert.That(summary.passed, Is.False);
            Assert.That(string.Join("|", summary.failures), Does.Contain(capture.Failure));
            var availability = JsonUtility.FromJson<AvailabilityProbe>(Read("availability.json"));
            Assert.That(availability.overflow, Is.True);
            Assert.That(availability.windowMapped, Is.False);
        }

        [TestCase("summary.json")]
        [TestCase("config.json")]
        [TestCase("frames.csv")]
        public void ExistingOutputEvidenceIsNeverOverwritten(string name)
        {
            var capture = Capture();
            File.WriteAllText(Path.Combine(directory, name), "existing evidence");
            Assert.That(BenchmarkExporter.Export(capture), Is.False);
            Assert.That(Read(name), Is.EqualTo("existing evidence"));
        }

        private BenchmarkCapture Capture()
        {
            var options = BenchmarkOptions.Parse(new[] { "--benchmark", "--benchmark-mode", "ReferenceMain",
                "--benchmark-count", "200", "--benchmark-id", "export_test", "--benchmark-output", directory });
            var clock = new BenchmarkClock();
            return new BenchmarkCapture(options, clock)
            {
                Environment = new BenchmarkEnvironment
                {
                    backend = "IL2CPP", unity = Application.unityVersion, quality = "Balanced",
                    graphicsApi = "Direct3D11", width = 1920, height = 1080,
                    vSyncCount = 0, targetFrameRate = -1, ftmEnabled = true,
                    qpcFrequency = clock.Frequency, ftmFrequency = 0,
                    amortizedReadTicks = clock.AmortizedReadTicks
                }
            };
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BacklogCannotBeReportedAsComparableWork(bool corruptDebt)
        {
            var capture = Capture();
            long frequency = capture.Clock.Frequency;
            long start = frequency * 10;
            long lastEntry = start + frequency * 59;
            capture.SampleStartQpc = start;
            capture.SampleStopQpc = start + frequency * 60;
            capture.WarmupTick = 600;
            capture.WarmupSeconds = 10;
            capture.FinalDebtSeconds = corruptDebt ? 0 : 59 - 2d / 60;
            capture.ClampedFrames = 1;
            capture.Frames.TryAdd(SyntheticFrame(1, start, lastEntry, 600, 1));
            capture.Frames.TryAdd(SyntheticFrame(2, lastEntry, capture.SampleStopQpc, 601, 1));
            Assert.That(BenchmarkExporter.Export(capture), Is.False, "Synthetic Editor data is never Player proof.");
            var summary = JsonUtility.FromJson<SummaryProbe>(Read("summary.json"));
            Assert.That(summary.sampleTicks, Is.EqualTo(2ul));
            Assert.That(summary.simulatedSeconds, Is.EqualTo(2d / 60).Within(1e-12));
            Assert.That(summary.sampleWallSeconds, Is.EqualTo(60));
            Assert.That(summary.finalDebtSeconds, Is.EqualTo(capture.FinalDebtSeconds));
            Assert.That(summary.workloadComparable, Is.False);
            if (corruptDebt)
                Assert.That(string.Join("|", summary.failures), Does.Contain("wall/debt conservation"));
        }

        [Test]
        public void ASteadySyntheticWindowIsComparableButStillFailsPlayerAcceptance()
        {
            var capture = Capture();
            long frequency = capture.Clock.Frequency;
            long start = frequency * 10;
            var pacer = new BenchmarkPacer();
            ulong tick = 600;
            long previous = start;
            for (int index = 0; index < 3600; index++)
            {
                long entry = start + (long)Math.Round(index * frequency / 60d);
                long next = start + (long)Math.Round((index + 1) * frequency / 60d);
                int steps = pacer.Advance((entry - previous) / (double)frequency);
                var frame = SyntheticFrame(index + 1, entry, next, tick, steps);
                frame.DebtSeconds = pacer.DebtSeconds;
                frame.Alpha = pacer.Alpha;
                capture.Frames.TryAdd(frame);
                previous = entry;
                tick += (ulong)steps;
            }
            capture.SampleStartQpc = start;
            capture.SampleStopQpc = start + frequency * 60;
            capture.FinalDebtSeconds = pacer.DebtSeconds;
            Assert.That(BenchmarkExporter.Export(capture), Is.False);
            var summary = JsonUtility.FromJson<SummaryProbe>(Read("summary.json"));
            Assert.That(summary.workloadComparable, Is.True);
            Assert.That(summary.sampleTicks, Is.EqualTo(tick - 600));
            Assert.That(summary.passed, Is.False);
        }

        private static BenchmarkFrame SyntheticFrame(long sequence, long entry, long next, ulong tick, int steps)
            => new BenchmarkFrame
            {
                Stage = BenchmarkStage.Sampling, Sequence = sequence, EntryQpc = entry, NextEntryQpc = next,
                UpdateEndQpc = entry + 1, LateStartQpc = entry + 2, LateEndQpc = entry + 3,
                TickStart = tick, TickEnd = tick + (ulong)steps, TickCount = steps, Focused = true, ConfigValid = true,
                Visibility = new VisibilityCounts { Views = 200, Eligible = 200, Frustum = 200, FullViewport = 200 },
                Combat = new BenchmarkCombatCounts { Alive = 200 }
            };

        private string Read(string name) => File.ReadAllText(Path.Combine(directory, name));

        private static void AssertUnavailable(MetricProbe metric)
        {
            Assert.That(metric, Is.Not.Null);
            Assert.That(metric.n, Is.Zero);
            Assert.That(metric.unit, Is.EqualTo("ms"));
            Assert.That(new[] { metric.p50, metric.p95, metric.p99, metric.max },
                Is.EqualTo(new[] { "N/A", "N/A", "N/A", "N/A" }));
        }

        [Serializable]
        public class SummaryProbe
        {
            public ulong sampleTicks;
            public double simulatedSeconds, sampleWallSeconds, finalDebtSeconds;
            public bool workloadComparable;
            public bool passed;
            public int frames;
            public string[] failures;
            public MetricsProbe metrics;
        }

        [Serializable]
        public class MetricsProbe
        {
            public MetricProbe frameWallMs, ftmCpuMs, ftmGpuMs, workerCpuMs;
        }

        [Serializable]
        public class MetricProbe
        {
            public int n, missing;
            public string unit, p50, p95, p99, max;
        }

        [Serializable]
        public class AvailabilityProbe
        {
            public bool windowMapped, overflow;
            public int sampleFrames;
        }
    }
}
