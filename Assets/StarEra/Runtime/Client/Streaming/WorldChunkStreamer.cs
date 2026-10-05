using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Streaming
{
    public enum WorldChunkState { Absent, Queued, Loading, Creating, Ready, Failed }
    public sealed class WorldChunkStreamer : IDisposable
    {
        private sealed class Entry
        {
            public AssetLoadQueue<GameObject>.Lease Lease;
            public FrameWorkScheduler.Ticket Work;
            public GameObject Instance;
            public WorldChunkState State;
            public string Error;
        }
        private readonly Scene scene;
        private readonly WorldChunkPlan plan;
        private readonly AssetLoadQueue<GameObject> queue;
        private readonly FrameWorkScheduler work = new FrameWorkScheduler();
        private readonly Entry[] entries = new Entry[WorldChunkPlan.Count];
        private readonly List<Entry> retiring = new List<Entry>();
        private readonly GameObject staging;
        private bool disposed;
        public WorldChunkStreamer(Scene scene, IAssetLoadSource<GameObject> source = null, WorldChunkPlan plan = null)
        {
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("Chunk owner scene must be loaded.", nameof(scene));
            this.scene = scene; this.plan = plan ?? new WorldChunkPlan();
            queue = new AssetLoadQueue<GameObject>(source ?? new AddressablePrefabSource());
            staging = new GameObject("ChunkStaging"); staging.SetActive(false);
            SceneManager.MoveGameObjectToScene(staging, scene);
        }
        public int ReadyCount { get { int count = 0; foreach (var entry in entries) if (entry?.State == WorldChunkState.Ready) count++; return count; } }
        public int LeaseCount => queue.LeaseCount;
        public int RetiringCount => retiring.Count;
        public double LastPumpMilliseconds { get; private set; }
        public int OverBudgetFrames { get; private set; }
        public bool IsReady(float2 position)
        {
            int index = WorldChunkPlan.Locate(position);
            return !disposed && index >= 0 && entries[index]?.State == WorldChunkState.Ready
                && entries[index].Instance != null && entries[index].Instance.activeInHierarchy;
        }
        public string Error(float2 position)
        { int index = WorldChunkPlan.Locate(position); return index >= 0 ? entries[index]?.Error : "Outside map bounds."; }
        public WorldChunkState State(int index)
        { WorldChunkPlan.Origin(index); return entries[index]?.State ?? WorldChunkState.Absent; }
        public void Pump(float2 position, float2 velocity, double now)
        {
            if (disposed) throw new ObjectDisposedException(nameof(WorldChunkStreamer));
            plan.Evaluate(position, velocity, now);
            long start = Stopwatch.GetTimestamp();
            try
            {
                for (int index = retiring.Count - 1; index >= 0; index--)
                    if (retiring[index].Instance == null)
                    { retiring[index].Lease.Dispose(); retiring.RemoveAt(index); }
                for (int index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    if (!plan.Wanted(index))
                    { if (entry != null) { Retire(entry); entries[index] = null; } continue; }
                    if (entry == null)
                        entries[index] = entry = new Entry { Lease = queue.Acquire(plan.Address(index), plan.Priority(index)) };
                    if (entry.State != WorldChunkState.Failed) entry.Lease.Reprioritize(plan.Priority(index));
                }
                queue.Pump(now);
                for (int index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    if (entry == null || entry.State == WorldChunkState.Failed) continue;
                    if (entry.Work != null)
                    {
                        if (entry.Work.State == FrameWorkState.Failed)
                        { entry.Error = entry.Work.Error?.Message ?? "Chunk creation failed."; Retire(entry); entry.State = WorldChunkState.Failed; }
                        continue;
                    }
                    if (entry.Lease.State == AssetLoadState.Failed)
                    { entry.State = WorldChunkState.Failed; entry.Error = entry.Lease.Error; }
                    else if (entry.Lease.State == AssetLoadState.Ready)
                    { entry.State = WorldChunkState.Creating; entry.Work = work.Schedule(Create(index, entry)); }
                    else entry.State = entry.Lease.State == AssetLoadState.Loading ? WorldChunkState.Loading : WorldChunkState.Queued;
                }
                work.Pump();
            }
            finally
            {
                LastPumpMilliseconds = (Stopwatch.GetTimestamp() - start) * (1000.0 / Stopwatch.Frequency);
                if (LastPumpMilliseconds > 5 && OverBudgetFrames < int.MaxValue) OverBudgetFrames++;
            }
        }
        private IEnumerator Create(int index, Entry entry)
        {
            entry.Instance = UnityEngine.Object.Instantiate(entry.Lease.Result, staging.transform, false);
            entry.Instance.SetActive(false); entry.Instance.transform.SetParent(null);
            SceneManager.MoveGameObjectToScene(entry.Instance, scene);
            float2 origin = WorldChunkPlan.Origin(index);
            entry.Instance.transform.SetPositionAndRotation(new Vector3(origin.x, 0, origin.y), Quaternion.identity);
            entry.Instance.name = "WorldChunk_" + index;
            yield return null;
            entry.Instance.SetActive(true); entry.State = WorldChunkState.Ready;
        }
        private void Retire(Entry entry)
        {
            entry.Work?.Dispose(); entry.Work = null;
            if (entry.Instance != null)
            {
                entry.Instance.SetActive(false); UnityEngine.Object.Destroy(entry.Instance);
                retiring.Add(new Entry { Instance = entry.Instance, Lease = entry.Lease });
                entry.Instance = null;
            }
            else entry.Lease?.Dispose();
            entry.Lease = null;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var entry in entries) if (entry != null) Retire(entry);
            Array.Clear(entries, 0, entries.Length); work.Dispose();
            UnityEngine.Object.Destroy(staging);
            if (retiring.Count == 0) queue.Dispose();
            else
            {
                var roots = new GameObject[retiring.Count];
                for (int index = 0; index < roots.Length; index++) roots[index] = retiring[index].Instance;
                var host = new GameObject("ChunkReleaseGuard");
                UnityEngine.Object.DontDestroyOnLoad(host);
                host.AddComponent<ChunkReleaseGuard>().Initialize(queue, roots);
            }
            retiring.Clear();
        }
    }

    internal sealed class ChunkReleaseGuard : MonoBehaviour
    {
        private AssetLoadQueue<GameObject> queue;
        private GameObject[] roots;
        internal void Initialize(AssetLoadQueue<GameObject> value, GameObject[] pending) { queue = value; roots = pending; }
        private void Update()
        {
            foreach (var root in roots) if (root != null) return;
            queue.Dispose(); queue = null; Destroy(gameObject);
        }
        private void OnDestroy() { queue?.Dispose(); queue = null; }
    }
}
