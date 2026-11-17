using System.Collections.Generic;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public enum RemotePoseMode { Invalid, Hold, Linear, CatmullRom, Extrapolated, Discontinuity }

    public struct RemotePoseSample
    {
        public int ActorId;
        public uint Generation;
        public double Time;
        public float2 Position, Forward;
    }

    public struct RemotePose
    {
        public float2 Position, Forward;
        public RemotePoseMode Mode;
        public bool IsValid => Mode != RemotePoseMode.Invalid;
    }

    public static class RemotePoseInterpolation
    {
        public static RemotePose Evaluate(IReadOnlyList<RemotePoseSample> samples, double time)
        {
            if (samples == null || samples.Count == 0 || samples.Count > 64 || !Finite(time)) return default;
            for (int index = 0; index < samples.Count; index++)
            {
                var value = samples[index];
                if (value.ActorId <= 0 || value.ActorId != samples[0].ActorId || value.Generation == 0
                    || !Finite(value.Time) || !math.all(math.isfinite(value.Position))
                    || !math.all(math.isfinite(value.Forward)) || index > 0 && value.Time <= samples[index - 1].Time)
                    return default;
            }
            if (time <= samples[0].Time) return At(samples[0], RemotePoseMode.Hold);
            int last = samples.Count - 1;
            if (time >= samples[last].Time)
            {
                var newest = samples[last];
                double ahead = time - newest.Time;
                if (ahead == 0 || last == 0 || ahead > 3 || !Continuous(samples[last - 1], newest))
                    return At(newest, RemotePoseMode.Hold);
                float2 delta = (newest.Position - samples[last - 1].Position)
                    * (float)(ahead / (newest.Time - samples[last - 1].Time));
                float length = math.length(delta);
                if (length > 0.5f) delta *= 0.5f / length;
                var extrapolated = At(newest, RemotePoseMode.Extrapolated);
                extrapolated.Position += delta;
                return extrapolated;
            }
            int before = 0;
            while (samples[before + 1].Time <= time) before++;
            var one = samples[before];
            var two = samples[before + 1];
            if (!Continuous(one, two)) return At(one, RemotePoseMode.Discontinuity);
            float alpha = (float)((time - one.Time) / (two.Time - one.Time));
            var result = new RemotePose { Position = math.lerp(one.Position, two.Position, alpha),
                Forward = Heading(one.Forward, two.Forward, alpha), Mode = RemotePoseMode.Linear };
            if (before == 0 || before + 2 > last || !Continuous(samples[before - 1], one)
                || !Continuous(two, samples[before + 2])) return result;
            var zero = samples[before - 1];
            var three = samples[before + 2];
            var a = Mix(zero.Position, one.Position, zero.Time, one.Time, time);
            var b = Mix(one.Position, two.Position, one.Time, two.Time, time);
            var c = Mix(two.Position, three.Position, two.Time, three.Time, time);
            var d = Mix(a, b, zero.Time, two.Time, time);
            var e = Mix(b, c, one.Time, three.Time, time);
            var position = Mix(d, e, one.Time, two.Time, time);
            if (!math.all(math.isfinite(position))) return result;
            result.Position = math.clamp(position, math.min(one.Position, two.Position), math.max(one.Position, two.Position));
            result.Mode = RemotePoseMode.CatmullRom;
            return result;
        }

        private static bool Continuous(RemotePoseSample one, RemotePoseSample two)
        {
            float distance = math.distance(one.Position, two.Position);
            return one.Generation == two.Generation && distance <= 4
                && distance <= (two.Time - one.Time) * 0.4 + 0.5;
        }
        private static RemotePose At(RemotePoseSample value, RemotePoseMode mode)
            => new RemotePose { Position = value.Position, Forward = CombatMath.NormalizeDirection(value.Forward), Mode = mode };
        private static float2 Heading(float2 one, float2 two, float alpha)
        {
            one = CombatMath.NormalizeDirection(one);
            two = CombatMath.NormalizeDirection(two);
            float start = math.atan2(one.y, one.x), end = math.atan2(two.y, two.x);
            float angle = start + math.atan2(math.sin(end - start), math.cos(end - start)) * alpha;
            return new float2(math.cos(angle), math.sin(angle));
        }
        private static float2 Mix(float2 one, float2 two, double start, double end, double time)
            => one * (float)((end - time) / (end - start)) + two * (float)((time - start) / (end - start));
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
