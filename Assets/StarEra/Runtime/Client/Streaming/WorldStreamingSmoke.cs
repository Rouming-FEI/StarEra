using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using StarEra.Networking;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client.Streaming
{
    [Serializable] public sealed class WorldStreamingReport
    {
        public bool passed, teleport, boundary, bundlesLoaded;
        public int visited, frames, starts, released, activeHandles, overBudgetFrames;
        public double pumpP95Milliseconds, pumpP99Milliseconds, pumpMaxMilliseconds;
        public string unity;
    }
    public sealed class WorldStreamingSmoke : MonoBehaviour
    {
        public WorldStreamingReport Report { get; private set; }
        private bool running;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => SceneManager.sceneLoaded -= Loaded;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
#if !UNITY_SERVER
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--world-streaming-smoke") >= 0)
                SceneManager.sceneLoaded += Loaded;
#endif
        }
        private static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "GrayboxCombat") return;
            SceneManager.sceneLoaded -= Loaded;
            try
            {
                if (NetworkEntry.IsOnline) throw new InvalidOperationException("World smoke requires an offline session.");
                CombatSceneController source = null;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var candidate in root.GetComponentsInChildren<CombatSceneController>(true))
                    { if (source != null) throw new InvalidOperationException("Duplicate combat owner."); source = candidate; }
                if (source == null || source.Views.Count != 0) throw new InvalidOperationException("World smoke must start before combat.");
                source.AutomaticTicks = false; source.enabled = false; source.GetComponent<CombatInput>().enabled = false;
                if (source.Orbit != null) source.Orbit.enabled = false;
                if (source.Hud != null) source.Hud.gameObject.SetActive(false);
                var host = new GameObject("WorldStreamingSmoke"); SceneManager.MoveGameObjectToScene(host, scene);
                var smoke = host.AddComponent<WorldStreamingSmoke>(); smoke.StartCoroutine(Finish(smoke));
            }
            catch (Exception error) { UnityEngine.Debug.LogException(error); GameExit.Request(2); }
        }
        private static IEnumerator Finish(WorldStreamingSmoke smoke)
        {
            using var routine = smoke.Run() as IDisposable;
            var iterator = (IEnumerator)routine;
            while (true)
            {
                bool next = false; Exception failure = null;
                try { next = iterator.MoveNext(); } catch (Exception error) { failure = error; }
                if (failure != null) { UnityEngine.Debug.LogException(failure); GameExit.Request(2); yield break; }
                if (!next) break;
                yield return iterator.Current;
            }
            UnityEngine.Debug.Log("[StarEra.WorldStreaming] RESULT " + JsonUtility.ToJson(smoke.Report));
            GameExit.Request(smoke.Report != null && smoke.Report.passed ? 0 : 2);
        }
        public IEnumerator Run()
        {
            if (running) throw new InvalidOperationException("World smoke is already running.");
            running = true; Report = null;
            var source = new AddressablePrefabSource();
            var samples = new List<double>(512);
            var watch = Stopwatch.StartNew();
            var result = new WorldStreamingReport { unity = Application.unityVersion };
            try
            {
                using (var stream = new WorldChunkStreamer(gameObject.scene, source,
                    new WorldChunkPlan(loadRadius: 10, keepRadius: 20)))
                {
                    for (int stage = 0; stage < 66; stage++)
                    {
                        float2 point = stage < 64 ? WorldChunkPlan.Origin(stage) + 64
                            : stage == 64 ? new float2(64) : new float2(128.1f, 64);
                        do
                        {
                            if (watch.Elapsed.TotalSeconds > 60 || samples.Count >= 16384)
                                throw new InvalidOperationException("World traversal exceeded its bounded window.");
                            stream.Pump(point, 0, watch.Elapsed.TotalSeconds);
                            samples.Add(stream.LastPumpMilliseconds);
                            if (stream.Error(point) != null) throw new InvalidOperationException(stream.Error(point));
                            yield return null;
                        } while (!stream.IsReady(point));
                        if (stage < 64)
                        {
                            var root = GameObject.Find("WorldChunk_" + stage);
                            float2 origin = WorldChunkPlan.Origin(stage);
                            if (root == null || root.scene != gameObject.scene
                                || root.transform.position != new Vector3(origin.x, 0, origin.y)
                                || root.GetComponentInChildren<BoxCollider>() == null)
                                throw new InvalidOperationException("Chunk content geometry or scene ownership is invalid.");
                            result.visited++;
                        }
                        else if (stage == 64) result.teleport = !stream.IsReady(new float2(960));
                        else result.boundary = stream.IsReady(new float2(127.9f, 64)) && stream.IsReady(point);
                    }
                    result.overBudgetFrames = stream.OverBudgetFrames;
                    foreach (var unused in AssetBundle.GetAllLoadedAssetBundles()) result.bundlesLoaded = true;
                }
                // The independent guard waits for Unity's deferred Destroy before releasing the final leases.
                yield return null; yield return null;
                result.starts = source.Started; result.released = source.Released; result.activeHandles = source.ActiveHandles;
                result.frames = samples.Count; samples.Sort();
                result.pumpP95Milliseconds = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
                result.pumpP99Milliseconds = samples[(int)Math.Ceiling(samples.Count * 0.99) - 1];
                result.pumpMaxMilliseconds = samples[samples.Count - 1];
                result.passed = result.visited == 64 && result.teleport && result.boundary && result.bundlesLoaded
                    && result.starts >= 65 && result.starts == result.released && result.activeHandles == 0;
                Report = result;
                if (!result.passed) throw new InvalidOperationException("World streaming lifecycle evidence is incomplete.");
            }
            finally { running = false; }
        }
    }
}
