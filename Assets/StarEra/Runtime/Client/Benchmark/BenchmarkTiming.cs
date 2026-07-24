using System;
using System.Collections.Generic;

namespace StarEra.Client.Benchmark
{
    public struct FrameMark
    {
        public long Sequence;
        public long EntryQpc;
        public bool InSample;

        public FrameMark(long sequence, long entryQpc, bool inSample)
        {
            Sequence = sequence;
            EntryQpc = entryQpc;
            InSample = inSample;
        }
    }

    public struct FtmDatum
    {
        public ulong Start;
        public double CpuMs;
        public double MainMs;
        public double PresentMs;
        public double RenderMs;
        public double GpuMs;
        public long ReceiptFrame;
        public long ReceiptQpc;

        public FtmDatum(ulong start, double cpuMs, double mainMs, double presentMs,
            double renderMs, double gpuMs, long receiptFrame, long receiptQpc)
        {
            Start = start;
            CpuMs = cpuMs;
            MainMs = mainMs;
            PresentMs = presentMs;
            RenderMs = renderMs;
            GpuMs = gpuMs;
            ReceiptFrame = receiptFrame;
            ReceiptQpc = receiptQpc;
        }
    }

    public enum FtmMatchStatus { Missing, Unique, Ambiguous, NoSuccessor }

    public struct FtmMatch
    {
        public long FrameSequence;
        public int TimingIndex;
        public FtmMatchStatus Status;

        public FtmMatch(long frameSequence, int timingIndex, FtmMatchStatus status)
        {
            FrameSequence = frameSequence;
            TimingIndex = timingIndex;
            Status = status;
        }
    }

    public static class TimingStats
    {
        // May sort values[0..count) in place; caller owns validity filtering.
        // Empty input returns NaN; non-finite input and invalid quantiles are rejected.
        public static double NearestRank(double[] values, int count, double quantile)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (count < 0 || count > values.Length) throw new ArgumentOutOfRangeException(nameof(count));
            if (double.IsNaN(quantile) || quantile < 0 || quantile > 1)
                throw new ArgumentOutOfRangeException(nameof(quantile));
            for (int i = 0; i < count; i++)
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i]))
                    throw new ArgumentException("Samples must be finite.", nameof(values));
            if (count == 0) return double.NaN;

            Array.Sort(values, 0, count);
            int rank = Math.Max(1, (int)Math.Ceiling(quantile * count));
            return values[rank - 1];
        }
    }

    public sealed class FtmLedger
    {
        private readonly FtmDatum[] rows;
        private readonly Dictionary<ulong, int> indexByStart;

        public FtmLedger(int cap)
        {
            if (cap <= 0) throw new ArgumentOutOfRangeException(nameof(cap));
            rows = new FtmDatum[cap];
            indexByStart = new Dictionary<ulong, int>(cap);
        }

        public int Count { get; private set; }
        public int DuplicateCount { get; private set; }
        public int RevisionCount { get; private set; }
        public bool Overflow { get; private set; }

        public void Ingest(FtmDatum datum)
        {
            if (datum.Start == 0) throw new ArgumentOutOfRangeException(nameof(datum));
            if (indexByStart.TryGetValue(datum.Start, out int index))
            {
                DuplicateCount++;
                FtmDatum current = rows[index];
                bool revised = false;
                current.CpuMs = CompleteMetric(current.CpuMs, datum.CpuMs, true, ref revised);
                current.MainMs = CompleteMetric(current.MainMs, datum.MainMs, true, ref revised);
                current.PresentMs = CompleteMetric(current.PresentMs, datum.PresentMs, false, ref revised);
                current.RenderMs = CompleteMetric(current.RenderMs, datum.RenderMs, true, ref revised);
                current.GpuMs = CompleteMetric(current.GpuMs, datum.GpuMs, true, ref revised);
                if (revised)
                {
                    rows[index] = current;
                    RevisionCount++;
                }
                return;
            }

            if (Count == rows.Length)
            {
                Overflow = true;
                return;
            }
            indexByStart.Add(datum.Start, Count);
            rows[Count++] = datum;
        }

        public FtmDatum Get(int index)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            return rows[index];
        }

        private static double CompleteMetric(double current, double next,
            bool positive, ref bool revised)
        {
            if (IsValidMetric(current, positive) || !IsValidMetric(next, positive)) return current;
            revised = true;
            return next;
        }

        private static bool IsValidMetric(double value, bool positive)
            => !double.IsNaN(value) && !double.IsInfinity(value) && (positive ? value > 0 : value >= 0);
    }

    public static class FtmFrameMapper
    {
        // Requires a separately verified common clock origin. May sort the timing prefix.
        // destination[i] belongs to frames[i]; all entries participate, including non-sample frames.
        // Unique TimingIndex refers to the resulting timings array; other statuses use -1.
        public static void Map(FrameMark[] frames, int frameCount, FtmDatum[] timings,
            int timingCount, long qpcFreq, ulong ftmFreq, FtmMatch[] destination)
        {
            PrepareMap(frames, frameCount, timings, timingCount, qpcFreq, ftmFreq, destination);
            MapPrepared(frames, frameCount, timings, timingCount, qpcFreq, ftmFreq, destination, new int[timingCount]);
        }

        private static void PrepareMap(FrameMark[] frames, int frameCount, FtmDatum[] timings,
            int timingCount, long qpcFreq, ulong ftmFreq, FtmMatch[] destination)
        {
            if (frames == null) throw new ArgumentNullException(nameof(frames));
            if (timings == null) throw new ArgumentNullException(nameof(timings));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (frameCount < 0 || frameCount > frames.Length)
                throw new ArgumentOutOfRangeException(nameof(frameCount));
            if (timingCount < 0 || timingCount > timings.Length)
                throw new ArgumentOutOfRangeException(nameof(timingCount));
            if (destination.Length < frameCount)
                throw new ArgumentException("Output must hold every managed frame.", nameof(destination));
            if (qpcFreq <= 0) throw new ArgumentOutOfRangeException(nameof(qpcFreq));
            if (ftmFreq == 0) throw new ArgumentOutOfRangeException(nameof(ftmFreq));
            for (int i = 0; i < frameCount; i++)
                if (frames[i].EntryQpc < 0) throw new ArgumentOutOfRangeException(nameof(frames));

            SortNativePrefix(timings, timingCount);
            for (int i = 0; i < timingCount; i++)
                if (timings[i].Start == 0 || (i > 0 && timings[i - 1].Start == timings[i].Start))
                    throw new ArgumentException("Native starts must be nonzero and unique.", nameof(timings));

        }

        private static void MapPrepared(FrameMark[] frames, int frameCount, FtmDatum[] timings,
            int timingCount, long qpcFreq, ulong ftmFreq, FtmMatch[] destination, int[] occupants)
        {
            for (int i = 0; i < frameCount; i++)
            {
                int predecessor = FindPredecessor((ulong)frames[i].EntryQpc,
                    (ulong)qpcFreq, timings, timingCount, ftmFreq);
                FtmMatchStatus status;
                if (predecessor < 0) status = FtmMatchStatus.Missing;
                else if (predecessor == timingCount - 1) status = FtmMatchStatus.NoSuccessor;
                else
                {
                    status = FtmMatchStatus.Unique;
                    occupants[predecessor]++;
                }
                destination[i] = new FtmMatch(frames[i].Sequence,
                    status == FtmMatchStatus.Unique ? predecessor : -1, status);
            }

            for (int i = 0; i < frameCount; i++)
                if (destination[i].Status == FtmMatchStatus.Unique &&
                    occupants[destination[i].TimingIndex] != 1)
                    destination[i] = new FtmMatch(frames[i].Sequence, -1, FtmMatchStatus.Ambiguous);
        }

        // The caller owns occupancy scratch; the existing export overload keeps its allocation behavior.
        public static void Map(FrameMark[] frames, int frameCount, FtmDatum[] timings,
            int timingCount, long qpcFreq, ulong ftmFreq, FtmMatch[] destination, int[] occupants)
        {
            PrepareMap(frames, frameCount, timings, timingCount, qpcFreq, ftmFreq, destination);
            if (occupants == null) throw new ArgumentNullException(nameof(occupants));
            if (occupants.Length < timingCount)
                throw new ArgumentException("Occupancy scratch must hold the timing prefix.", nameof(occupants));
            Array.Clear(occupants, 0, timingCount);
            MapPrepared(frames, frameCount, timings, timingCount, qpcFreq, ftmFreq, destination, occupants);
        }

        private static int FindPredecessor(ulong qpc, ulong qpcFrequency,
            FtmDatum[] timings, int count, ulong ftmFrequency)
        {
            int low = 0;
            int high = count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (CompareFractions(qpc, qpcFrequency, timings[middle].Start, ftmFrequency) >= 0)
                    low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }

        // Continued-fraction comparison keeps every tick and never multiplies 64-bit operands.
        private static int CompareFractions(ulong left, ulong leftDivisor,
            ulong right, ulong rightDivisor)
        {
            bool inverted = false;
            while (true)
            {
                ulong leftWhole = left / leftDivisor;
                ulong rightWhole = right / rightDivisor;
                if (leftWhole != rightWhole)
                {
                    int comparison = leftWhole.CompareTo(rightWhole);
                    return inverted ? -comparison : comparison;
                }

                ulong leftRemainder = left % leftDivisor;
                ulong rightRemainder = right % rightDivisor;
                if (leftRemainder == 0 || rightRemainder == 0)
                {
                    int comparison = leftRemainder == rightRemainder ? 0 : leftRemainder == 0 ? -1 : 1;
                    return inverted ? -comparison : comparison;
                }

                left = leftDivisor;
                leftDivisor = leftRemainder;
                right = rightDivisor;
                rightDivisor = rightRemainder;
                inverted = !inverted;
            }
        }

        private static void SortNativePrefix(FtmDatum[] timings, int count)
        {
            // Array.Sort with IComparer creates a Comparison delegate in Unity's installed BCL.
            // Iterative heapsort moves whole raw records without allocating or touching the tail.
            for (int root = count / 2 - 1; root >= 0; root--) SiftDown(timings, root, count);
            for (int end = count - 1; end > 0; end--)
            {
                FtmDatum largest = timings[0];
                timings[0] = timings[end];
                timings[end] = largest;
                SiftDown(timings, 0, end);
            }
        }

        private static void SiftDown(FtmDatum[] timings, int root, int count)
        {
            FtmDatum value = timings[root];
            while (root < count / 2)
            {
                int child = root * 2 + 1;
                if (child + 1 < count && timings[child].Start < timings[child + 1].Start) child++;
                if (value.Start >= timings[child].Start) break;
                timings[root] = timings[child];
                root = child;
            }
            timings[root] = value;
        }
    }
}
