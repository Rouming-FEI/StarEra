using System;
using System.Collections.Generic;
using StarEra.Dots;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Client.Benchmark
{
    public struct BenchmarkMarker
    {
        public long FrameSequence;
        public long StartQpc;
        public long EndQpc;
        public int RequestedMs;
    }

    [Serializable]
    public sealed class BenchmarkClockProof
    {
        public bool verified;
        public int markers;
        public int matched;
        public string reason;
        public double minimumBoundaryMarginUs;
    }

    public struct BenchmarkCorrectness
    {
        public int actors;
        public int ticks;
        public int hits;
        public int deaths;
        public int respawns;
        public int actionMask;
    }

    public static class BenchmarkPreflight
    {
        private static readonly long[] MarkerFrames = { 20, 27, 39, 57, 66, 80 };

        // Caller supplies the complete managed history and already mapped, sorted native data.
        // Does not fit a clock offset. Synthetic tests do not establish the Player clock relation.
        public static BenchmarkClockProof VerifyClock(FrameMark[] frames, int frameCount,
            FtmDatum[] timings, int timingCount, FtmMatch[] matches, long qpcFrequency,
            ulong ftmFrequency, BenchmarkMarker[] markers, int markerCount)
        {
            var proof = new BenchmarkClockProof { markers = markerCount, minimumBoundaryMarginUs = double.NaN };
            if (frames == null || timings == null || matches == null || markers == null)
                return Fail(proof, "Missing clock history buffer.");
            if (frameCount <= 0 || frameCount > frames.Length || matches.Length < frameCount)
                return Fail(proof, "Invalid frame count or truncated matches.");
            if (timingCount < 2 || timingCount > timings.Length)
                return Fail(proof, "Native history needs two valid starts.");
            if (qpcFrequency <= 0 || ftmFrequency == 0)
                return Fail(proof, "Clock frequencies must be positive.");
            if (markerCount != MarkerFrames.Length || markerCount > markers.Length)
                return Fail(proof, "Exactly six fixed markers are required.");
            try
            {
                decimal qpc = qpcFrequency;
                decimal ftm = ftmFrequency;
                var frameIndices = new Dictionary<long, int>(frameCount);
                for (int i = 0; i < frameCount; i++)
                {
                    if (frames[i].EntryQpc < 0 || frameIndices.ContainsKey(frames[i].Sequence) ||
                        matches[i].FrameSequence != frames[i].Sequence)
                        return Fail(proof, "Invalid timestamp, duplicate sequence or mismatched source identity.");
                    frameIndices.Add(frames[i].Sequence, i);
                }
                for (int i = 0; i < timingCount; i++)
                {
                    if (timings[i].Start == 0 || (i > 0 && timings[i - 1].Start >= timings[i].Start))
                        return Fail(proof, "Native starts must be nonzero and sorted.");
                    if (timings[i].ReceiptQpc < 0 ||
                        (decimal)timings[i].ReceiptQpc / qpc - (decimal)timings[i].Start / ftm < -0.000001m)
                        return Fail(proof, $"Receipt precedes native start at row {i}.");
                }
                int samples = 0;
                decimal minimumMargin = decimal.MaxValue;
                for (int i = 0; i < frameCount; i++)
                {
                    if (!frames[i].InSample) continue;
                    if (!TryInterval(frames[i], matches[i], timings, timingCount, qpc, ftm,
                        out decimal start, out decimal end))
                        return Fail(proof, $"Sample {frames[i].Sequence} has no unique closed interval.");
                    decimal entry = (decimal)frames[i].EntryQpc / qpc;
                    decimal margin = Math.Min(entry - start, end - entry) * 1000000m;
                    minimumMargin = Math.Min(minimumMargin, margin);
                    proof.minimumBoundaryMarginUs = (double)minimumMargin;
                    if (margin < 1m)
                        return Fail(proof, $"Sample {frames[i].Sequence} has less than 1us margin.");
                    samples++;
                }
                if (samples == 0) return Fail(proof, "No sample frames exist.");
                for (int i = 0; i < markerCount; i++)
                {
                    BenchmarkMarker marker = markers[i];
                    int requested = i % 2 == 0 ? 60 : 100;
                    if (marker.FrameSequence != MarkerFrames[i] || marker.RequestedMs != requested)
                        return Fail(proof, "Marker sequence or duration differs from the fixed pattern.");
                    if (!frameIndices.TryGetValue(marker.FrameSequence, out int frameIndex) ||
                        !TryInterval(frames[frameIndex], matches[frameIndex], timings, timingCount,
                            qpc, ftm, out decimal start, out _))
                        return Fail(proof, $"Marker {marker.FrameSequence} has no unique source interval.");
                    if (marker.StartQpc < 0 || marker.EndQpc <= marker.StartQpc)
                        return Fail(proof, $"Marker {marker.FrameSequence} has invalid endpoints.");
                    decimal actualMs = ((decimal)marker.EndQpc - marker.StartQpc) * 1000m / qpc;
                    if (actualMs < requested - 2m)
                        return Fail(proof, $"Marker {marker.FrameSequence} did not reach its requested stall.");
                    double rawMain = timings[matches[frameIndex].TimingIndex].MainMs;
                    if (double.IsNaN(rawMain) || double.IsInfinity(rawMain) || rawMain < 0)
                        return Fail(proof, $"Marker {marker.FrameSequence} has invalid MainMs.");
                    decimal mainMs = (decimal)rawMain;
                    if (start > (decimal)marker.StartQpc / qpc || mainMs + 2m < actualMs ||
                        ((decimal)marker.EndQpc / qpc - start) * 1000m > mainMs + 2m)
                        return Fail(proof, $"Native main thread does not cover marker {marker.FrameSequence}.");
                    proof.matched++;
                }
                proof.verified = true;
                proof.reason = "Verified fixed markers and unique source intervals without fitting an offset.";
                return proof;
            }
            catch (OverflowException)
            {
                return Fail(proof, "Clock proof arithmetic exceeds the numeric range.");
            }
        }

        // Dedicated preflight only: the normal benchmark must not run a second simulation world.
        public static BenchmarkCorrectness RunCorrectness(int actorCount, int ticks = 4200)
        {
            BenchmarkScenario.ValidateCount(actorCount);
            if (ticks <= 0) throw new ArgumentOutOfRangeException(nameof(ticks));
            var reference = new CombatWorld();
            using var dots = new DotsCombatWorld(actorCount);
            BenchmarkScenario.Spawn(reference, actorCount);
            BenchmarkScenario.Spawn(dots, actorCount);
            var commands = new CombatCommand[32];
            var result = new BenchmarkCorrectness { actors = actorCount };
            for (ulong tick = 1; tick <= (ulong)ticks; tick++)
            {
                BenchmarkScenario.FillCommands(424242, tick, commands);
                reference.Step(tick, commands);
                dots.Step(tick, commands);
                if (reference.Tick != tick || dots.Tick != tick ||
                    reference.Actors.Count != actorCount || dots.Actors.Count != actorCount)
                    throw new InvalidOperationException($"World size or tick differs at {tick}.");
                for (int id = 1; id <= actorCount; id++)
                    CompareActor(reference.GetActor(id), dots.GetActor(id), tick);
                CompareEvents(reference, dots, tick, ref result);
                result.ticks++;
            }
            if (ticks >= 4200 && (result.actionMask != 126 || result.hits == 0 ||
                result.deaths == 0 || result.respawns == 0))
                throw new InvalidOperationException("Full preflight did not exercise all six actions, hits, death and respawn.");
            return result;
        }

        private static BenchmarkClockProof Fail(BenchmarkClockProof proof, string reason)
        {
            proof.verified = false;
            proof.reason = reason;
            return proof;
        }

        private static bool TryInterval(FrameMark frame, FtmMatch match, FtmDatum[] timings,
            int count, decimal qpcFrequency, decimal ftmFrequency, out decimal start, out decimal end)
        {
            start = end = 0;
            if (match.Status != FtmMatchStatus.Unique || match.FrameSequence != frame.Sequence ||
                match.TimingIndex < 0 || match.TimingIndex >= count - 1) return false;
            start = (decimal)timings[match.TimingIndex].Start / ftmFrequency;
            end = (decimal)timings[match.TimingIndex + 1].Start / ftmFrequency;
            decimal entry = (decimal)frame.EntryQpc / qpcFrequency;
            return start <= entry && entry < end;
        }

        private static void CompareEvents(CombatWorld reference, DotsCombatWorld dots,
            ulong tick, ref BenchmarkCorrectness result)
        {
            if (reference.Events.Count != dots.Events.Count)
                throw new InvalidOperationException($"Event count differs at tick {tick}.");
            for (int i = 0; i < reference.Events.Count; i++)
            {
                CombatEvent expected = reference.Events[i];
                CombatEvent actual = dots.Events[i];
                if (expected.Tick != actual.Tick || expected.Kind != actual.Kind ||
                    expected.Source != actual.Source || expected.Target != actual.Target || expected.Amount != actual.Amount
                    || expected.SourceGeneration != actual.SourceGeneration || expected.TargetGeneration != actual.TargetGeneration)
                    throw new InvalidOperationException($"Event order or value differs at tick {tick}, event {i}.");
                if (expected.Kind == CombatEventKind.ActionStarted && expected.Source >= 1 && expected.Source <= 32)
                {
                    ActionKind action = reference.GetActor(expected.Source).Action;
                    if (action != ActionKind.Dead && action >= ActionKind.Attack1 && action <= ActionKind.Slash)
                        result.actionMask |= 1 << (int)action;
                }
                if (expected.Kind == CombatEventKind.Hit) result.hits++;
                if (expected.Kind == CombatEventKind.Died) result.deaths++;
                if (expected.Kind == CombatEventKind.Respawned) result.respawns++;
            }
        }

        private static void CompareActor(ActorState expected, ActorState actual, ulong tick)
        {
            if (expected.Id != actual.Id || expected.Kind != actual.Kind || expected.Generation != actual.Generation ||
                expected.Health != actual.Health || expected.MaxHealth != actual.MaxHealth ||
                expected.Action != actual.Action || expected.ComboIndex != actual.ComboIndex ||
                expected.ActionSequence != actual.ActionSequence || expected.ActionStart != actual.ActionStart ||
                expected.NextDodge != actual.NextDodge || expected.NextDash != actual.NextDash ||
                expected.NextSlash != actual.NextSlash || expected.DeathTick != actual.DeathTick ||
                expected.ComboExpires != actual.ComboExpires || expected.BufferedAttack != actual.BufferedAttack ||
                expected.Retired != actual.Retired)
                throw new InvalidOperationException($"Discrete state differs at tick {tick}, actor {expected.Id}.");
            if (!FinitePose(expected) || !FinitePose(actual))
                throw new InvalidOperationException($"Non-finite pose at tick {tick}, actor {expected.Id}.");
            const float tolerance = 0.0001f;
            if (math.distance(expected.Position, actual.Position) > tolerance ||
                math.distance(expected.PreviousPosition, actual.PreviousPosition) > tolerance ||
                math.distance(expected.Forward, actual.Forward) > tolerance ||
                math.distance(expected.MotionDirection, actual.MotionDirection) > tolerance ||
                math.distance(expected.SpawnPosition, actual.SpawnPosition) > tolerance)
                throw new InvalidOperationException($"Pose differs at tick {tick}, actor {expected.Id}.");
        }

        private static bool FinitePose(ActorState actor)
            => math.all(math.isfinite(actor.Position)) && math.all(math.isfinite(actor.PreviousPosition))
                && math.all(math.isfinite(actor.Forward)) && math.all(math.isfinite(actor.MotionDirection))
                && math.all(math.isfinite(actor.SpawnPosition));
    }
}
