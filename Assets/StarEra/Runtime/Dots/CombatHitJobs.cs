using StarEra.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace StarEra.Dots
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct FindHitsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<ActorState> States;
        public int Count;
        public ulong Tick;
        public NativeStream.Writer Writer;

        public void Execute(int index)
        {
            // One source owns one stream row; targets retain stable ID order.
            Writer.BeginForEachIndex(index);
            var source = States[index];
            var definition = CombatRules.GetDefinition(source.Action);
            if (!source.Retired && source.Health > 0 && definition.Damage > 0
                && ActionTiming.IsActive(source.ActionStart, Tick,
                    (uint)definition.Windup, (uint)definition.Active))
            {
                for (int targetIndex = 0; targetIndex < Count; targetIndex++)
                {
                    var target = States[targetIndex];
                    if (target.Retired || target.Health <= 0
                        || (target.Kind == ActorKind.Player) == (source.Kind == ActorKind.Player)) continue;
                    bool overlaps = source.Action == ActionKind.Dash
                        ? HitMath.InSweep(source.PreviousPosition, source.Position, target.Position, definition.Range)
                        : HitMath.InArc(source.Position, source.Forward, target.Position,
                            definition.Range, definition.CosHalfAngle);
                    if (overlaps) Writer.Write<int>(targetIndex);
                }
            }
            Writer.EndForEachIndex();
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct ResolveHitsJob : IJob
    {
        public NativeArray<ActorState> States;
        [ReadOnly] public NativeArray<ActorTickResult> Results;
        public int Count;
        public ulong Tick;
        public NativeStream.Reader Reader;
        public NativeHashSet<HitKey> Hits;
        public NativeList<HitKey> HitKeys;
        public NativeList<CombatEvent> Events;

        public void Execute()
        {
            AppendTickEvents();
            RemoveExpiredHits();
            for (int sourceIndex = 0; sourceIndex < Count; sourceIndex++)
            {
                // Cache at row start, after damage from all earlier sources.
                var source = States[sourceIndex];
                var definition = CombatRules.GetDefinition(source.Action);
                bool active = !source.Retired && source.Health > 0 && definition.Damage > 0
                    && ActionTiming.IsActive(source.ActionStart, Tick,
                        (uint)definition.Windup, (uint)definition.Active);
                int candidateCount = Reader.BeginForEachIndex(sourceIndex);
                for (int candidateIndex = 0; candidateIndex < candidateCount; candidateIndex++)
                {
                    // Consume even an inactive source's row before closing it.
                    int targetIndex = Reader.Read<int>();
                    if (!active) continue;
                    var target = States[targetIndex];
                    if (target.Retired || target.Health <= 0
                        || (target.Kind == ActorKind.Player) == (source.Kind == ActorKind.Player)) continue;
                    var key = new HitKey { Attacker = source.Id, Target = target.Id,
                        Sequence = source.ActionSequence, AttackerGeneration = source.Generation,
                        TargetGeneration = target.Generation };
                    if (Hits.Contains(key)) continue;
                    int damage = source.Kind == ActorKind.Elite && source.Action == ActionKind.EnemyAttack
                        ? 25 : definition.Damage;
                    int applied = CombatRules.ApplyDamage(ref target, damage, Tick);
                    if (applied == 0) continue;
                    // One key per directed pair in the current action/lifetimes.
                    if (Hits.Add(key)) HitKeys.AddNoResize(key);
                    States[targetIndex] = target;
                    Events.Add(new CombatEvent { Tick = Tick, Source = source.Id,
                        SourceGeneration = source.Generation, TargetGeneration = target.Generation,
                        Target = target.Id, Amount = applied, Kind = CombatEventKind.Hit });
                    if (target.Health == 0)
                        Events.Add(new CombatEvent { Tick = Tick, Source = source.Id,
                            SourceGeneration = source.Generation, TargetGeneration = target.Generation,
                            Target = target.Id, Kind = CombatEventKind.Died });
                }
                Reader.EndForEachIndex();
            }
        }

        private void AppendTickEvents()
        {
            // Results belong to this tick; the frame's first job clears Events.
            for (int index = 0; index < Count; index++)
            {
                var result = Results[index];
                if (result.Respawned)
                    Events.Add(new CombatEvent { Tick = Tick, Target = result.Actor.Id,
                        TargetGeneration = result.Actor.Generation, Kind = CombatEventKind.Respawned });
                if (result.ActionStarted)
                    Events.Add(new CombatEvent { Tick = Tick, Source = result.Actor.Id,
                        SourceGeneration = result.Actor.Generation, TargetGeneration = result.Actor.Generation,
                        Target = result.Actor.Id, Kind = CombatEventKind.ActionStarted });
            }
        }

        private void RemoveExpiredHits()
        {
            // Scan live entries, not the capacity-squared hash bucket table.
            for (int index = HitKeys.Length - 1; index >= 0; index--)
            {
                var hit = HitKeys[index];
                var source = States[hit.Attacker - 1];
                var target = States[hit.Target - 1];
                if (source.Retired || target.Retired || source.Health <= 0 || source.Action == ActionKind.Idle
                    || source.Generation != hit.AttackerGeneration || source.ActionSequence != hit.Sequence
                    || target.Generation != hit.TargetGeneration)
                {
                    Hits.Remove(hit);
                    HitKeys.RemoveAtSwapBack(index);
                }
            }
        }
    }
}
