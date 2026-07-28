using System;

namespace StarEra.Client.Benchmark
{
    public struct DrainReadiness
    {
        public int SampleFrames, Missing, Ambiguous, NoSuccessor, InvalidCpu, InvalidGpu;
        public bool ClockUnavailable;
        // GPU availability is reported separately; only complete CPU/source evidence gates export.
        public bool Ready => SampleFrames > 0 && !ClockUnavailable && Missing == 0 && Ambiguous == 0
            && NoSuccessor == 0 && InvalidCpu == 0;
    }

    public static class BenchmarkDrain
    {
        // Drain only: caller preallocates all scratch before sampling. No clock-origin proof is implied.
        public static DrainReadiness Check(BenchmarkCapture data, FrameMark[] marks,
            FtmDatum[] timings, FtmMatch[] matches, int[] occupants)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (marks == null) throw new ArgumentNullException(nameof(marks));
            if (timings == null) throw new ArgumentNullException(nameof(timings));
            if (matches == null) throw new ArgumentNullException(nameof(matches));
            if (occupants == null) throw new ArgumentNullException(nameof(occupants));
            int frameCount = data.Frames.Count;
            int timingCount = data.Ledger.Count;
            if (marks.Length < frameCount)
                throw new ArgumentException("Mark scratch must hold the managed history.", nameof(marks));
            if (matches.Length < frameCount)
                throw new ArgumentException("Match scratch must hold the managed history.", nameof(matches));
            if (timings.Length < timingCount)
                throw new ArgumentException("Timing scratch must hold the native history.", nameof(timings));
            if (occupants.Length < timingCount)
                throw new ArgumentException("Occupancy scratch must hold the native history.", nameof(occupants));
            if (frameCount > 0 && data.Frames.Items[frameCount - 1].Stage == BenchmarkStage.Sampling)
                throw new InvalidOperationException("Drain checks cannot run during sampling.");

            var readiness = new DrainReadiness();
            for (int i = 0; i < frameCount; i++)
            {
                BenchmarkFrame frame = data.Frames.Items[i];
                bool sample = frame.Stage == BenchmarkStage.Sampling;
                marks[i] = new FrameMark(frame.Sequence, frame.EntryQpc, sample);
                matches[i] = new FtmMatch(frame.Sequence, -1, FtmMatchStatus.Missing);
                if (sample) readiness.SampleFrames++;
            }
            for (int i = 0; i < timingCount; i++) timings[i] = data.Ledger.Get(i);
            ulong ftmFrequency = data.Environment?.ftmFrequency ?? 0;
            if (data.Clock.Frequency <= 0 || ftmFrequency == 0 || readiness.SampleFrames == 0)
            {
                readiness.ClockUnavailable = true;
                return readiness;
            }

            FtmFrameMapper.Map(marks, frameCount, timings, timingCount,
                data.Clock.Frequency, ftmFrequency, matches, occupants);
            for (int i = 0; i < frameCount; i++)
            {
                if (!marks[i].InSample) continue;
                switch (matches[i].Status)
                {
                    case FtmMatchStatus.Unique:
                        FtmDatum timing = timings[matches[i].TimingIndex];
                        if (!PositiveFinite(timing.CpuMs) || !PositiveFinite(timing.MainMs)) readiness.InvalidCpu++;
                        if (!PositiveFinite(timing.GpuMs)) readiness.InvalidGpu++;
                        break;
                    case FtmMatchStatus.Ambiguous: readiness.Ambiguous++; break;
                    case FtmMatchStatus.NoSuccessor: readiness.NoSuccessor++; break;
                    default: readiness.Missing++; break;
                }
            }
            return readiness;
        }

        private static bool PositiveFinite(double value)
            => value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
