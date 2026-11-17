using System;
using System.Collections;
using System.Diagnostics;

namespace StarEra.Client.Streaming
{
    public enum FrameWorkState { Running, Completed, Cancelled, Failed }
    public sealed class FrameWorkScheduler : IDisposable
    {
        public sealed class Ticket : IDisposable
        {
            private readonly FrameWorkScheduler owner;
            internal readonly IEnumerator Routine;
            internal readonly int Slot;
            internal Ticket(FrameWorkScheduler owner, IEnumerator routine, int slot)
            { this.owner = owner; Routine = routine; Slot = slot; }
            public FrameWorkState State { get; internal set; }
            public Exception Error { get; internal set; }
            public void Dispose() => owner.Close(this, FrameWorkState.Cancelled);
        }
        private readonly Ticket[] slots;
        private readonly double budget;
        private readonly Func<double> milliseconds;
        private int cursor;
        private bool disposed, pumping;
        private double lastTime = double.NegativeInfinity;
        public int Count { get; private set; }
        public double LastMilliseconds { get; private set; }
        public double MaxMilliseconds { get; private set; }
        public int OverBudgetFrames { get; private set; }
        public FrameWorkScheduler(double budgetMilliseconds = 5, int capacity = 64, Func<double> milliseconds = null)
        {
            if (double.IsNaN(budgetMilliseconds) || double.IsInfinity(budgetMilliseconds) || budgetMilliseconds <= 0
                || capacity < 1 || capacity > 4096) throw new ArgumentOutOfRangeException(nameof(budgetMilliseconds));
            budget = budgetMilliseconds; slots = new Ticket[capacity];
            this.milliseconds = milliseconds ?? (() => Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        }
        public Ticket Schedule(IEnumerator routine)
        {
            if (disposed) throw new ObjectDisposedException(nameof(FrameWorkScheduler));
            if (routine == null) throw new ArgumentNullException(nameof(routine));
            if (pumping) throw new InvalidOperationException("Work cannot be scheduled during a step.");
            foreach (var active in slots)
                if (active != null && ReferenceEquals(active.Routine, routine))
                    throw new InvalidOperationException("An enumerator already belongs to an active work slot.");
            for (int index = 0; index < slots.Length; index++)
            {
                if (slots[index] != null) continue;
                var ticket = new Ticket(this, routine, index);
                slots[index] = ticket; Count++; return ticket;
            }
            throw new InvalidOperationException("Frame work capacity exceeded.");
        }
        private void Close(Ticket ticket, FrameWorkState state)
        {
            if (ticket.State != FrameWorkState.Running) return;
            ticket.State = state;
            slots[ticket.Slot] = null; Count--;
            try { (ticket.Routine as IDisposable)?.Dispose(); }
            catch (Exception error) { ticket.Error = error; ticket.State = FrameWorkState.Failed; }
        }
        private double ReadClock()
        {
            double now = milliseconds();
            if (double.IsNaN(now) || double.IsInfinity(now) || now < lastTime)
                throw new InvalidOperationException("The work clock must be finite and monotonic.");
            return lastTime = now;
        }
        public void Pump()
        {
            if (disposed) throw new ObjectDisposedException(nameof(FrameWorkScheduler));
            if (pumping) throw new InvalidOperationException("Frame work cannot be pumped recursively.");
            double start = ReadClock();
            pumping = true;
            try
            {
                for (int inspected = 0; inspected < slots.Length && Count > 0; inspected++)
                {
                    var ticket = slots[cursor];
                    cursor = (cursor + 1) % slots.Length;
                    if (ticket == null) continue;
                    try { if (!ticket.Routine.MoveNext()) Close(ticket, FrameWorkState.Completed); }
                    catch (Exception error)
                    { ticket.Error = error; Close(ticket, FrameWorkState.Failed); }
                    LastMilliseconds = ReadClock() - start;
                    if (LastMilliseconds >= budget) break;
                }
                LastMilliseconds = ReadClock() - start;
                MaxMilliseconds = Math.Max(MaxMilliseconds, LastMilliseconds);
                if (LastMilliseconds > budget && OverBudgetFrames < int.MaxValue) OverBudgetFrames++;
            }
            finally { pumping = false; }
        }
        public void Dispose()
        {
            if (disposed) return;
            if (pumping) throw new InvalidOperationException("Dispose the scheduler between frames.");
            disposed = true;
            foreach (var ticket in slots) if (ticket != null) Close(ticket, FrameWorkState.Cancelled);
        }
    }
}
