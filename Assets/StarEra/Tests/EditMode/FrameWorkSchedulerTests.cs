using System;
using System.Collections;
using NUnit.Framework;
using StarEra.Client.Streaming;

namespace StarEra.Tests
{
    public class FrameWorkSchedulerTests
    {
        private sealed class Work : IEnumerator, IDisposable
        {
            public Action Step;
            public int Moves, Closed, Remaining = 10;
            public object Current => null;
            public bool MoveNext() { Moves++; Step?.Invoke(); return --Remaining > 0; }
            public void Reset() => throw new NotSupportedException();
            public void Dispose() { Closed++; }
        }
        [Test] public void BudgetStopsFurtherStepsAndTheNextFrameStartsWithTheDeferredWork()
        {
            double now = 0;
            using var scheduler = new FrameWorkScheduler(5, 3, () => now);
            var a = new Work { Step = () => now += 3 };
            var b = new Work { Step = () => now += 3 };
            var c = new Work { Step = () => now += 3 };
            scheduler.Schedule(a); scheduler.Schedule(b); scheduler.Schedule(c);
            scheduler.Pump();
            Assert.That(a.Moves + b.Moves + c.Moves, Is.EqualTo(2));
            Assert.That(c.Moves, Is.Zero);
            Assert.That(scheduler.LastMilliseconds, Is.EqualTo(6));
            Assert.That(scheduler.OverBudgetFrames, Is.EqualTo(1));
            scheduler.Pump();
            Assert.That(c.Moves, Is.EqualTo(1));
            Assert.That(scheduler.MaxMilliseconds, Is.EqualTo(6));
        }
        [Test] public void EachRoutineRunsAtMostOncePerFrameAndCompletionClosesItsEnumerator()
        {
            using var scheduler = new FrameWorkScheduler(milliseconds: () => 0);
            var work = new Work { Remaining = 2 };
            var ticket = scheduler.Schedule(work);
            scheduler.Pump(); Assert.That(work.Moves, Is.EqualTo(1));
            scheduler.Pump(); Assert.That(work.Moves, Is.EqualTo(2));
            Assert.That(ticket.State, Is.EqualTo(FrameWorkState.Completed));
            Assert.That(work.Closed, Is.EqualTo(1));
            ticket.Dispose(); scheduler.Dispose(); Assert.That(work.Closed, Is.EqualTo(1));
        }
        [Test] public void CancellationAndExceptionFreeSlotsAndNeverResumeOldWork()
        {
            using var scheduler = new FrameWorkScheduler(capacity: 1, milliseconds: () => 0);
            var old = new Work(); var oldTicket = scheduler.Schedule(old);
            oldTicket.Dispose(); oldTicket.Dispose();
            Assert.That(old.Closed, Is.EqualTo(1));
            Assert.That(oldTicket.State, Is.EqualTo(FrameWorkState.Cancelled));
            var broken = new Work { Step = () => throw new InvalidOperationException("bad step") };
            var failure = scheduler.Schedule(broken); scheduler.Pump();
            Assert.That(old.Moves, Is.Zero);
            Assert.That(failure.State, Is.EqualTo(FrameWorkState.Failed));
            Assert.That(failure.Error.Message, Is.EqualTo("bad step"));
            Assert.That(broken.Closed, Is.EqualTo(1)); Assert.That(scheduler.Count, Is.Zero);
        }
        [Test] public void CapacityDisposalAndReentrancyPreserveOwnership()
        {
            var scheduler = new FrameWorkScheduler(capacity: 1, milliseconds: () => 0);
            var work = new Work { Step = () => scheduler.Pump() };
            var ticket = scheduler.Schedule(work);
            Assert.Throws<InvalidOperationException>(() => scheduler.Schedule(new Work()));
            scheduler.Pump(); Assert.That(ticket.State, Is.EqualTo(FrameWorkState.Failed));
            var next = new Work(); var nextTicket = scheduler.Schedule(next);
            scheduler.Dispose(); scheduler.Dispose(); nextTicket.Dispose();
            Assert.That(next.Closed, Is.EqualTo(1));
            Assert.That(nextTicket.State, Is.EqualTo(FrameWorkState.Cancelled));
            Assert.Throws<ObjectDisposedException>(() => scheduler.Schedule(new Work()));
        }
        [Test] public void ConfigurationAndBackwardsClockAreRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FrameWorkScheduler(0));
            double now = 5;
            using var scheduler = new FrameWorkScheduler(milliseconds: () => now);
            scheduler.Schedule(new Work { Step = () => now-- });
            Assert.Throws<InvalidOperationException>(() => scheduler.Pump());
        }
        [Test] public void OneEnumeratorCannotBeAdvancedByTwoConcurrentWorkSlots()
        {
            using var scheduler = new FrameWorkScheduler(milliseconds: () => 0);
            var work = new Work();
            scheduler.Schedule(work);
            Assert.Throws<InvalidOperationException>(() => scheduler.Schedule(work));
            scheduler.Pump();
            Assert.That(work.Moves, Is.EqualTo(1));
        }
    }
}
