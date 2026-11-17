using System;
using System.IO;
using NUnit.Framework;
using StarEra.Client.Benchmark;

namespace StarEra.Tests
{
    public class BenchmarkOptionsTests
    {
        private static string[] Args(string mode = "DotsJobs", string count = "200", string id = "trial_01")
            => new[] { "player.exe", "--benchmark", "--benchmark-mode", mode,
                "--benchmark-count", count, "--benchmark-id", id,
                "--benchmark-output", Path.Combine(Path.GetTempPath(), "StarEraBenchmark") };

        [Test]
        public void NormalLaunchHasNoBenchmarkOptions()
        {
            Assert.That(BenchmarkOptions.Parse(new[] { "player.exe", "--dots" }), Is.Null);
            Assert.Throws<ArgumentNullException>(() => BenchmarkOptions.Parse(null));
        }

        [TestCase("ReferenceMain", 200)]
        [TestCase("ReferenceJobs", 500)]
        [TestCase("DotsJobs", 200)]
        public void FormalProtocolIsFixed(string mode, int count)
        {
            var options = BenchmarkOptions.Parse(Args(mode, count.ToString()));
            Assert.That(options.Mode.ToString(), Is.EqualTo(mode));
            Assert.That(options.ActorCount, Is.EqualTo(count));
            Assert.That(options.RunId, Is.EqualTo("trial_01"));
            Assert.That(Path.IsPathFullyQualified(options.OutputPath), Is.True);
            Assert.That(options.Preflight, Is.False);
            Assert.That(options.WarmupSeconds, Is.EqualTo(10));
            Assert.That(options.SampleSeconds, Is.EqualTo(60));
            Assert.That(options.WarmupTicks, Is.EqualTo(600ul));
        }

        [Test]
        public void PreflightUsesASeparateShortProtocol()
        {
            var args = Args();
            Array.Resize(ref args, args.Length + 1);
            args[args.Length - 1] = "--benchmark-preflight";
            var options = BenchmarkOptions.Parse(args);
            Assert.That(options.Preflight, Is.True);
            Assert.That(options.SampleSeconds, Is.EqualTo(3));
            Assert.That(options.WarmupSeconds, Is.EqualTo(2));
            Assert.That(options.WarmupTicks, Is.EqualTo(120ul));
        }

        [TestCase("dotsjobs", "200", "valid")]
        [TestCase("3", "200", "valid")]
        [TestCase("DotsJobs", "201", "valid")]
        [TestCase("DotsJobs", "500", "../escape")]
        [TestCase("DotsJobs", "500", "")]
        public void RejectsInvalidModeCountOrRunId(string mode, string count, string id)
            => Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(Args(mode, count, id)));

        [TestCase("--benchmark-mode")]
        [TestCase("--benchmark-count")]
        [TestCase("--benchmark-id")]
        [TestCase("--benchmark-output")]
        public void RejectsMissingRequiredValues(string key)
        {
            var args = new System.Collections.Generic.List<string>(Args());
            int index = args.IndexOf(key);
            args.RemoveRange(index, 2);
            Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(args.ToArray()));
        }

        [TestCase("--benchmark", "")]
        [TestCase("--benchmark-count", "500")]
        [TestCase("--benchmark-typo", "200")]
        public void RejectsDuplicateOrUnknownBenchmarkFlags(string key, string value)
        {
            var args = new System.Collections.Generic.List<string>(Args()) { key };
            if (value.Length > 0) args.Add(value);
            Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(args.ToArray()));
        }

        [Test]
        public void RejectsRelativeOutputAndOrphanFlags()
        {
            var args = Args();
            args[args.Length - 1] = "relative/output";
            Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(args));
            Assert.Throws<ArgumentException>(() => BenchmarkOptions.Parse(new[] { "--benchmark-count", "200" }));
        }
    }
}
