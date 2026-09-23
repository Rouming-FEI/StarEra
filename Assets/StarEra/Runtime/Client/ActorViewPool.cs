using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StarEra.Client
{
    public sealed class ActorViewPool : IDisposable
    {
        private readonly Scene scene;
        private struct Entry
        {
            public ActorView View, Template;
            public int Id;
            public uint Generation;
            public double Returned;
        }
        private readonly int capacity;
        private readonly double idleSeconds;
        private readonly List<Entry> idle = new List<Entry>(64);
        private readonly Dictionary<ActorView, Entry> leased = new Dictionary<ActorView, Entry>();
        private double lastTime = double.NegativeInfinity;
        private bool disposed;
        public int CachedCount => idle.Count;
        public ActorViewPool(Scene scene, int capacity = 64, double idleSeconds = 5)
        {
            if (!scene.IsValid() || !scene.isLoaded) throw new ArgumentException("A loaded owner scene is required.", nameof(scene));
            if (capacity < 0 || capacity > 1024 || double.IsNaN(idleSeconds) || double.IsInfinity(idleSeconds)
                || idleSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.scene = scene; this.capacity = capacity; this.idleSeconds = idleSeconds;
        }
        public ActorView Rent(ActorView template, int id, uint generation, double now)
        {
            if (disposed) throw new ObjectDisposedException(nameof(ActorViewPool));
            if (template == null || id <= 0 || generation == 0) throw new ArgumentException("A template and actor life are required.");
            Trim(now);
            int selected = -1;
            for (int index = idle.Count - 1; index >= 0; index--)
            {
                var candidate = idle[index];
                if (candidate.Template != template) continue;
                if (selected < 0) selected = index;
                if (candidate.Id == id && candidate.Generation == generation) { selected = index; break; }
            }
            ActorView view;
            if (selected >= 0) { view = idle[selected].View; idle.RemoveAt(selected); }
            else
            {
                view = UnityEngine.Object.Instantiate(template);
                view.transform.SetParent(null);
                SceneManager.MoveGameObjectToScene(view.gameObject, scene);
            }
            view.Bind(id);
            view.gameObject.SetActive(false);
            leased.Add(view, new Entry { View = view, Template = template, Id = id, Generation = generation });
            return view;
        }
        public void Return(ActorView view, double now)
        {
            if (ReferenceEquals(view, null) || !leased.TryGetValue(view, out var entry))
                throw new ArgumentException("The view is not leased by this pool.", nameof(view));
            Trim(now);
            leased.Remove(view);
            if (view == null) return;
            view.gameObject.SetActive(false);
            if (capacity == 0) { UnityEngine.Object.Destroy(view.gameObject); return; }
            if (idle.Count == capacity) Evict(0);
            entry.Returned = now;
            idle.Add(entry);
        }
        public void Trim(double now)
        {
            if (double.IsNaN(now) || double.IsInfinity(now) || now < lastTime)
                throw new ArgumentOutOfRangeException(nameof(now));
            lastTime = now;
            for (int index = idle.Count - 1; index >= 0; index--)
                if (idle[index].View == null || now - idle[index].Returned >= idleSeconds) Evict(index);
        }
        private void Evict(int index)
        {
            var view = idle[index].View;
            idle.RemoveAt(index);
            if (view != null) UnityEngine.Object.Destroy(view.gameObject);
        }
        public void Clear()
        {
            foreach (var pair in leased)
                if (pair.Key != null) UnityEngine.Object.Destroy(pair.Key.gameObject);
            leased.Clear();
            for (int index = idle.Count - 1; index >= 0; index--) Evict(index);
        }
        public void Dispose() { Clear(); disposed = true; }
    }
}
