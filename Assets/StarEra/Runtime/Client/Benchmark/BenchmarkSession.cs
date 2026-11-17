using System;
using System.Collections.Generic;
using System.Collections;
using System.IO;
using System.Threading;
using UnityEngine;

namespace StarEra.Client.Benchmark
{
    [DefaultExecutionOrder(-10000)]
    [RequireComponent(typeof(ActorViewVisibility))]
    public sealed class BenchmarkSession : MonoBehaviour
    {
        private BenchmarkCapture capture;
        private BenchmarkBattle battle;
        private BenchmarkVisibility visibility;
        private Camera camera;
        private ActorViewVisibility owner;
        private readonly BenchmarkPacer pacer = new BenchmarkPacer();
        private readonly FrameTiming[] timings = new FrameTiming[64];
        private static readonly int[] MarkerFrames = { 20, 27, 39, 57, 66, 80 };
        private static readonly int[] MarkerMilliseconds = { 60, 100, 60, 100, 60, 100 };
        private BenchmarkStage stage;
        private long stageStart, previousEntry;
        private int rowIndex = -1, drainFrames, qualityIndex;
        private bool initialized, framePending, screenshotReady, done;
        public IReadOnlyList<ActorView> Views => battle?.Views;
        public void ReleaseResources()
        {
            done = true;
            initialized = framePending = false;
            StopAllCoroutines();
            if (owner != null) owner.Release();
            owner = null;
            var owned = battle;
            battle = null;
            owned?.Dispose();
        }

        public void Initialize(BenchmarkOptions options, ActorView player, ActorView enemy, ActorView elite, Camera camera)
        {
            if (initialized || done) throw new InvalidOperationException("Benchmark already initialized or released.");
            if (camera == null) throw new ArgumentNullException(nameof(camera));
            if (options == null) throw new ArgumentNullException(nameof(options));
            Directory.CreateDirectory(options.OutputPath);
            foreach (string path in Directory.GetFiles(options.OutputPath))
                // The Runner writes host.json and Unity opens player.log before scene initialization.
                if (Path.GetFileName(path) != "host.json" && Path.GetFileName(path) != "player.log")
                    throw new IOException("Benchmark output already contains evidence: " + path);
            int quality = Array.IndexOf(QualitySettings.names, "Balanced");
            if (quality < 0) throw new InvalidOperationException("Balanced quality missing.");
            qualityIndex = quality;
            QualitySettings.SetQualityLevel(quality, true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Application.runInBackground = true;
            if (!Application.isEditor) Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            this.camera = camera;
            camera.orthographic = true;
            camera.orthographicSize = 70;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 500;
            camera.transform.position = new Vector3(64, 200, -8.8f);
            camera.transform.LookAt(new Vector3(64, 1, 64));
            var clock = new BenchmarkClock();
            capture = new BenchmarkCapture(options, clock);
            capture.Environment = Environment();
            if (options.Preflight)
            {
                capture.Correctness = BenchmarkPreflight.RunCorrectness(options.ActorCount);
                capture.CorrectnessRan = true;
                GC.Collect();
            }
            try
            {
                battle = new BenchmarkBattle(options.Mode, options.ActorCount, player, enemy, elite, gameObject.scene, clock);
                visibility = new BenchmarkVisibility(camera, battle.Views);
                owner = GetComponent<ActorViewVisibility>();
                owner.Initialize(battle.Views, CompleteNow);
                stage = BenchmarkStage.Preparing;
                stageStart = clock.Read();
                initialized = true;
            }
            catch { ReleaseResources(); throw; }
        }

        private void Start() { if (initialized) StartCoroutine(PrepareScreenshot()); }

        private void Update()
        {
            if (!initialized || done || !UnityEngine.Rendering.SplashScreen.isFinished) return;
            try
            {
                long entry = capture.Clock.Read();
                double dt = previousEntry == 0 ? 0 : capture.Clock.Milliseconds(previousEntry, entry) / 1000;
                if (capture.Frames.Count > 0) capture.Frames.Items[capture.Frames.Count - 1].NextEntryQpc = entry;
                previousEntry = entry;
                BenchmarkStage previousStage = stage;
                if (!AdvanceStage(entry)) return;
                if (stage != previousStage && (stage == BenchmarkStage.Warming || stage == BenchmarkStage.Sampling)) dt = 0;
                int ticks;
                float alpha;
                if (stage == BenchmarkStage.Preparing)
                {
                    ticks = (int)Math.Min(4ul, 16ul - battle.Tick);
                    alpha = 1;
                }
                else
                {
                    int remaining = stage == BenchmarkStage.Warming
                        ? (int)(capture.Options.WarmupTicks - battle.Tick) : int.MaxValue;
                    ticks = remaining == 0 ? 0 : pacer.Advance(dt, remaining);
                    alpha = remaining == 0 ? 1 : pacer.Alpha;
                }
                var frame = new BenchmarkFrame
                {
                    Stage = stage, Sequence = capture.Frames.Count + 1, UnityFrame = Time.frameCount,
                    EntryQpc = entry, TickStart = battle.Tick, TickCount = ticks,
                    Alpha = alpha, DebtSeconds = pacer.DebtSeconds, Focused = Application.isFocused,
                    ConfigValid = Screen.width == 1920 && Screen.height == 1080
                        && QualitySettings.GetQualityLevel() == qualityIndex && QualitySettings.vSyncCount == 0
                        && Application.targetFrameRate == -1 && camera.enabled && camera.orthographic
                        && camera.orthographicSize == 70
                };
                rowIndex = capture.Frames.Count;
                if (!capture.Frames.TryAdd(frame)) throw new InvalidOperationException("Frame buffer overflow.");
                InjectPreparingMarker(frame.Sequence);
                battle.BeginFrame(ticks, alpha, capture.Ticks, ref capture.Frames.Items[rowIndex].Phases);
                framePending = true;
                capture.Frames.Items[rowIndex].UpdateEndQpc = capture.Clock.Read();
            }
            catch (Exception error) { Fail(error); }
        }

        private bool AdvanceStage(long entry)
        {
            double elapsed = capture.Clock.Milliseconds(stageStart, entry) / 1000;
            if (stage == BenchmarkStage.Preparing && screenshotReady && capture.Markers.Count == 6 && elapsed >= 4)
            {
                stage = BenchmarkStage.Warming;
                stageStart = entry;
                pacer.Reset();
                capture.Environment = Environment();
            }
            else if (stage == BenchmarkStage.Warming && battle.Tick == capture.Options.WarmupTicks
                && elapsed >= capture.Options.WarmupSeconds)
            {
                capture.WarmupTick = battle.Tick;
                capture.WarmupSeconds = elapsed;
                stage = BenchmarkStage.Sampling;
                stageStart = capture.SampleStartQpc = entry;
                pacer.Reset();
            }
            else if (stage == BenchmarkStage.Sampling && elapsed >= capture.Options.SampleSeconds)
            {
                capture.SampleStopQpc = entry;
                capture.FinalDebtSeconds = pacer.DebtSeconds;
                capture.ClampedFrames = pacer.ClampedFrames;
                stage = BenchmarkStage.Draining;
                stageStart = entry;
            }
            else if (stage == BenchmarkStage.Draining)
            {
                var readiness = default(DrainReadiness);
                if (drainFrames >= 8)
                    readiness = BenchmarkDrain.Check(capture, capture.DrainMarks, capture.DrainTimings,
                        capture.DrainMatches, capture.DrainOccupants);
                if (readiness.Ready || elapsed >= 5)
                {
                    if (!readiness.Ready)
                        capture.Failure = "Drain incomplete after 5s: samples=" + readiness.SampleFrames
                            + " missing=" + readiness.Missing + " ambiguous=" + readiness.Ambiguous
                            + " noSuccessor=" + readiness.NoSuccessor + " invalidCpu=" + readiness.InvalidCpu
                            + " invalidGpu=" + readiness.InvalidGpu + " clockUnavailable=" + readiness.ClockUnavailable;
                    Export();
                    return false;
                }
            }
            return true;
        }

        private void InjectPreparingMarker(long sequence)
        {
            if (stage != BenchmarkStage.Preparing) return;
            for (int index = 0; index < MarkerFrames.Length; index++)
            {
                if (sequence != MarkerFrames[index]) continue;
                long start = capture.Clock.Read();
                Thread.Sleep(MarkerMilliseconds[index]);
                if (!capture.Markers.TryAdd(new BenchmarkMarker { FrameSequence = sequence,
                    RequestedMs = MarkerMilliseconds[index], StartQpc = start, EndQpc = capture.Clock.Read() }))
                    throw new InvalidOperationException("Marker buffer overflow.");
            }
        }

        private void LateUpdate()
        {
            if (!framePending || done) return;
            try
            {
                ref var frame = ref capture.Frames.Items[rowIndex];
                frame.LateStartQpc = capture.Clock.Read();
                battle.FinishFrame(ref frame.Phases);
                framePending = false;
                frame.TickEnd = battle.Tick;
                frame.Combat = battle.Counts;
                capture.SimulationBurst = battle.SimulationBurstActive;
                capture.PoseBurst = battle.PoseBurstActive;
                long start = capture.Clock.Read();
                frame.Visibility = visibility.Count();
                frame.VisibilityTicks = capture.Clock.Read() - start;
                start = capture.Clock.Read();
                CollectTimings(frame.Sequence, ref frame);
                frame.FtmTicks = capture.Clock.Read() - start;
                frame.LateEndQpc = capture.Clock.Read();
                if (stage == BenchmarkStage.Draining) drainFrames++;
            }
            catch (Exception error) { Fail(error); }
        }

        private void CollectTimings(long sequence, ref BenchmarkFrame frame)
        {
            FrameTimingManager.CaptureFrameTimings();
            uint count = FrameTimingManager.GetLatestTimings((uint)timings.Length, timings);
            if (count > timings.Length) throw new InvalidOperationException("Unexpected FTM result count.");
            long receipt = capture.Clock.Read();
            int duplicates = capture.ObservationLog.DuplicateCount;
            int revisions = capture.ObservationLog.RevisionCount;
            int observations = capture.Observations.Count;
            for (int index = 0; index < count; index++)
            {
                var timing = timings[index];
                var datum = new FtmDatum(timing.frameStartTimestamp, timing.cpuFrameTime,
                    timing.cpuMainThreadFrameTime, timing.cpuMainThreadPresentWaitTime,
                    timing.cpuRenderThreadFrameTime, timing.gpuFrameTime, sequence, receipt);
                capture.ObservationLog.Record(datum);
                if (capture.Observations.Overflow) throw new InvalidOperationException("FTM observation buffer overflow.");
                if (datum.Start == 0) continue;
                capture.Ledger.Ingest(datum);
                if (capture.Ledger.Overflow) throw new InvalidOperationException("FTM ledger overflow.");
            }
            frame.FtmReturned = (int)count;
            frame.FtmDuplicates = capture.ObservationLog.DuplicateCount - duplicates;
            frame.FtmRevisions = capture.ObservationLog.RevisionCount - revisions;
            frame.FtmChanges = capture.Observations.Count - observations;
            frame.FtmReceiptQpc = receipt;
        }

        private IEnumerator PrepareScreenshot()
        {
            while (!UnityEngine.Rendering.SplashScreen.isFinished
                || capture.Clock.Milliseconds(stageStart, capture.Clock.Read()) < 3000) yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D texture = null;
            try
            {
                texture = ScreenCapture.CaptureScreenshotAsTexture(1);
                File.WriteAllBytes(Path.Combine(capture.Options.OutputPath, "prepare.png"), texture.EncodeToPNG());
                screenshotReady = true;
            }
            catch (Exception error) { Fail(error); }
            finally { if (texture != null) Destroy(texture); }
        }

        private void CompleteNow()
        {
            if (battle == null || !framePending) return;
            var phases = default(BenchmarkPhases);
            battle.FinishFrame(ref phases);
            framePending = false;
        }

        private void Fail(Exception error)
        {
            if (done) return;
            capture.Failure = error.ToString();
            try { CompleteNow(); }
            catch (Exception completion) { capture.Failure += "\n" + completion; }
            Export();
        }

        private void Export()
        {
            if (done) return;
            done = true;
            if (FrameTimingManager.GetCpuTimerFrequency() != capture.Environment.ftmFrequency)
                capture.Failure = "FTM CPU timer frequency changed during the run.";
            bool passed = false;
            try { passed = BenchmarkExporter.Export(capture); }
            catch (Exception error) { Debug.LogException(error); }
            Debug.Log("[StarEra.Benchmark] passed=" + passed + " output=" + capture.Options.OutputPath);
            if (!Application.isEditor) GameExit.Request(passed ? 0 : 2);
        }

        private void OnDisable() { if (initialized) CompleteNow(); }
        private void OnDestroy() => ReleaseResources();

        private BenchmarkEnvironment Environment()
        {
#if ENABLE_IL2CPP
            const string backend = "IL2CPP";
#else
            const string backend = "Mono";
#endif
            return new BenchmarkEnvironment
            {
                backend = backend, development = Debug.isDebugBuild, unity = Application.unityVersion,
                buildGuid = Application.buildGUID, quality = QualitySettings.names[QualitySettings.GetQualityLevel()],
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(), cpu = SystemInfo.processorType,
                gpu = SystemInfo.graphicsDeviceName, operatingSystem = SystemInfo.operatingSystem,
                width = Screen.width, height = Screen.height, memoryMB = SystemInfo.systemMemorySize,
                gpuMemoryMB = SystemInfo.graphicsMemorySize, processorCount = SystemInfo.processorCount,
                vSyncCount = QualitySettings.vSyncCount, targetFrameRate = Application.targetFrameRate,
                ftmEnabled = FrameTimingManager.IsFeatureEnabled(), qpcFrequency = capture.Clock.Frequency,
                ftmFrequency = FrameTimingManager.GetCpuTimerFrequency(), amortizedReadTicks = capture.Clock.AmortizedReadTicks
            };
        }
    }

    public sealed class BenchmarkPacer
    {
        public double DebtSeconds { get; private set; }
        public ulong TotalTicks { get; private set; }
        public int ClampedFrames { get; private set; }
        public float Alpha => (float)Math.Min(1, DebtSeconds * 60);
        public int Advance(double elapsedSeconds, int remaining = int.MaxValue)
        {
            if (elapsedSeconds < 0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds)
                || double.IsInfinity(DebtSeconds + elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            if (remaining < 0) throw new ArgumentOutOfRangeException(nameof(remaining));
            DebtSeconds += elapsedSeconds;
            double available = Math.Floor(DebtSeconds * 60 + 1e-9);
            if (available > 4) ClampedFrames++;
            int ticks = Math.Min(remaining, (int)Math.Min(4, available));
            DebtSeconds = Math.Max(0, DebtSeconds - ticks / 60d);
            TotalTicks += (ulong)ticks;
            return ticks;
        }
        public void Reset() { DebtSeconds = 0; TotalTicks = 0; ClampedFrames = 0; }
    }
}
