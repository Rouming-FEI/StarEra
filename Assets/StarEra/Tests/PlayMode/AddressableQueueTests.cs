using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Client.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class AddressableQueueTests
    {
        private const string Key = "starera/v1/probe/player";
        [UnityTest] public IEnumerator TwoConsumersLoadTheRealBundledPrefabAndReleaseOneSharedHandle()
        {
            var source = new AddressablePrefabSource();
            using var queue = new AssetLoadQueue<GameObject>(source);
            var first = queue.Acquire(Key, 1); var second = queue.Acquire(Key, 2);
            queue.Pump(0);
            Assert.That(source.Started, Is.EqualTo(1));
            yield return WaitReady(queue, first);
            Assert.That(first.Result.GetComponent<ActorView>(), Is.Not.Null);
            Assert.That(second.Result, Is.SameAs(first.Result));
            Assert.That(AssetBundle.GetAllLoadedAssetBundles(), Is.Not.Empty, "Use built bundles, not the Editor AssetDatabase provider.");
            first.Dispose(); Assert.That(source.ActiveHandles, Is.EqualTo(1));
            second.Dispose();
            Assert.That(source.ActiveHandles, Is.Zero);
            Assert.That(source.Released, Is.EqualTo(1));
            Assert.That(queue.EntryCount, Is.Zero);
        }
        [UnityTest] public IEnumerator AnAbandonedLoadFinishesWithoutReactivationAndItsHandleIsReleased()
        {
            var source = new AddressablePrefabSource();
            using var queue = new AssetLoadQueue<GameObject>(source, 1);
            var cancelled = queue.Acquire(Key, 1); queue.Pump(0); cancelled.Dispose();
            Assert.That(source.ActiveHandles, Is.EqualTo(1));
            var watch = Stopwatch.StartNew();
            while (queue.EntryCount != 0 && watch.Elapsed.TotalSeconds < 15)
            { queue.Pump(watch.Elapsed.TotalSeconds); yield return null; }
            Assert.That(cancelled.State, Is.EqualTo(AssetLoadState.Cancelled));
            Assert.That(queue.EntryCount + source.ActiveHandles, Is.Zero);
            Assert.That(source.Started, Is.EqualTo(1)); Assert.That(source.Released, Is.EqualTo(1));
        }
        private static IEnumerator WaitReady(AssetLoadQueue<GameObject> queue, AssetLoadQueue<GameObject>.Lease lease)
        {
            var watch = Stopwatch.StartNew();
            while (lease.State != AssetLoadState.Ready && watch.Elapsed.TotalSeconds < 15)
            {
                queue.Pump(watch.Elapsed.TotalSeconds);
                Assert.That(lease.State, Is.Not.EqualTo(AssetLoadState.Failed), lease.Error);
                yield return null;
            }
            Assert.That(lease.State, Is.EqualTo(AssetLoadState.Ready));
        }
    }
}
