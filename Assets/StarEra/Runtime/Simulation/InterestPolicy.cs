using System;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public enum InterestActivity { Stationary, Moving, Combat }
    public struct InterestGroupState
    {
        public int ActorId, Health;
        public uint Generation, ActionSequence;
        public int2 Tile;
        public InterestActivity Activity;
        public ulong Tick, MovingTick, CombatTick;
        public bool HasMoved;
    }
    public struct InterestPolicy
    {
        public float CellSize, Border, NearRadius, ViewCos;
        public int MovingInterval, StationaryInterval, HiddenMultiplier;
        public uint MovingHoldTicks, CombatHoldTicks;
        public static InterestPolicy Default => new InterestPolicy
        {
            CellSize = 16, Border = 2, NearRadius = 24, ViewCos = 0.5f,
            MovingInterval = 3, StationaryInterval = 12, HiddenMultiplier = 2,
            MovingHoldTicks = 30, CombatHoldTicks = 12
        };
        public void Validate()
        {
            if (!math.isfinite(CellSize) || CellSize < 4 || CellSize > 128 || !math.isfinite(Border)
                || Border < 0 || Border >= CellSize * 0.5f || !math.isfinite(NearRadius)
                || NearRadius < 0 || NearRadius > 1024 || !math.isfinite(ViewCos) || ViewCos < -1 || ViewCos > 1
                || MovingInterval < 1 || StationaryInterval < MovingInterval || StationaryInterval > 120
                || HiddenMultiplier < 1 || HiddenMultiplier > 4 || MovingHoldTicks > 600 || CombatHoldTicks > 600)
                throw new ArgumentOutOfRangeException(nameof(InterestPolicy));
        }

        public void UpdateGroup(ActorState actor, ulong tick, ref InterestGroupState state)
        {
            if (actor.Id <= 0 || actor.Generation == 0 || !math.all(math.isfinite(actor.Position))
                || !math.all(math.isfinite(actor.PreviousPosition)) || math.any(math.abs(actor.Position) > 1000000))
                throw new ArgumentException("Invalid Interest actor.");
            if (state.ActorId != 0 && tick < state.Tick) throw new ArgumentOutOfRangeException(nameof(tick));
            bool fresh = state.ActorId != actor.Id || state.Generation != actor.Generation;
            if (fresh) state = new InterestGroupState { ActorId = actor.Id, Generation = actor.Generation,
                Tile = (int2)math.floor(actor.Position / CellSize), Health = actor.Health,
                ActionSequence = actor.ActionSequence, CombatTick = tick };
            float2 low = (float2)state.Tile * CellSize - Border;
            float2 high = (float2)(state.Tile + 1) * CellSize + Border;
            if (math.any(actor.Position < low) || math.any(actor.Position > high))
                state.Tile = (int2)math.floor(actor.Position / CellSize);
            if (math.distancesq(actor.Position, actor.PreviousPosition) > 0.000001f)
            { state.HasMoved = true; state.MovingTick = tick; }
            if (actor.Health != state.Health || actor.ActionSequence != state.ActionSequence
                || (actor.Action != ActionKind.Idle && actor.Action != ActionKind.Dead)) state.CombatTick = tick;
            state.Activity = fresh || tick - state.CombatTick < CombatHoldTicks ? InterestActivity.Combat
                : state.HasMoved && tick - state.MovingTick < MovingHoldTicks ? InterestActivity.Moving : InterestActivity.Stationary;
            state.Health = actor.Health; state.ActionSequence = actor.ActionSequence; state.Tick = tick;
        }

        public int Interval(int2 tile, InterestActivity activity, float2 observer, float2 forward)
        {
            if (activity == InterestActivity.Combat || !math.all(math.isfinite(observer))) return 1;
            float2 center = ((float2)tile + 0.5f) * CellSize;
            float half = CellSize * 0.5f + Border;
            float2 closestDelta = math.max(math.abs(center - observer) - half, 0);
            if (math.lengthsq(closestDelta) <= NearRadius * NearRadius) return 1;
            int interval = activity == InterestActivity.Moving ? MovingInterval : StationaryInterval;
            float2 delta = center - observer;
            // Expanded cell intersection is conservative; this is facing relevance, not occlusion.
            bool visible = !math.all(math.isfinite(forward)) || math.lengthsq(forward) < 0.0001f
                || math.dot(math.normalizesafe(delta), math.normalizesafe(forward))
                    >= ViewCos - math.sqrt(2) * half / math.max(math.length(delta), 0.001f);
            return visible ? interval : interval * HiddenMultiplier;
        }

        public static int ScalePriority(int priority, int interval)
            => (int)math.max(1L, math.min((long)int.MaxValue, (long)math.max(0, priority) * 60 / math.max(1, interval)));
    }
}
