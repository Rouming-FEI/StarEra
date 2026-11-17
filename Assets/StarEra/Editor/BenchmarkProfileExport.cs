using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;

namespace StarEra.Editor
{
    public static class BenchmarkProfileExport
    {
        private sealed class Options
        {
            public string Input = string.Empty, Output = string.Empty;
        }

        private static readonly string[] CounterNames = { "GC Allocated In Frame", "GC Allocation In Frame Count",
            "GC Used Memory", "GC Reserved Memory", "Total Used Memory", "Total Reserved Memory", "System Used Memory" };
        private static readonly string[] SimulatorNames = { "SnapshotJob", "AdvanceActorsJob", "FindHitsJob",
            "ResolveHitsJob", "CommitActorsJob", "ClearEventsJob" };

        [Serializable]
        private sealed class CounterSummary
        {
            public string name = string.Empty, unit = string.Empty;
            public int available, missing, positive, zeros, conflicting;
        }

        [Serializable]
        private sealed class Summary
        {
            public string input = string.Empty, output = string.Empty;
            public string purpose = "Development diagnostic only; never merge with Release performance statistics.";
            public bool sourceBuildConfigurationVerified = false;
            public bool loadSucceeded, exportCompleted, diagnosticDataUsable, foundSimulatorJobs, foundPoseJobs;
            public int historyFrameLimit = -1, firstLoadedFrame = -1, lastLoadedFrame = -1;
            public int firstValidFrame = -1, lastValidFrame = -1, loadedFrames, validFrames, invalidFrames;
            public int availableGcFrames, positiveGcFrames, recordedZeroGcFrames;
            public long threadRows, samples, jobRows, syncRows, cleanupRows, relatedJobRows;
            public CounterSummary[] counters = Array.Empty<CounterSummary>();
            public string[] errors = Array.Empty<string>(), limitations = Array.Empty<string>();
        }

        private sealed class FrameCounters
        {
            public readonly bool[] Recorded = new bool[CounterNames.Length], Conflict = new bool[CounterNames.Length];
            public readonly long[] Values = new long[CounterNames.Length];
            public readonly ulong[] Threads = new ulong[CounterNames.Length];
        }

        public static void Export()
        {
            var options = Parse(Environment.GetCommandLineArgs());
            string output = CreateOutput(options.Output);
            var summary = new Summary { input = options.Input, output = output };
            summary.counters = new CounterSummary[CounterNames.Length];
            for (int index = 0; index < CounterNames.Length; index++)
                summary.counters[index] = new CounterSummary { name = CounterNames[index], unit = index == 1 ? "Count" : "Bytes" };
            var errors = new List<string>();
            var limitations = new List<string>
            {
                "Only the actually loaded frame range is exported; full raw coverage is not asserted.",
                "Editor history settings are not changed; their limit is unknown (-1).",
                "Sample durations and sync ranges are not CPU cycles or pure waiting; no durations are summed.",
                "Verify Development IL2CPP provenance separately; do not pool with Release measurements."
            };
            try
            {
                if (!File.Exists(options.Input) || new FileInfo(options.Input).Length == 0)
                    throw new FileNotFoundException("Input raw is missing or empty.", options.Input);
                Profiler.enabled = false;
                ProfilerDriver.enabled = false;
                using (var threads = Open(output, "threads.csv"))
                using (var jobs = Open(output, "jobs-waits.csv"))
                using (var memory = Open(output, "memory.csv"))
                {
                    threads.WriteLine("frame,id,name,group,sampleCount");
                    jobs.WriteLine("frame,threadId,threadName,kind,name,startNs,durationNs,recursiveChildrenCount");
                    memory.WriteLine("frame,counter,unit,recorded,value,sourceThreadId");
                    summary.loadSucceeded = ProfilerDriver.LoadProfile(options.Input, false);
                    if (!summary.loadSucceeded) throw new InvalidDataException("ProfilerDriver.LoadProfile returned false.");
                    summary.firstLoadedFrame = ProfilerDriver.firstFrameIndex;
                    summary.lastLoadedFrame = ProfilerDriver.lastFrameIndex;
                    if (summary.firstLoadedFrame < 0 || summary.lastLoadedFrame < summary.firstLoadedFrame)
                        throw new InvalidDataException("The loaded profile has no frame range.");
                    int frame = summary.firstLoadedFrame;
                    while (frame <= summary.lastLoadedFrame)
                    {
                        summary.loadedFrames++;
                        ReadFrame(frame, summary, threads, jobs, memory);
                        if (frame == summary.lastLoadedFrame) break;
                        int next = ProfilerDriver.GetNextFrameIndex(frame);
                        if (next <= frame || next > summary.lastLoadedFrame)
                        {
                            errors.Add("Frame iteration stopped before the reported last frame.");
                            break;
                        }
                        frame = next;
                    }
                }
                summary.exportCompleted = true;
            }
            catch (Exception exception) { errors.Add(exception.GetType().Name + ": " + exception.Message); }
            finally
            {
                summary.availableGcFrames = summary.counters[0].available;
                summary.positiveGcFrames = summary.counters[0].positive;
                summary.recordedZeroGcFrames = summary.counters[0].zeros;
                if (summary.validFrames == 0) limitations.Add("No processed valid frame/thread views; loading may be incomplete.");
                if (summary.invalidFrames != 0) limitations.Add("Some loaded frames had no valid thread view.");
                if (!summary.foundSimulatorJobs) limitations.Add("No recognized simulator Job sample was observed.");
                if (!summary.foundPoseJobs) limitations.Add("No recognized ActorPoseJob sample was observed.");
                if (summary.availableGcFrames == 0) limitations.Add("GC allocation counter is unavailable: N/A, never zero.");
                else if (summary.positiveGcFrames == 0)
                    limitations.Add("GC counter recorded valid zeroes, but no positive GC control was observed; do not claim general zero allocation.");
                summary.errors = errors.ToArray();
                summary.limitations = limitations.ToArray();
                summary.diagnosticDataUsable = summary.loadSucceeded && summary.exportCompleted && errors.Count == 0
                    && summary.validFrames > 0 && (summary.foundSimulatorJobs || summary.foundPoseJobs)
                    && summary.availableGcFrames > 0;
                using (var writer = Open(output, "summary.json")) writer.Write(JsonUtility.ToJson(summary, true));
            }
            if (!summary.diagnosticDataUsable)
                throw new InvalidDataException("Profile export lacks usable Jobs/GC evidence; inspect " + Path.Combine(output, "summary.json"));
            Debug.Log("[StarEra.ProfileExport] Exported loaded diagnostic evidence only: " + output);
        }

        private static void ReadFrame(int frame, Summary summary, StreamWriter threads,
            StreamWriter jobs, StreamWriter memory)
        {
            var counters = new FrameCounters();
            bool anyThread = false;
            for (int threadIndex = 0; ; threadIndex++)
            {
                using (RawFrameDataView view = ProfilerDriver.GetRawFrameDataView(frame, threadIndex))
                {
                    if (!view.valid) break;
                    anyThread = true;
                    summary.threadRows++;
                    summary.samples += view.sampleCount;
                    Row(threads, frame, view.threadId, view.threadName, view.threadGroupName, view.sampleCount);
                    for (int index = 0; index < CounterNames.Length; index++)
                    {
                        int marker = view.GetMarkerId(CounterNames[index]);
                        if (marker == FrameDataView.invalidMarkerId || !view.HasCounterValue(marker)) continue;
                        long value = view.GetCounterValueAsLong(marker);
                        if (value < 0) throw new InvalidDataException("Negative GC/Memory counter: " + CounterNames[index]);
                        if (counters.Recorded[index] && counters.Values[index] != value) counters.Conflict[index] = true;
                        else if (!counters.Recorded[index])
                        {
                            counters.Recorded[index] = true;
                            counters.Values[index] = value;
                            counters.Threads[index] = view.threadId;
                        }
                    }
                    for (int sample = 0; sample < view.sampleCount; sample++)
                    {
                        string name = view.GetSampleName(sample);
                        string kind = Kind(name);
                        if (kind.Length == 0) continue;
                        if (kind == "SimulatorJob") summary.foundSimulatorJobs = true;
                        if (kind == "PoseJob") summary.foundPoseJobs = true;
                        if (kind == "SyncRangeNotPureWait") summary.syncRows++;
                        else if (kind == "JobCleanup") summary.cleanupRows++;
                        else if (kind == "RelatedJobMarker") summary.relatedJobRows++;
                        else summary.jobRows++;
                        Row(jobs, frame, view.threadId, view.threadName, kind, name,
                            view.GetSampleStartTimeNs(sample), view.GetSampleTimeNs(sample),
                            view.GetSampleChildrenCountRecursive(sample));
                    }
                }
            }
            if (!anyThread) summary.invalidFrames++;
            else
            {
                summary.validFrames++;
                if (summary.firstValidFrame < 0) summary.firstValidFrame = frame;
                summary.lastValidFrame = frame;
            }
            for (int index = 0; index < CounterNames.Length; index++)
            {
                bool recorded = counters.Recorded[index] && !counters.Conflict[index];
                var counter = summary.counters[index];
                if (counters.Conflict[index]) counter.conflicting++;
                if (recorded)
                {
                    counter.available++;
                    if (counters.Values[index] > 0) counter.positive++;
                    else counter.zeros++;
                }
                else counter.missing++;
                Row(memory, frame, counter.name, counter.unit, recorded,
                    recorded ? counters.Values[index].ToString(CultureInfo.InvariantCulture) : "N/A",
                    recorded ? counters.Threads[index].ToString(CultureInfo.InvariantCulture) : "N/A");
            }
        }

        private static StreamWriter Open(string output, string name)
            => new StreamWriter(new FileStream(Path.Combine(output, name), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read), new UTF8Encoding(false));

        private static void Row(StreamWriter writer, params object[] values)
        {
            for (int index = 0; index < values.Length; index++)
            {
                if (index != 0) writer.Write(',');
                string value = values[index] is IFormattable formatted
                    ? formatted.ToString(null, CultureInfo.InvariantCulture) : values[index]?.ToString() ?? string.Empty;
                writer.Write('"');
                writer.Write(value.Replace("\"", "\"\""));
                writer.Write('"');
            }
            writer.WriteLine();
        }

        private static Options Parse(string[] args)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int index = 0; index < args.Length; index++)
            {
                string key = args[index];
                if (key == null) throw new ArgumentException("Null launch argument.");
                if (!key.StartsWith("--profile-", StringComparison.Ordinal)) continue;
                if (key != "--profile-input" && key != "--profile-output") throw new ArgumentException("Unknown profile option.");
                if (values.ContainsKey(key) || ++index >= args.Length || string.IsNullOrWhiteSpace(args[index])
                    || args[index].StartsWith("-", StringComparison.Ordinal)) throw new ArgumentException("Duplicate or missing profile value.");
                values.Add(key, args[index]);
            }
            if (!values.TryGetValue("--profile-input", out string input)
                || !values.TryGetValue("--profile-output", out string output)
                || !Path.IsPathFullyQualified(input) || !Path.IsPathFullyQualified(output))
                throw new ArgumentException("Absolute --profile-input and --profile-output are required.");
            return new Options { Input = Path.GetFullPath(input), Output = Path.GetFullPath(output) };
        }

        private static string CreateOutput(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new ArgumentException("Absolute output required.");
            string full = Path.GetFullPath(path);
            if (File.Exists(full) || Directory.Exists(full)) throw new IOException("Refusing to reuse any existing output path.");
            Directory.CreateDirectory(full);
            return full;
        }

        private static bool HasToken(string name, string token)
        {
            if (string.IsNullOrEmpty(name)) return false;
            int offset = 0;
            while (offset < name.Length)
            {
                int index = name.IndexOf(token, offset, StringComparison.Ordinal);
                if (index < 0) return false;
                int end = index + token.Length;
                if ((index == 0 || !char.IsLetterOrDigit(name[index - 1]))
                    && (end == name.Length || !char.IsLetterOrDigit(name[end]))) return true;
                offset = end;
            }
            return false;
        }

        private static bool Simulator(string name)
        {
            for (int index = 0; index < SimulatorNames.Length; index++) if (HasToken(name, SimulatorNames[index])) return true;
            return false;
        }

        private static bool Pose(string name) => HasToken(name, "ActorPoseJob");

        private static string Kind(string name)
        {
            string job = Simulator(name) ? "SimulatorJob" : Pose(name) ? "PoseJob"
                : HasToken(name, "CopyActorsJob") ? "BridgeJob" : string.Empty;
            if (job.Length != 0)
            {
                if (name.EndsWith(" (Cleanup)", StringComparison.Ordinal)) return "JobCleanup";
                // Only the concrete Burst sample names verified in this Unity version prove execution.
                return name.EndsWith(" (Burst)", StringComparison.Ordinal) ? job : "RelatedJobMarker";
            }
            if (HasToken(name, "StarEra.Pose.Wait") || HasToken(name, "JobHandle.Complete")
                || HasToken(name, "WaitForJobGroupID") || HasToken(name, "Semaphore.WaitForSignal")) return "SyncRangeNotPureWait";
            return string.Empty;
        }
    }
}
