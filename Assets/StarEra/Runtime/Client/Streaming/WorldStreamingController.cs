using System;
using System.Collections.Generic;
using StarEra.Networking;
using Unity.Mathematics;
using UnityEngine;

namespace StarEra.Client.Streaming
{
    [DefaultExecutionOrder(1000)]
    public sealed class WorldStreamingController : MonoBehaviour
    {
        public WorldChunkStreamer Stream { get; private set; }
        private CombatSceneController source;
        private NetworkCombatController online;
        private IAssetLoadSource<GameObject> assets;
        private GameObject oldGround;
        private bool groundWasActive, hasPosition;
        private float2 previous;
        private double previousTime;
        public bool IsLoading { get; private set; } = true;
        public string LoadingMessage { get; private set; } = "Loading area...";
        public void Initialize(CombatSceneController source, IAssetLoadSource<GameObject> assets = null)
        {
            if (Stream != null || this.source != null) throw new InvalidOperationException("World streaming already initialized.");
            if (source == null || source.gameObject != gameObject) throw new ArgumentException("Streaming must share its combat owner.", nameof(source));
            if (NetworkEntry.Role == NetworkRole.Server) throw new InvalidOperationException("Server has no streamed presentation.");
            this.assets = assets;
            this.source = source; online = source.GetComponent<NetworkCombatController>();
            Begin();
        }
        private void Begin()
        {
            Stream = new WorldChunkStreamer(gameObject.scene, assets);
            IsLoading = true; LoadingMessage = "Loading area...";
            foreach (var root in gameObject.scene.GetRootGameObjects())
                if (root.name == "ArenaGround") { oldGround = root; groundWasActive = root.activeSelf; root.SetActive(false); }
        }
        private void OnEnable() { if (source != null && Stream == null) Begin(); }
        private IReadOnlyList<ActorView> CurrentViews => online != null ? online.Views : source != null ? source.Views : null;
        private void LateUpdate()
        {
            if (Stream == null || source == null) return;
            bool hasPlayer = online != null ? online.HasPlayer : source.ActorCount > 0;
            if (!hasPlayer)
            {
                if (hasPosition)
                { Stream.Dispose(); Stream = new WorldChunkStreamer(gameObject.scene, assets); }
                IsLoading = true; LoadingMessage = "Waiting for player..."; hasPosition = false; return;
            }
            var state = online != null ? online.PlayerSnapshot : source.PlayerSnapshot;
            float2 position = state.Position;
            var views = CurrentViews;
            if (views != null)
                foreach (var view in views)
                    if (view != null && view.ActorId == state.Id)
                    { position = new float2(view.transform.position.x, view.transform.position.z); break; }
            double now = Time.unscaledTimeAsDouble;
            float2 velocity = hasPosition && now > previousTime ? (position - previous) / (float)(now - previousTime) : float2.zero;
            Stream.Pump(position, velocity, now);
            previous = position; previousTime = now; hasPosition = true;
            IsLoading = !Stream.IsReady(position);
            LoadingMessage = !IsLoading ? "" : Stream.Error(position) == null ? "Loading area..." : "Area unavailable. Re-enter the map to retry.";
            if (views != null)
                foreach (var view in views)
                {
                    if (view == null) continue;
                    var point = view.transform.position;
                    bool ready = Stream.IsReady(new float2(point.x, point.z));
                    if (view.gameObject.activeSelf != ready) view.gameObject.SetActive(ready);
                }
        }
        private void OnGUI()
        {
            if (Stream != null && IsLoading)
                GUI.Label(new Rect(Screen.width / 2f - 220, 40, 440, 40), LoadingMessage);
        }
        private void OnDisable()
        {
            Stream?.Dispose(); Stream = null; hasPosition = false;
            if (oldGround != null) oldGround.SetActive(groundWasActive);
            var views = CurrentViews;
            if (views != null)
                foreach (var view in views) if (view != null) view.gameObject.SetActive(gameObject.activeInHierarchy);
        }
        private void OnDestroy() { Stream?.Dispose(); Stream = null; }
    }
}
