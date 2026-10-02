using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace StarEra.Client.Streaming
{
    [Serializable]
    public sealed class StreamingLoadReport
    {
        public bool passed, bundlesLoaded;
        public int created, frames, starts, released, activeHandles, overBudgetFrames;
        public double pumpP95Milliseconds, pumpP99Milliseconds, pumpMaxMilliseconds, readySeconds;
        public string address, unity;
    }
    public sealed class StreamingLoadProbe : MonoBehaviour
    {
        public StreamingLoadReport Report { get; private set; }
        private bool running;
        public IEnumerator Run()
        {
            if (running) throw new InvalidOperationException("The streaming probe is already running.");
            running = true; Report = null;
            var source = new AddressablePrefabSource();
            using var queue = new AssetLoadQueue<GameObject>(source);
            using var scheduler = new FrameWorkScheduler();
            var instances = new List<GameObject>(16);
            var samples = new List<double>(128);
            var watch = Stopwatch.StartNew();
            var inactive = new GameObject("StreamingProbeInactive");
            inactive.SetActive(false);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(inactive, gameObject.scene);
            const string key = "starera/v1/probe/player";
            using var cancelled = queue.Acquire(key, 3);
            using var first = queue.Acquire(key, 2);
            using var second = queue.Acquire(key, 1);
            var report = new StreamingLoadReport { address = key, unity = Application.unityVersion };
            try
            {
                queue.Pump(0); cancelled.Dispose();
                var work = scheduler.Schedule(CreateInstances(first, inactive.transform, instances, report, watch));
                int overBudget = 0;
                while (work.State == FrameWorkState.Running)
                {
                    if (watch.Elapsed.TotalSeconds > 20 || samples.Count == 4096)
                        throw new InvalidOperationException("Streaming probe exceeded its bounded time/sample window.");
                    long start = Stopwatch.GetTimestamp();
                    queue.Pump(watch.Elapsed.TotalSeconds); scheduler.Pump();
                    double elapsed = (Stopwatch.GetTimestamp() - start) * (1000.0 / Stopwatch.Frequency);
                    samples.Add(elapsed); if (elapsed > 5) overBudget++;
                    yield return null;
                }
                if (work.State != FrameWorkState.Completed) throw new InvalidOperationException("Streaming work failed.", work.Error);
                report.bundlesLoaded = false;
                foreach (var unused in AssetBundle.GetAllLoadedAssetBundles()) report.bundlesLoaded = true;
                foreach (var instance in instances) UnityEngine.Object.Destroy(instance);
                // Destroy is deferred. Keep the shared asset alive until the instances have actually left the scene.
                yield return null;
                foreach (var instance in instances)
                    if (instance != null) throw new InvalidOperationException("A probe instance survived cleanup.");
                instances.Clear();
                UnityEngine.Object.Destroy(inactive);
                yield return null;
                first.Dispose();
                if (source.ActiveHandles != 1 || second.State != AssetLoadState.Ready)
                    throw new InvalidOperationException("A shared asset was released while another consumer still owned it.");
                second.Dispose(); queue.Pump(watch.Elapsed.TotalSeconds);
                report.frames = samples.Count; report.overBudgetFrames = overBudget;
                report.starts = source.Started; report.released = source.Released; report.activeHandles = source.ActiveHandles;
                samples.Sort();
                report.pumpP95Milliseconds = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
                report.pumpP99Milliseconds = samples[(int)Math.Ceiling(samples.Count * 0.99) - 1];
                report.pumpMaxMilliseconds = samples[samples.Count - 1];
                report.passed = report.created == 16 && report.frames >= 16 && report.bundlesLoaded
                    && report.starts == 1 && report.released == 1 && report.activeHandles == 0
                    && queue.EntryCount == 0 && cancelled.State == AssetLoadState.Cancelled;
                Report = report;
                if (!report.passed) throw new InvalidOperationException("Streaming probe lifecycle checks failed.");
            }
            finally
            {
                foreach (var instance in instances) if (instance != null) UnityEngine.Object.Destroy(instance);
                if (inactive != null) UnityEngine.Object.Destroy(inactive);
                running = false;
            }
        }
        private IEnumerator CreateInstances(AssetLoadQueue<GameObject>.Lease lease, Transform inactive,
            List<GameObject> instances, StreamingLoadReport report, Stopwatch watch)
        {
            while (lease.State != AssetLoadState.Ready)
            {
                if (lease.State == AssetLoadState.Failed || lease.State == AssetLoadState.Cancelled)
                    throw new InvalidOperationException("Probe asset could not be loaded: " + lease.Error);
                yield return null;
            }
            report.readySeconds = watch.Elapsed.TotalSeconds;
            for (int index = 0; index < 16; index++)
            {
                var instance = UnityEngine.Object.Instantiate(lease.Result, inactive, false);
                instances.Add(instance);
                instance.name = "StreamingProbe_" + index;
                instance.SetActive(false);
                instance.transform.SetParent(null);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, gameObject.scene);
                instance.transform.SetPositionAndRotation(new Vector3(12 + index * 2, 1, 16), Quaternion.identity);
                instance.SetActive(true); report.created++;
                yield return null;
            }
        }
    }
}
