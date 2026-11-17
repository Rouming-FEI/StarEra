using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using StarEra.Simulation;

namespace StarEra.Client.Benchmark
{
    public enum BenchmarkMode { ReferenceMain, ReferenceJobs, DotsJobs }

    public sealed class BenchmarkOptions
    {
        public const uint Seed = 424242;
        public const int FrameCapacity = 131072;
        public const int TickCapacity = 8192;
        public BenchmarkMode Mode { get; private set; }
        public int ActorCount { get; private set; }
        public string RunId { get; private set; }
        public string OutputPath { get; private set; }
        public bool Preflight { get; private set; }
        public double WarmupSeconds => Preflight ? 2 : 10;
        public double SampleSeconds => Preflight ? 3 : 60;
        public ulong WarmupTicks => Preflight ? 120ul : 600ul;

        public static BenchmarkOptions Parse(string[] args)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string arg in args)
                if (arg == null) throw new ArgumentException("Null launch argument.", nameof(args));
            for (int index = 0; index < args.Length; index++)
            {
                string key = args[index];
                if (!key.StartsWith("--benchmark", StringComparison.Ordinal)) continue;
                if (values.ContainsKey(key)) throw new ArgumentException("Duplicate option: " + key);
                if (key == "--benchmark" || key == "--benchmark-preflight")
                {
                    values.Add(key, string.Empty);
                    continue;
                }
                if (key != "--benchmark-mode" && key != "--benchmark-count"
                    && key != "--benchmark-id" && key != "--benchmark-output")
                    throw new ArgumentException("Unknown option: " + key);
                if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException("Missing value: " + key);
                values.Add(key, args[index]);
            }
            if (values.Count == 0) return null;
            if (!values.ContainsKey("--benchmark")) throw new ArgumentException("Missing --benchmark.");
            string modeName = Required(values, "--benchmark-mode");
            if (modeName != "ReferenceMain" && modeName != "ReferenceJobs" && modeName != "DotsJobs")
                throw new ArgumentException("Unsupported benchmark mode.");
            if (!int.TryParse(Required(values, "--benchmark-count"), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int count) || (count != 200 && count != 500))
                throw new ArgumentException("Benchmark count must be 200 or 500.");
            BenchmarkScenario.ValidateCount(count);
            string id = Required(values, "--benchmark-id");
            if (!Regex.IsMatch(id, "\\A[A-Za-z0-9_-]{1,80}\\z"))
                throw new ArgumentException("Run ID must contain 1-80 ASCII letters, digits, '_' or '-'.");
            string output = Required(values, "--benchmark-output");
            if (!Path.IsPathFullyQualified(output)) throw new ArgumentException("Output must be an absolute path.");
            return new BenchmarkOptions
            {
                Mode = (BenchmarkMode)Enum.Parse(typeof(BenchmarkMode), modeName), ActorCount = count,
                RunId = id, OutputPath = Path.GetFullPath(output),
                Preflight = values.ContainsKey("--benchmark-preflight")
            };
        }

        private static string Required(Dictionary<string, string> values, string key)
        {
            if (!values.TryGetValue(key, out string value) || string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Missing required option: " + key);
            return value;
        }
    }
}
