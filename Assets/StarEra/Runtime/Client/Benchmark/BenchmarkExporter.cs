using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace StarEra.Client.Benchmark
{
    public static class BenchmarkExporter
    {
        private const string GpuPolicy = "AvailabilityOnlyV1";
        private static readonly string[] OutputNames =
        {
            "config.json", "environment.json", "availability.json", "summary.json", "clock-preflight.json",
            "frames.csv", "phases.csv", "ticks.csv", "ftm.csv", "ftm-observations.csv", "marker-events.csv"
        };

        [Serializable]
        private sealed class Metric
        {
            public int n, missing;
            public string unit = "ms";
            public string p50 = "N/A", p95 = "N/A", p99 = "N/A", max = "N/A";
        }

        [Serializable]
        private sealed class Metrics
        {
            public Metric frameWallMs, managedWorkMs, commandMs, tickCallMs, simulationScheduleMs;
            public Metric copyPrepareMs, poseScheduleMs, poseCompleteMs, completeAndPublishMs;
            public Metric eventDeliveryMs, mainThreadPoseMs, feedbackMs, visibilityMs, ftmCollectMs;
            public Metric ftmCpuMs, ftmMainMs, ftmPresentMs, ftmRenderMs, ftmGpuMs, workerCpuMs;
        }

        [Serializable]
        private sealed class Summary
        {
            public bool passed, preflight, simulationBurst, poseBurst;
            public string mode;
            public int actorCount, frames;
            public ulong firstTick, lastTick;
            public ulong sampleTicks;
            public double simulatedSeconds, sampleWallSeconds, maturedWallSeconds, closingFrameSeconds;
            public double finalDebtSeconds, workloadConservationErrorSeconds;
            public int clampedFrames;
            public bool workloadComparable;
            public string[] failures;
            public Metrics metrics;
        }

        [Serializable]
        private sealed class Availability
        {
            public bool windowMapped, overflow, gpuCoverageComplete;
            public int sampleFrames, cpuSamples, gpuSamples, missingFrames, ambiguousFrames;
            public int noSuccessorFrames, duplicates, revisions, gpuMissingFrames;
            public string gpuPolicy = GpuPolicy, gpuMissingRate = "N/A";
            public string workerCpuReason = "Worker CPU timing is unavailable in this ordinary Player. "
                + "Recorded phase durations include scheduling or completion work and are not worker CPU time.";
        }

        [Serializable]
        private sealed class Config
        {
            public string runId, mode, outputPath;
            public string gpuPolicy = GpuPolicy;
            public bool preflight;
            public uint seed;
            public int layoutVersion = 1, actorCount, players = 32, enemies, elites, networkConnections;
            public int frameCapacity, tickCapacity, ftmCapacity, markerCapacity, clampedFrames;
            public double requiredWarmupSeconds, requiredSampleSeconds, warmupSeconds, finalDebtSeconds;
            public ulong requiredWarmupTicks, warmupTick, firstTick, lastTick;
            public long sampleStartQpc, sampleStopQpc, qpcFrequency;
            public ulong ftmFrequency;
            public bool correctnessRan;
            public int correctnessActors, correctnessTicks, hits, deaths, respawns, actionMask;
        }

        private sealed class Analysis
        {
            public readonly List<string> Failures = new List<string>();
            public FtmDatum[] Timings;
            public FtmMatch[] Matches;
            public BenchmarkClockProof Proof;
            public readonly Availability Availability = new Availability();
            public int First = -1, Last = -1;
            public bool WorkloadComparable;
        }

        public static bool Export(BenchmarkCapture capture)
        {
            if (capture == null) throw new ArgumentNullException(nameof(capture));
            string directory = capture.Options.OutputPath;
            try
            {
                foreach (string name in OutputNames)
                    if (File.Exists(Path.Combine(directory, name)) || Directory.Exists(Path.Combine(directory, name)))
                    {
                        RecordFailure(capture, "Refusing to overwrite benchmark evidence: " + name);
                        return false;
                    }
                Directory.CreateDirectory(directory);
                var analysis = Analyze(capture);
                var metrics = BuildMetrics(capture, analysis);
                analysis.Availability.cpuSamples = metrics.ftmCpuMs.n;
                analysis.Availability.gpuSamples = metrics.ftmGpuMs.n;
                int samples = analysis.Availability.sampleFrames;
                analysis.Availability.gpuMissingFrames = metrics.ftmGpuMs.missing;
                analysis.Availability.gpuMissingRate = samples > 0
                    ? Number(metrics.ftmGpuMs.missing / (double)samples) : "N/A";
                analysis.Availability.gpuCoverageComplete = samples > 0 && metrics.ftmGpuMs.missing == 0;
                if (samples == 0 || metrics.ftmCpuMs.n != samples || metrics.ftmMainMs.n != samples)
                    analysis.Failures.Add("Mapped FTM CPU/Main samples are incomplete.");
                var summary = BuildSummary(capture, analysis, metrics);
                BenchmarkCsv.Write(capture, analysis.Timings, analysis.Matches, analysis.Proof.verified);
                WriteJson(directory, "config.json", BuildConfig(capture, summary));
                WriteJson(directory, "environment.json", capture.Environment ?? new BenchmarkEnvironment());
                WriteJson(directory, "availability.json", analysis.Availability);
                WriteJson(directory, "clock-preflight.json", analysis.Proof);
                WriteJson(directory, "summary.json", summary);
                return summary.passed;
            }
            catch (IOException exception)
            {
                RecordFailure(capture, "Benchmark output IO failed: " + exception.Message);
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                RecordFailure(capture, "Benchmark output access failed: " + exception.Message);
                return false;
            }
        }

        private static Analysis Analyze(BenchmarkCapture capture)
        {
            var result = new Analysis
            {
                Timings = new FtmDatum[capture.Ledger.Count],
                Matches = new FtmMatch[capture.Frames.Count],
                Proof = new BenchmarkClockProof { reason = "FTM frequency is unavailable." }
            };
            var marks = new FrameMark[capture.Frames.Count];
            for (int i = 0; i < marks.Length; i++)
            {
                var frame = capture.Frames.Items[i];
                marks[i] = new FrameMark(frame.Sequence, frame.EntryQpc, frame.Stage == BenchmarkStage.Sampling);
                result.Matches[i] = new FtmMatch(frame.Sequence, -1, FtmMatchStatus.Missing);
            }
            for (int i = 0; i < result.Timings.Length; i++) result.Timings[i] = capture.Ledger.Get(i);
            ulong ftmFrequency = capture.Environment?.ftmFrequency ?? 0;
            if (ftmFrequency > 0)
            {
                try
                {
                    FtmFrameMapper.Map(marks, marks.Length, result.Timings, result.Timings.Length,
                        capture.Clock.Frequency, ftmFrequency, result.Matches);
                    result.Proof = BenchmarkPreflight.VerifyClock(marks, marks.Length,
                        result.Timings, result.Timings.Length, result.Matches, capture.Clock.Frequency,
                        ftmFrequency, capture.Markers.Items, capture.Markers.Count);
                }
                catch (Exception exception)
                {
                    result.Proof = new BenchmarkClockProof
                    {
                        reason = "Clock validation failed: " + exception.GetType().Name + ": " + exception.Message
                    };
                }
            }
            if (result.Proof == null)
                result.Proof = new BenchmarkClockProof { reason = "Clock validation returned no proof." };
            var availability = result.Availability;
            availability.overflow = capture.Frames.Overflow || capture.Ticks.Overflow
                || capture.Observations.Overflow || capture.Ledger.Overflow || capture.Markers.Overflow;
            availability.duplicates = capture.Ledger.DuplicateCount;
            availability.revisions = capture.Ledger.RevisionCount;
            Require(string.IsNullOrEmpty(capture.Failure), result, capture.Failure ?? "Run failure.");
            Require(!availability.overflow, result, "A fixed-capacity benchmark buffer overflowed.");
            ValidateEnvironment(capture, result);
            ValidateFrames(capture, result);
            bool complete = availability.sampleFrames > 0 && availability.missingFrames == 0
                && availability.ambiguousFrames == 0 && availability.noSuccessorFrames == 0;
            availability.windowMapped = result.Proof.verified && complete;
            Require(result.Proof.verified, result, result.Proof.reason ?? "Clock proof is unavailable.");
            Require(complete, result, "Sample FTM source-frame intervals are incomplete or ambiguous.");
            return result;
        }

        private static void ValidateEnvironment(BenchmarkCapture capture, Analysis result)
        {
#if !ENABLE_IL2CPP || UNITY_EDITOR
            Require(false, result, "Benchmark acceptance requires an actual IL2CPP Player.");
#endif
            var environment = capture.Environment;
            Require(environment != null, result, "Runtime environment metadata is missing.");
            if (environment != null)
            {
                Require(environment.backend == "IL2CPP" && !environment.development, result,
                    "Runtime must use non-Development IL2CPP.");
                Require(environment.width == 1920 && environment.height == 1080
                    && environment.quality == "Balanced" && environment.graphicsApi == "Direct3D11"
                    && environment.vSyncCount == 0 && environment.targetFrameRate == -1,
                    result, "Runtime resolution, quality, graphics API or frame pacing is invalid.");
                Require(environment.ftmEnabled && environment.ftmFrequency > 0, result,
                    "Frame Timing Manager is disabled or has no CPU clock frequency.");
                Require(environment.qpcFrequency == capture.Clock.Frequency, result,
                    "Environment QPC frequency differs from the sampling clock.");
                Require(Finite(environment.amortizedReadTicks) && environment.amortizedReadTicks > 0,
                    result, "QPC read calibration is unavailable.");
            }
            Require(capture.Options.Mode != BenchmarkMode.DotsJobs || capture.SimulationBurst,
                result, "DOTS simulation did not execute Burst code.");
            Require(capture.Options.Mode == BenchmarkMode.ReferenceMain || capture.PoseBurst,
                result, "The selected pose Jobs mode did not execute Burst code.");
            Require(capture.WarmupTick == capture.Options.WarmupTicks && Finite(capture.WarmupSeconds)
                && capture.WarmupSeconds >= capture.Options.WarmupSeconds,
                result, "Warmup did not reach the exact required tick and minimum wall duration.");
            Require(Finite(capture.FinalDebtSeconds) && capture.FinalDebtSeconds >= 0,
                result, "Final simulation debt is invalid.");
            if (capture.Options.Preflight)
                Require(capture.CorrectnessRan && capture.Correctness.actors == capture.Options.ActorCount
                    && capture.Correctness.ticks == 4200, result,
                    "Preflight requires the real 4200-tick two-world correctness run for this actor count.");
        }

        private static void ValidateFrames(BenchmarkCapture capture, Analysis result)
        {
            for (int i = 0; i < capture.Frames.Count; i++)
            {
                var frame = capture.Frames.Items[i];
                if (i > 0)
                {
                    var previous = capture.Frames.Items[i - 1];
                    Require(frame.Sequence > previous.Sequence && frame.Sequence - previous.Sequence == 1,
                        result, "Managed frame sequence is discontinuous or unordered.");
                    Require(frame.EntryQpc > previous.EntryQpc, result, "Managed QPC entries are not increasing.");
                }
                if (frame.Stage != BenchmarkStage.Sampling) continue;
                if (result.First < 0) result.First = i;
                result.Last = i;
                result.Availability.sampleFrames++;
                switch (result.Matches[i].Status)
                {
                    case FtmMatchStatus.Missing: result.Availability.missingFrames++; break;
                    case FtmMatchStatus.Ambiguous: result.Availability.ambiguousFrames++; break;
                    case FtmMatchStatus.NoSuccessor: result.Availability.noSuccessorFrames++; break;
                }
                Require(Ordered(frame), result, "A sampling frame has invalid or unclosed QPC boundaries.");
                Require(frame.Focused && frame.ConfigValid, result,
                    "A sampling frame lost focus or changed its fixed runtime configuration.");
                var visibility = frame.Visibility;
                int expected = capture.Options.ActorCount;
                Require(visibility.Views == expected && visibility.Eligible == expected
                    && visibility.Frustum == expected && visibility.FullViewport == expected,
                    result, "A sampling frame did not contain every expected eligible, fully in-screen view.");
                Require(frame.TickCount >= 0 && frame.TickCount <= 4 && frame.TickEnd >= frame.TickStart
                    && frame.TickEnd - frame.TickStart == (ulong)frame.TickCount,
                    result, "A sampling frame has inconsistent tick endpoints or exceeds the four-tick cap.");
                Require(Finite(frame.DebtSeconds) && frame.DebtSeconds >= 0 && Finite(frame.Alpha)
                    && frame.Alpha >= 0 && frame.Alpha <= 1,
                    result, "A sampling frame has invalid debt or interpolation alpha.");
                Require(frame.Combat.Alive >= 0 && frame.Combat.Alive <= expected,
                    result, "A sampling frame has an invalid alive actor count.");
                if (i > result.First)
                {
                    var previous = capture.Frames.Items[i - 1];
                    Require(previous.Stage == BenchmarkStage.Sampling && previous.NextEntryQpc == frame.EntryQpc
                        && previous.TickEnd == frame.TickStart,
                        result, "Sampling frames do not form one contiguous wall-time and tick window.");
                }
            }
            Require(result.First >= 0, result, "No sampling frames were recorded.");
            if (result.First < 0) return;
            var first = capture.Frames.Items[result.First];
            var last = capture.Frames.Items[result.Last];
            Require(first.EntryQpc == capture.SampleStartQpc && last.NextEntryQpc == capture.SampleStopQpc,
                result, "Recorded sample boundaries do not match the complete first and last managed frames.");
            Require(first.TickStart == capture.Options.WarmupTicks, result,
                "Sampling did not begin from the required deterministic warmup tick.");
            double seconds = Duration(capture, first.EntryQpc, last.NextEntryQpc) / 1000d;
            Require(Finite(seconds) && seconds >= capture.Options.SampleSeconds,
                result, "The full managed sampling window is shorter than the required duration.");
            double matured = Duration(capture, first.EntryQpc, last.EntryQpc) / 1000d;
            double simulated = last.TickEnd >= first.TickStart ? (last.TickEnd - first.TickStart) / 60d : double.NaN;
            double error = matured - simulated - capture.FinalDebtSeconds;
            bool conserved = Finite(error) && Math.Abs(error) <= Math.Max(0.000001, 2d / capture.Clock.Frequency);
            Require(conserved, result, "Sample tick and wall/debt conservation is inconsistent.");
            double closing = Duration(capture, last.EntryQpc, last.NextEntryQpc) / 1000d;
            result.WorkloadComparable = conserved && capture.FinalDebtSeconds >= 0
                && capture.FinalDebtSeconds < 1d / 60 && Finite(closing) && closing <= 4d / 60 + 0.000001;
        }

        private static bool Ordered(BenchmarkFrame frame)
            => frame.EntryQpc >= 0 && frame.NextEntryQpc > frame.EntryQpc
                && frame.UpdateEndQpc >= frame.EntryQpc && frame.LateStartQpc >= frame.UpdateEndQpc
                && frame.LateEndQpc >= frame.LateStartQpc && frame.LateEndQpc <= frame.NextEntryQpc;

        private static Metrics BuildMetrics(BenchmarkCapture capture, Analysis analysis)
        {
            var frames = capture.Frames.Items;
            return new Metrics
            {
                frameWallMs = BuildMetric(capture, i => Duration(capture, frames[i].EntryQpc, frames[i].NextEntryQpc)),
                managedWorkMs = BuildMetric(capture, i => ManagedWork(capture, frames[i])),
                commandMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.Command)),
                tickCallMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.TickCalls)),
                simulationScheduleMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.SimulationSchedule)),
                copyPrepareMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.CopyPrepare)),
                poseScheduleMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.PoseSchedule)),
                poseCompleteMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.PoseComplete)),
                completeAndPublishMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.CompleteAndPublish)),
                eventDeliveryMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.EventDelivery)),
                mainThreadPoseMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.MainThreadPose)),
                feedbackMs = BuildMetric(capture, i => Ticks(capture, frames[i].Phases.Feedback)),
                visibilityMs = BuildMetric(capture, i => Ticks(capture, frames[i].VisibilityTicks)),
                ftmCollectMs = BuildMetric(capture, i => Ticks(capture, frames[i].FtmTicks)),
                ftmCpuMs = BuildMetric(capture, i => MappedFtm(analysis, i, 0)),
                ftmMainMs = BuildMetric(capture, i => MappedFtm(analysis, i, 1)),
                ftmPresentMs = BuildMetric(capture, i => MappedFtm(analysis, i, 2)),
                ftmRenderMs = BuildMetric(capture, i => MappedFtm(analysis, i, 3)),
                ftmGpuMs = BuildMetric(capture, i => MappedFtm(analysis, i, 4)),
                workerCpuMs = BuildMetric(capture, i => double.NaN)
            };
        }

        private static Metric BuildMetric(BenchmarkCapture capture, Func<int, double> valueAt)
        {
            var values = new double[capture.Frames.Count];
            var metric = new Metric();
            for (int i = 0; i < capture.Frames.Count; i++)
            {
                if (capture.Frames.Items[i].Stage != BenchmarkStage.Sampling) continue;
                double value = valueAt(i);
                if (!Finite(value) || value < 0) metric.missing++;
                else values[metric.n++] = value;
            }
            if (metric.n == 0) return metric;
            metric.p50 = Number(TimingStats.NearestRank(values, metric.n, 0.5));
            metric.p95 = Number(TimingStats.NearestRank(values, metric.n, 0.95));
            metric.p99 = Number(TimingStats.NearestRank(values, metric.n, 0.99));
            metric.max = Number(values[metric.n - 1]);
            return metric;
        }

        private static double MappedFtm(Analysis analysis, int frameIndex, int field)
        {
            if (!analysis.Availability.windowMapped) return double.NaN;
            var match = analysis.Matches[frameIndex];
            if (match.Status != FtmMatchStatus.Unique || match.TimingIndex < 0
                || match.TimingIndex >= analysis.Timings.Length) return double.NaN;
            var timing = analysis.Timings[match.TimingIndex];
            double value;
            switch (field)
            {
                case 0: value = timing.CpuMs; break;
                case 1: value = timing.MainMs; break;
                case 2: value = timing.PresentMs; break;
                case 3: value = timing.RenderMs; break;
                default: value = timing.GpuMs; break;
            }
            return Finite(value) && (field == 2 ? value >= 0 : value > 0) ? value : double.NaN;
        }

        private static double ManagedWork(BenchmarkCapture capture, BenchmarkFrame frame)
        {
            if (!Ordered(frame)) return double.NaN;
            return Duration(capture, frame.EntryQpc, frame.UpdateEndQpc)
                + Duration(capture, frame.LateStartQpc, frame.LateEndQpc);
        }

        private static Summary BuildSummary(BenchmarkCapture capture, Analysis analysis, Metrics metrics)
        {
            var summary = new Summary
            {
                passed = analysis.Failures.Count == 0, preflight = capture.Options.Preflight,
                simulationBurst = capture.SimulationBurst, poseBurst = capture.PoseBurst,
                mode = capture.Options.Mode.ToString(), actorCount = capture.Options.ActorCount,
                frames = analysis.Availability.sampleFrames, failures = analysis.Failures.ToArray(), metrics = metrics,
                firstTick = analysis.First >= 0 ? capture.Frames.Items[analysis.First].TickStart : 0,
                lastTick = analysis.Last >= 0 ? capture.Frames.Items[analysis.Last].TickEnd : 0,
                finalDebtSeconds = capture.FinalDebtSeconds, clampedFrames = capture.ClampedFrames,
                workloadComparable = analysis.WorkloadComparable
            };
            if (analysis.First >= 0 && analysis.Last >= 0)
            {
                var first = capture.Frames.Items[analysis.First];
                var last = capture.Frames.Items[analysis.Last];
                summary.sampleTicks = last.TickEnd >= first.TickStart ? last.TickEnd - first.TickStart : 0;
                summary.simulatedSeconds = summary.sampleTicks / 60d;
                summary.sampleWallSeconds = Duration(capture, first.EntryQpc, last.NextEntryQpc) / 1000d;
                summary.maturedWallSeconds = Duration(capture, first.EntryQpc, last.EntryQpc) / 1000d;
                summary.closingFrameSeconds = Duration(capture, last.EntryQpc, last.NextEntryQpc) / 1000d;
                summary.workloadConservationErrorSeconds = summary.maturedWallSeconds
                    - summary.simulatedSeconds - capture.FinalDebtSeconds;
            }
            return summary;
        }

        private static Config BuildConfig(BenchmarkCapture capture, Summary summary)
        {
            int elites = capture.Options.ActorCount == 200 ? 8 : 20;
            return new Config
            {
                runId = capture.Options.RunId, mode = capture.Options.Mode.ToString(),
                outputPath = capture.Options.OutputPath, preflight = capture.Options.Preflight,
                seed = BenchmarkOptions.Seed, actorCount = capture.Options.ActorCount,
                enemies = capture.Options.ActorCount - 32 - elites, elites = elites, networkConnections = 0,
                frameCapacity = capture.Frames.Items.Length, tickCapacity = capture.Ticks.Items.Length,
                ftmCapacity = capture.Observations.Items.Length, markerCapacity = capture.Markers.Items.Length,
                requiredWarmupSeconds = capture.Options.WarmupSeconds, requiredSampleSeconds = capture.Options.SampleSeconds,
                requiredWarmupTicks = capture.Options.WarmupTicks, warmupTick = capture.WarmupTick,
                warmupSeconds = capture.WarmupSeconds, finalDebtSeconds = capture.FinalDebtSeconds,
                clampedFrames = capture.ClampedFrames, firstTick = summary.firstTick, lastTick = summary.lastTick,
                sampleStartQpc = capture.SampleStartQpc, sampleStopQpc = capture.SampleStopQpc,
                qpcFrequency = capture.Clock.Frequency, ftmFrequency = capture.Environment?.ftmFrequency ?? 0,
                correctnessRan = capture.CorrectnessRan, correctnessActors = capture.Correctness.actors,
                correctnessTicks = capture.Correctness.ticks, hits = capture.Correctness.hits,
                deaths = capture.Correctness.deaths, respawns = capture.Correctness.respawns,
                actionMask = capture.Correctness.actionMask
            };
        }

        private static void Require(bool condition, Analysis result, string message)
        {
            if (!condition && !result.Failures.Contains(message)) result.Failures.Add(message);
        }

        private static void RecordFailure(BenchmarkCapture capture, string message)
            => capture.Failure = string.IsNullOrEmpty(capture.Failure) ? message : capture.Failure + "\n" + message;

        private static double Duration(BenchmarkCapture capture, long start, long end)
            => start < 0 || end < start ? double.NaN : capture.Clock.Milliseconds(start, end);

        private static double Ticks(BenchmarkCapture capture, long ticks)
            => ticks < 0 ? double.NaN : capture.Clock.Milliseconds(0, ticks);

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static void WriteJson(string directory, string name, object value)
        {
            // Invalid numeric evidence stays in CSV. JSON represents unavailable numbers as null.
            string json = JsonUtility.ToJson(value, true).Replace(": NaN", ": null")
                .Replace(": Infinity", ": null").Replace(": -Infinity", ": null");
            using (var writer = BenchmarkCsv.Open(directory, name)) writer.Write(json);
        }
    }
}
