using StarEra.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine.Jobs;

namespace StarEra.Client
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High, CompileSynchronously = true)]
    public struct ActorPoseJob : IJobParallelForTransform
    {
        [ReadOnly] public NativeArray<ActorState> States;
        [ReadOnly] public NativeArray<int> ActorIndices;
        [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<byte> ExecutionMode;
        public float Alpha;

        public void Execute(int index, TransformAccess target)
        {
            var state = States[ActorIndices[index]];
            var position = math.lerp(state.PreviousPosition, state.Position, Alpha);
            target.SetPositionAndRotation(new float3(position.x, 1, position.y),
                quaternion.LookRotationSafe(new float3(state.Forward.x, 0, state.Forward.y), math.up()));
            if (index == 0)
            {
                bool burst = true;
                MarkManaged(ref burst);
                ExecutionMode[0] = burst ? (byte)1 : (byte)2;
            }
        }

        [BurstDiscard]
        private static void MarkManaged(ref bool burst) => burst = false;
    }
}
