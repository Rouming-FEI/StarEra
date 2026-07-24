using System;

namespace StarEra.Client.Benchmark
{
    public enum BenchmarkStage { Preparing, Warming, Sampling, Draining }

    public struct BenchmarkFrame
    {
        public BenchmarkStage Stage;
        public long Sequence, EntryQpc, NextEntryQpc, UpdateEndQpc, LateStartQpc, LateEndQpc;
        public long VisibilityTicks, FtmTicks;
        public int UnityFrame, TickCount;
        public int FtmReturned, FtmDuplicates, FtmChanges, FtmRevisions;
        public long FtmReceiptQpc;
        public ulong TickStart, TickEnd;
        public double DebtSeconds;
        public float Alpha;
        public BenchmarkPhases Phases;
        public VisibilityCounts Visibility;
        public BenchmarkCombatCounts Combat;
        public bool Focused, ConfigValid;
    }

    [Serializable]
    public class BenchmarkEnvironment
    {
        public string backend, unity, buildGuid, quality, graphicsApi, cpu, gpu, operatingSystem;
        public int width, height, memoryMB, gpuMemoryMB, processorCount, vSyncCount, targetFrameRate;
        public bool development, ftmEnabled;
        public long qpcFrequency;
        public ulong ftmFrequency;
        public double amortizedReadTicks;
    }

    public sealed class BenchmarkCapture
    {
        public readonly BenchmarkOptions Options;
        public readonly BenchmarkClock Clock;
        public readonly RawBuffer<BenchmarkFrame> Frames = new RawBuffer<BenchmarkFrame>(131072);
        public readonly RawBuffer<BenchmarkTick> Ticks = new RawBuffer<BenchmarkTick>(8192);
        public readonly RawBuffer<FtmDatum> Observations = new RawBuffer<FtmDatum>(131072);
        public readonly FtmLedger Ledger = new FtmLedger(131072);
        public readonly RawBuffer<BenchmarkMarker> Markers = new RawBuffer<BenchmarkMarker>(16);
        public readonly FtmObservationLog ObservationLog;
        public readonly FrameMark[] DrainMarks = new FrameMark[BenchmarkOptions.FrameCapacity];
        public readonly FtmDatum[] DrainTimings = new FtmDatum[BenchmarkOptions.FrameCapacity];
        public readonly FtmMatch[] DrainMatches = new FtmMatch[BenchmarkOptions.FrameCapacity];
        public readonly int[] DrainOccupants = new int[BenchmarkOptions.FrameCapacity];

        public BenchmarkEnvironment Environment;
        public BenchmarkCorrectness Correctness;
        public bool CorrectnessRan, SimulationBurst, PoseBurst;
        public string Failure;
        public long SampleStartQpc, SampleStopQpc;
        public ulong WarmupTick;
        public double WarmupSeconds, FinalDebtSeconds;
        public int ClampedFrames;

        public BenchmarkCapture(BenchmarkOptions options, BenchmarkClock clock)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            Clock = clock ?? throw new ArgumentNullException(nameof(clock));
            ObservationLog = new FtmObservationLog(Observations);
        }
    }
}
