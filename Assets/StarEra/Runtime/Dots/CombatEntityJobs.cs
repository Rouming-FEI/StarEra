using StarEra.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace StarEra.Dots
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public partial struct SnapshotJob : IJobEntity
    {
        // The facade guarantees unique IDs, so each entity owns one output slot.
        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<ActorState> Before;

        public void Execute(in ActorComponent actor)
        {
            Before[actor.State.Id - 1] = actor.State;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High, CompileSynchronously = true)]
    public partial struct AdvanceActorsJob : IJobEntity
    {
        [ReadOnly] public NativeArray<ActorState> Before;
        [ReadOnly] public NativeArray<CommandSlot> Commands;
        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<ActorState> After;
        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<ActorTickResult> Results;
        // Only actor ID 1 writes this diagnostic slot.
        [WriteOnly, NativeDisableParallelForRestriction]
        public NativeArray<byte> ExecutionMode;
        public int Count;
        public int CommandOffset;
        public ulong Tick;

        public void Execute(ref ActorComponent actor)
        {
            int index = actor.State.Id - 1;
            if (index == 0)
            {
                bool burst = true;
                MarkManaged(ref burst);
                ExecutionMode[0] = burst ? (byte)1 : (byte)2;
            }
            var state = Before[index];
            var slot = Commands[CommandOffset + index];
            bool controlled = slot.Present != 0;
            ActorState target = default;
            if (!state.Retired && !controlled && state.Kind != ActorKind.Player && state.Health > 0)
            {
                float distance = float.PositiveInfinity;
                // Snapshot slots are in stable ID order; ties keep the smaller ID.
                for (int candidateIndex = 0; candidateIndex < Count; candidateIndex++)
                {
                    var candidate = Before[candidateIndex];
                    if (candidate.Retired || candidate.Kind != ActorKind.Player || candidate.Health <= 0) continue;
                    float current = math.distancesq(state.Position, candidate.Position);
                    if (current >= distance) continue;
                    target = candidate;
                    distance = current;
                }
            }

            var result = ActorTick.Advance(state, actor.Brain, slot.Value, controlled, target, Tick);
            actor.State = result.Actor;
            actor.Brain = result.Brain;
            After[index] = result.Actor;
            Results[index] = result;
        }

        [BurstDiscard]
        private static void MarkManaged(ref bool burst) => burst = false;
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public partial struct CommitActorsJob : IJobEntity
    {
        [ReadOnly] public NativeArray<ActorState> After;

        public void Execute(ref ActorComponent actor, ref LocalTransform transform)
        {
            var state = After[actor.State.Id - 1];
            actor.State = state;
            transform.Position = new float3(state.Position.x, 1, state.Position.y);
            transform.Rotation = quaternion.LookRotationSafe(
                new float3(state.Forward.x, 0, state.Forward.y), math.up());
            transform.Scale = 1;
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct ClearEventsJob : IJob
    {
        public NativeList<CombatEvent> Events;

        public void Execute()
        {
            Events.Clear();
        }
    }
}
