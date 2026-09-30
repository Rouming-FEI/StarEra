using System;
using System.Collections.Generic;

namespace StarEra.Client.Streaming
{
    public enum AssetLoadState { Queued, Loading, Ready, Failed, Cancelled }
    public interface IAssetLoadOperation<T> : IDisposable where T : class
    {
        bool IsDone { get; }
        T Result { get; }
        string Error { get; }
    }
    public interface IAssetLoadSource<T> where T : class
    {
        IAssetLoadOperation<T> Start(string key);
    }
    public sealed class AssetLoadQueue<T> : IDisposable where T : class
    {
        internal sealed class Entry
        {
            public string Key, Error;
            public ulong Order;
            public int Attempts;
            public double RetryAt;
            public AssetLoadState State;
            public IAssetLoadOperation<T> Operation;
            public readonly List<Lease> Leases = new List<Lease>();
        }
        public sealed class Lease : IDisposable
        {
            private readonly AssetLoadQueue<T> owner;
            private readonly Entry entry;
            private bool released;
            internal float Priority;
            internal Lease(AssetLoadQueue<T> owner, Entry entry, float priority)
            { this.owner = owner; this.entry = entry; Priority = priority; }
            public AssetLoadState State => released || owner.disposed ? AssetLoadState.Cancelled : entry.State;
            public T Result => State == AssetLoadState.Ready ? entry.Operation.Result
                : throw new InvalidOperationException("The asset lease is not ready.");
            public string Error => State == AssetLoadState.Failed ? entry.Error : null;
            public void Reprioritize(float priority)
            {
                ValidatePriority(priority);
                if (released || owner.disposed) throw new ObjectDisposedException(nameof(Lease));
                Priority = priority;
            }
            public void Dispose()
            {
                if (released) return;
                released = true;
                if (!owner.disposed) owner.Release(entry, this);
            }
        }
        private readonly IAssetLoadSource<T> source;
        private readonly int concurrency, startsPerPump, capacity, maxLeases, maxAttempts;
        private readonly double retryDelay;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly List<Entry> scan = new List<Entry>();
        private double lastTime = double.NegativeInfinity;
        private ulong order;
        private bool disposed;
        public int InFlight { get; private set; }
        public int EntryCount => entries.Count;
        public int LeaseCount { get; private set; }
        public AssetLoadQueue(IAssetLoadSource<T> source, int concurrency = 2, int startsPerPump = 2,
            int capacity = 128, int maxLeases = 256, int maxAttempts = 3, double retryDelay = 0.25)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            if (concurrency < 1 || concurrency > 64 || startsPerPump < 1 || startsPerPump > 64
                || capacity < 1 || capacity > 4096 || maxLeases < 1 || maxLeases > 16384
                || maxAttempts < 1 || maxAttempts > 8 || double.IsNaN(retryDelay) || double.IsInfinity(retryDelay)
                || retryDelay <= 0 || retryDelay > 60) throw new ArgumentOutOfRangeException(nameof(concurrency));
            this.concurrency = concurrency; this.startsPerPump = startsPerPump; this.capacity = capacity;
            this.maxLeases = maxLeases; this.maxAttempts = maxAttempts; this.retryDelay = retryDelay;
        }
        public Lease Acquire(string key, float priority)
        {
            if (disposed) throw new ObjectDisposedException(nameof(AssetLoadQueue<T>));
            if (string.IsNullOrWhiteSpace(key) || key.Length > 512) throw new ArgumentException("Invalid versioned asset address.", nameof(key));
            ValidatePriority(priority);
            if (LeaseCount == maxLeases) throw new InvalidOperationException("Asset lease capacity exceeded.");
            if (!entries.TryGetValue(key, out var entry))
            {
                if (entries.Count == capacity || order == ulong.MaxValue) throw new InvalidOperationException("Asset queue capacity exceeded.");
                entry = new Entry { Key = key, Order = ++order };
                entries.Add(key, entry);
            }
            var lease = new Lease(this, entry, priority);
            entry.Leases.Add(lease); LeaseCount++;
            return lease;
        }
        private static void ValidatePriority(float priority)
        {
            if (float.IsNaN(priority) || float.IsInfinity(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        }
        private void Release(Entry entry, Lease lease)
        {
            entry.Leases.Remove(lease); LeaseCount--;
            if (entry.Leases.Count != 0 || entry.State == AssetLoadState.Loading) return;
            Drop(entry);
        }
        private void Drop(Entry entry)
        {
            var operation = entry.Operation; entry.Operation = null;
            entries.Remove(entry.Key);
            operation?.Dispose();
        }
        public void Pump(double now)
        {
            if (disposed) throw new ObjectDisposedException(nameof(AssetLoadQueue<T>));
            if (double.IsNaN(now) || double.IsInfinity(now) || now < lastTime) throw new ArgumentOutOfRangeException(nameof(now));
            lastTime = now;
            scan.Clear(); scan.AddRange(entries.Values);
            foreach (var entry in scan)
            {
                if (entry.State != AssetLoadState.Loading || !entry.Operation.IsDone) continue;
                InFlight--;
                if (entry.Leases.Count == 0) { Drop(entry); continue; }
                if (entry.Operation.Result != null && string.IsNullOrEmpty(entry.Operation.Error)) entry.State = AssetLoadState.Ready;
                else Fail(entry, entry.Operation.Error ?? "Asset loading returned no result.", now);
            }
            for (int started = 0; started < startsPerPump && InFlight < concurrency; started++)
            {
                Entry next = null; float best = float.NegativeInfinity;
                foreach (var entry in entries.Values)
                {
                    if (entry.State != AssetLoadState.Queued || entry.RetryAt > now) continue;
                    float priority = float.NegativeInfinity;
                    foreach (var lease in entry.Leases) priority = Math.Max(priority, lease.Priority);
                    if (next == null || priority > best || priority == best && entry.Order < next.Order)
                    { next = entry; best = priority; }
                }
                if (next == null) break;
                next.Attempts++;
                try
                {
                    next.Operation = source.Start(next.Key) ?? throw new InvalidOperationException("Asset source returned no operation.");
                    next.State = AssetLoadState.Loading; InFlight++;
                }
                catch (Exception error) { Fail(next, error.Message, now); }
            }
        }
        private void Fail(Entry entry, string error, double now)
        {
            var operation = entry.Operation; entry.Operation = null;
            operation?.Dispose(); entry.Error = error;
            entry.State = entry.Attempts >= maxAttempts ? AssetLoadState.Failed : AssetLoadState.Queued;
            entry.RetryAt = now + retryDelay * Math.Pow(2, entry.Attempts - 1);
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var entry in entries.Values) entry.Operation?.Dispose();
            entries.Clear(); scan.Clear(); LeaseCount = InFlight = 0;
        }
    }
}
