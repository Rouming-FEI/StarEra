using System;
using System.Collections.Generic;

namespace StarEra.Client.Benchmark
{
    public sealed class FtmObservationLog
    {
        public readonly RawBuffer<FtmDatum> Rows;
        private readonly Dictionary<ulong, int> lastRowByStart;
        private readonly long[] lastReceiptFrames;
        private readonly long[] lastReceiptQpcs;
        private readonly int[] occurrences;

        public FtmObservationLog(RawBuffer<FtmDatum> rows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (rows.Count != 0) throw new ArgumentException("Raw observation buffer must start empty.", nameof(rows));
            Rows = rows;
            int capacity = rows.Items.Length;
            lastRowByStart = new Dictionary<ulong, int>(capacity);
            lastReceiptFrames = new long[capacity];
            lastReceiptQpcs = new long[capacity];
            occurrences = new int[capacity];
        }

        public int DuplicateCount { get; private set; }
        public int RevisionCount { get; private set; }

        // Compare Start and all five duration bit patterns; receipt only updates statistics.
        // True means a new raw row was appended; false means duplicate or Rows.Overflow.
        public bool Record(FtmDatum datum)
        {
            bool existing = lastRowByStart.TryGetValue(datum.Start, out int previous);
            if (existing && SamePayload(Rows.Items[previous], datum))
            {
                // Check both increments before mutating evidence, so failure cannot wrap or partially count.
                int nextOccurrences = checked(occurrences[previous] + 1);
                int nextDuplicates = checked(DuplicateCount + 1);
                occurrences[previous] = nextOccurrences;
                DuplicateCount = nextDuplicates;
                lastReceiptFrames[previous] = datum.ReceiptFrame;
                lastReceiptQpcs[previous] = datum.ReceiptQpc;
                return false;
            }

            if (Rows.Count == Rows.Items.Length)
            {
                Rows.TryAdd(datum); // Marks sticky overflow without replacing the previous state.
                return false;
            }
            int nextRevisions = existing ? checked(RevisionCount + 1) : RevisionCount;
            int index = Rows.Count;
            if (!Rows.TryAdd(datum)) return false;
            lastRowByStart[datum.Start] = index;
            lastReceiptFrames[index] = datum.ReceiptFrame;
            lastReceiptQpcs[index] = datum.ReceiptQpc;
            occurrences[index] = 1;
            RevisionCount = nextRevisions;
            return true;
        }

        public long LastReceiptFrame(int rowIndex)
        {
            CheckRow(rowIndex);
            return lastReceiptFrames[rowIndex];
        }

        public long LastReceiptQpc(int rowIndex)
        {
            CheckRow(rowIndex);
            return lastReceiptQpcs[rowIndex];
        }

        public int Occurrences(int rowIndex)
        {
            CheckRow(rowIndex);
            return occurrences[rowIndex];
        }

        private void CheckRow(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= Rows.Count) throw new ArgumentOutOfRangeException(nameof(rowIndex));
        }

        private static bool SamePayload(FtmDatum left, FtmDatum right)
            => left.Start == right.Start && SameBits(left.CpuMs, right.CpuMs)
                && SameBits(left.MainMs, right.MainMs) && SameBits(left.PresentMs, right.PresentMs)
                && SameBits(left.RenderMs, right.RenderMs) && SameBits(left.GpuMs, right.GpuMs);

        private static bool SameBits(double left, double right)
            => BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);
    }
}
