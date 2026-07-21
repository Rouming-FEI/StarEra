using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace StarEra.Client.Benchmark
{
    public sealed class BenchmarkClock
    {
        public long Frequency { get; }

        // Includes the loop, monotonic checks and measurement boundary calls.
        public double AmortizedReadTicks { get; }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        private long previous;

        [DllImport("kernel32.dll", ExactSpelling = true,
            CallingConvention = CallingConvention.Winapi, SetLastError = true)]
        private static extern int QueryPerformanceCounter(out long value);

        [DllImport("kernel32.dll", ExactSpelling = true,
            CallingConvention = CallingConvention.Winapi, SetLastError = true)]
        private static extern int QueryPerformanceFrequency(out long value);
#endif

        public BenchmarkClock()
        {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            if (QueryPerformanceFrequency(out long frequency) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "QueryPerformanceFrequency failed.");
            if (frequency <= 0)
                throw new InvalidOperationException("QPC frequency must be positive.");
            Frequency = frequency;

            previous = ReadCounter();
            if (previous < 0) throw new InvalidOperationException("QPC timestamp must be nonnegative.");
            Read();
            for (int i = 0; i < 64; i++) Read();

            long start = Read();
            for (int i = 0; i < 256; i++) Read();
            long end = Read();
            AmortizedReadTicks = (end - start) / 256d;
#else
            throw new PlatformNotSupportedException("BenchmarkClock requires Windows QPC.");
#endif
        }

        // This clock belongs to the benchmark's main-thread sampling path.
        public long Read()
        {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            long current = ReadCounter();
            if (current < previous) throw new InvalidOperationException("QPC moved backwards.");
            previous = current;
            return current;
#else
            throw new PlatformNotSupportedException("BenchmarkClock requires Windows QPC.");
#endif
        }

        public double Milliseconds(long start, long end)
        {
            if (start < 0) throw new ArgumentOutOfRangeException(nameof(start));
            if (end < start) throw new ArgumentOutOfRangeException(nameof(end));
            long elapsed = end - start;
            return elapsed / (double)Frequency * 1000d;
        }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        private static long ReadCounter()
        {
            if (QueryPerformanceCounter(out long value) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "QueryPerformanceCounter failed.");
            return value;
        }
#endif
    }
}
