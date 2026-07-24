using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace StarEra.Client.Benchmark
{
    internal static class BenchmarkCsv
    {
        internal static void Write(BenchmarkCapture capture, FtmDatum[] timings,
            FtmMatch[] matches, bool clockVerified)
        {
            WriteFrames(capture, matches, clockVerified);
            WritePhases(capture);
            WriteTicks(capture);
            WriteTimings(capture.Options.OutputPath, "ftm.csv", timings, timings.Length);
            WriteTimings(capture.Options.OutputPath, "ftm-observations.csv",
                capture.Observations.Items, capture.Observations.Count, capture.ObservationLog);
            using (var writer = Open(capture.Options.OutputPath, "marker-events.csv"))
            {
                writer.WriteLine("frameSequence,startQpc,endQpc,requestedMs");
                for (int i = 0; i < capture.Markers.Count; i++)
                {
                    var marker = capture.Markers.Items[i];
                    Row(writer, marker.FrameSequence, marker.StartQpc, marker.EndQpc, marker.RequestedMs);
                }
            }
        }

        private static void WriteFrames(BenchmarkCapture capture, FtmMatch[] matches, bool verified)
        {
            using (var writer = Open(capture.Options.OutputPath, "frames.csv"))
            {
                writer.WriteLine("stage,sequence,unityFrame,entryQpc,nextEntryQpc,updateEndQpc,lateStartQpc,"
                    + "lateEndQpc,tickStart,tickEnd,tickCount,debtSeconds,alpha,alive,dead,views,eligible,"
                    + "frustum,fullViewport,focused,configValid,ftmStatus,ftmIndex,ftmClockVerified,"
                    + "visibilityTicks,ftmTicks,hits,deaths,respawns,actions,ftmReturned,ftmDuplicates,"
                    + "ftmChanges,ftmRevisions,ftmReceiptQpc");
                for (int i = 0; i < capture.Frames.Count; i++)
                {
                    var frame = capture.Frames.Items[i];
                    var visibility = frame.Visibility;
                    var combat = frame.Combat;
                    Row(writer, frame.Stage, frame.Sequence, frame.UnityFrame, frame.EntryQpc,
                        frame.NextEntryQpc, frame.UpdateEndQpc, frame.LateStartQpc, frame.LateEndQpc,
                        frame.TickStart, frame.TickEnd, frame.TickCount, frame.DebtSeconds, frame.Alpha,
                        combat.Alive, capture.Options.ActorCount - combat.Alive, visibility.Views,
                        visibility.Eligible, visibility.Frustum, visibility.FullViewport, frame.Focused,
                        frame.ConfigValid, matches[i].Status, matches[i].TimingIndex, verified,
                        frame.VisibilityTicks, frame.FtmTicks, combat.Hits, combat.Deaths,
                        combat.Respawns, combat.Actions, frame.FtmReturned, frame.FtmDuplicates,
                        frame.FtmChanges, frame.FtmRevisions, frame.FtmReceiptQpc);
                }
            }
        }

        private static void WritePhases(BenchmarkCapture capture)
        {
            using (var writer = Open(capture.Options.OutputPath, "phases.csv"))
            {
                writer.WriteLine("stage,sequence,commandTicks,tickCallTicks,simulationScheduleTicks,"
                    + "copyPrepareTicks,poseScheduleTicks,poseCompleteTicks,completeAndPublishTicks,"
                    + "eventDeliveryTicks,mainThreadPoseTicks,feedbackTicks,visibilityTicks,ftmCollectTicks");
                for (int i = 0; i < capture.Frames.Count; i++)
                {
                    var frame = capture.Frames.Items[i];
                    var phase = frame.Phases;
                    Row(writer, frame.Stage, frame.Sequence, phase.Command, phase.TickCalls,
                        phase.SimulationSchedule, phase.CopyPrepare, phase.PoseSchedule,
                        phase.PoseComplete, phase.CompleteAndPublish, phase.EventDelivery,
                        phase.MainThreadPose, phase.Feedback, frame.VisibilityTicks, frame.FtmTicks);
                }
            }
        }

        private static void WriteTicks(BenchmarkCapture capture)
        {
            using (var writer = Open(capture.Options.OutputPath, "ticks.csv"))
            {
                writer.WriteLine("tick,commandStartQpc,commandEndQpc,callStartQpc,callEndQpc");
                for (int i = 0; i < capture.Ticks.Count; i++)
                {
                    var tick = capture.Ticks.Items[i];
                    Row(writer, tick.Tick, tick.CommandStart, tick.CommandEnd, tick.CallStart, tick.CallEnd);
                }
            }
        }

        private static void WriteTimings(string directory, string name, FtmDatum[] rows, int count,
            FtmObservationLog observations = null)
        {
            using (var writer = Open(directory, name))
            {
                writer.WriteLine("index,frameStartTimestamp,cpuMs,mainMs,presentMs,renderMs,gpuMs,"
                    + "receiptFrame,receiptQpc,occurrences,lastReceiptFrame,lastReceiptQpc");
                for (int i = 0; i < count; i++)
                {
                    var row = rows[i];
                    Row(writer, i, row.Start, row.CpuMs, row.MainMs, row.PresentMs,
                        row.RenderMs, row.GpuMs, row.ReceiptFrame, row.ReceiptQpc,
                        observations != null ? (object)observations.Occurrences(i) : "N/A",
                        observations != null ? (object)observations.LastReceiptFrame(i) : "N/A",
                        observations != null ? (object)observations.LastReceiptQpc(i) : "N/A");
                }
            }
        }

        internal static StreamWriter Open(string directory, string name)
            => new StreamWriter(new FileStream(Path.Combine(directory, name), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read), new UTF8Encoding(false));

        private static void Row(StreamWriter writer, params object[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i != 0) writer.Write(',');
                string value;
                if (values[i] is double doubleValue)
                    value = doubleValue.ToString("R", CultureInfo.InvariantCulture);
                else if (values[i] is float floatValue)
                    value = floatValue.ToString("R", CultureInfo.InvariantCulture);
                else if (values[i] is IFormattable formattable)
                    value = formattable.ToString(null, CultureInfo.InvariantCulture);
                else value = values[i]?.ToString() ?? string.Empty;
                if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) writer.Write(value);
                else
                {
                    writer.Write('"');
                    writer.Write(value.Replace("\"", "\"\""));
                    writer.Write('"');
                }
            }
            writer.WriteLine();
        }
    }
}
