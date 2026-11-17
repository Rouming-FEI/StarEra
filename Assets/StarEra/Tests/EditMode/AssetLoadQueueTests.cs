using System;
using System.Collections.Generic;
using NUnit.Framework;
using StarEra.Client.Streaming;

namespace StarEra.Tests
{
    public class AssetLoadQueueTests
    {
        private sealed class Operation : IAssetLoadOperation<object>
        {
            public bool IsDone { get; set; }
            public object Result { get; set; }
            public string Error { get; set; }
            public int Releases;
            public void Dispose() { Assert.That(++Releases, Is.EqualTo(1)); }
            public void Complete() { Result = new object(); IsDone = true; }
        }
        private sealed class Source : IAssetLoadSource<object>
        {
            public readonly List<string> Keys = new List<string>();
            public readonly List<Operation> Operations = new List<Operation>();
            public bool ThrowOnStart;
            public IAssetLoadOperation<object> Start(string key)
            {
                Keys.Add(key);
                if (ThrowOnStart) throw new InvalidOperationException("IO start failed");
                var operation = new Operation(); Operations.Add(operation); return operation;
            }
        }
        [Test] public void ReprioritizationAndEachConsumersPriorityControlTheNextLoad()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, 1);
            using var far = queue.Acquire("v1/far", 1);
            using var near = queue.Acquire("v1/near", 4);
            using var urgent = queue.Acquire("v1/far", 10);
            urgent.Dispose(); far.Reprioritize(5);
            queue.Pump(0);
            Assert.That(source.Keys, Is.EqualTo(new[] { "v1/far" }));
            source.Operations[0].Complete(); queue.Pump(1);
            Assert.That(source.Keys, Is.EqualTo(new[] { "v1/far", "v1/near" }));
        }
        [Test] public void DuplicateConsumersShareOneHandleUntilTheFinalLeaseIsReleased()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source);
            var first = queue.Acquire("v1/shared", 1); var second = queue.Acquire("v1/shared", 2);
            queue.Pump(0); Assert.That(source.Operations.Count, Is.EqualTo(1));
            source.Operations[0].Complete(); queue.Pump(1);
            Assert.That(first.State, Is.EqualTo(AssetLoadState.Ready));
            Assert.That(second.Result, Is.SameAs(first.Result));
            first.Dispose(); Assert.That(source.Operations[0].Releases, Is.Zero);
            Assert.That(first.State, Is.EqualTo(AssetLoadState.Cancelled));
            second.Dispose(); second.Dispose();
            Assert.That(source.Operations[0].Releases, Is.EqualTo(1));
            Assert.That(queue.EntryCount, Is.Zero);
        }
        [Test] public void CancelledInFlightLoadStillOccupiesItsSlotAndReentryCannotReviveAnOldLease()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, 1);
            var old = queue.Acquire("v1/old", 2); queue.Pump(0); old.Dispose();
            using var next = queue.Acquire("v1/new", 1);
            queue.Pump(1); Assert.That(source.Keys.Count, Is.EqualTo(1));
            using var reentry = queue.Acquire("v1/old", 3);
            source.Operations[0].Complete(); queue.Pump(2);
            Assert.That(source.Keys.Count, Is.EqualTo(2));
            Assert.That(reentry.State, Is.EqualTo(AssetLoadState.Ready));
            Assert.That(old.State, Is.EqualTo(AssetLoadState.Cancelled));
            Assert.Throws<InvalidOperationException>(() => { var ignored = old.Result; });
        }
        [Test] public void ConcurrencyAndStartLimitsApplyEvenWhenOperationsFinishImmediately()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, 3, 1);
            using var a = queue.Acquire("a", 0); using var b = queue.Acquire("b", 0); using var c = queue.Acquire("c", 0);
            queue.Pump(0); Assert.That(queue.InFlight, Is.EqualTo(1));
            queue.Pump(0); Assert.That(queue.InFlight, Is.EqualTo(2));
            Assert.That(source.Keys, Is.EqualTo(new[] { "a", "b" }));
            source.Operations[0].Complete(); source.Operations[1].Complete(); queue.Pump(1);
            Assert.That(queue.InFlight, Is.EqualTo(1));
            Assert.That(source.Keys, Is.EqualTo(new[] { "a", "b", "c" }));
        }
        [Test] public void FailuresRetryAtBoundedDelaysAndKeepTheFinalError()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source);
            using var lease = queue.Acquire("bad", 1); queue.Pump(0);
            source.Operations[0].Error = "first failure"; source.Operations[0].IsDone = true;
            queue.Pump(0); queue.Pump(0.249); Assert.That(source.Keys.Count, Is.EqualTo(1));
            queue.Pump(0.25); Assert.That(source.Keys.Count, Is.EqualTo(2));
            source.Operations[1].Error = "second failure"; source.Operations[1].IsDone = true;
            queue.Pump(0.25); queue.Pump(0.749); Assert.That(source.Keys.Count, Is.EqualTo(2));
            queue.Pump(0.75); source.Operations[2].Error = "last failure"; source.Operations[2].IsDone = true;
            queue.Pump(0.75); queue.Pump(100);
            Assert.That(source.Keys.Count, Is.EqualTo(3));
            Assert.That(lease.State, Is.EqualTo(AssetLoadState.Failed));
            Assert.That(lease.Error, Is.EqualTo("last failure"));
            foreach (var operation in source.Operations) Assert.That(operation.Releases, Is.EqualTo(1));
        }
        [Test] public void AbandonedOperationsAreReleasedWithoutRetryAndQueuedCancellationNeverStarts()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, 1);
            var loading = queue.Acquire("loading", 2); var queued = queue.Acquire("queued", 1);
            queue.Pump(0); loading.Dispose(); queued.Dispose();
            source.Operations[0].Error = "failed"; source.Operations[0].IsDone = true;
            queue.Pump(1); queue.Pump(100);
            Assert.That(source.Keys, Is.EqualTo(new[] { "loading" }));
            Assert.That(source.Operations[0].Releases, Is.EqualTo(1));
            Assert.That(queue.LeaseCount + queue.EntryCount + queue.InFlight, Is.Zero);
        }
        [Test] public void StartExceptionUsesTheSameRetryLimitAndDisposeInvalidatesEveryLease()
        {
            var source = new Source { ThrowOnStart = true };
            var queue = new AssetLoadQueue<object>(source, maxAttempts: 1);
            var lease = queue.Acquire("bad", 1); queue.Pump(0);
            Assert.That(lease.State, Is.EqualTo(AssetLoadState.Failed));
            Assert.That(lease.Error, Does.Contain("IO start failed"));
            queue.Dispose(); queue.Dispose(); lease.Dispose();
            Assert.That(lease.State, Is.EqualTo(AssetLoadState.Cancelled));
            Assert.Throws<ObjectDisposedException>(() => queue.Acquire("a", 1));
        }
        [Test] public void CapacityTimeAndPriorityValidationDoNotMutateAcceptedRequests()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, capacity: 1, maxLeases: 2);
            using var a = queue.Acquire("v1/a", 1); using var b = queue.Acquire("v1/a", 2);
            Assert.Throws<InvalidOperationException>(() => queue.Acquire("v1/b", 1));
            Assert.Throws<InvalidOperationException>(() => queue.Acquire("v1/a", 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Reprioritize(float.NaN));
            queue.Pump(3);
            Assert.Throws<ArgumentOutOfRangeException>(() => queue.Pump(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => queue.Pump(double.NaN));
            Assert.That(queue.EntryCount, Is.EqualTo(1)); Assert.That(queue.LeaseCount, Is.EqualTo(2));
        }
        [Test] public void DisposingTheOwnerReleasesReadyAndUnfinishedOperationsExactlyOnce()
        {
            var source = new Source(); var queue = new AssetLoadQueue<object>(source);
            var a = queue.Acquire("v1/a", 0); var b = queue.Acquire("v2/a", 0);
            queue.Pump(0); source.Operations[0].Complete(); queue.Pump(1);
            Assert.That(a.State, Is.EqualTo(AssetLoadState.Ready));
            Assert.That(b.State, Is.EqualTo(AssetLoadState.Loading));
            Assert.That(source.Keys, Is.EqualTo(new[] { "v1/a", "v2/a" }));
            queue.Dispose(); queue.Dispose(); a.Dispose(); b.Dispose();
            foreach (var operation in source.Operations) Assert.That(operation.Releases, Is.EqualTo(1));
            Assert.That(a.State, Is.EqualTo(AssetLoadState.Cancelled));
            Assert.That(b.State, Is.EqualTo(AssetLoadState.Cancelled));
        }
        [Test] public void ReleasingTheMostUrgentConsumerLowersTheSharedRequestsPriority()
        {
            var source = new Source(); using var queue = new AssetLoadQueue<object>(source, 1);
            using var low = queue.Acquire("low", 1); var urgent = queue.Acquire("low", 10);
            using var medium = queue.Acquire("medium", 5);
            urgent.Dispose(); queue.Pump(0);
            Assert.That(source.Keys, Is.EqualTo(new[] { "medium" }));
        }
    }
}
