using StarEra.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace StarEra.Dots
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct CopyActorsJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<ActorState> Source;
        [WriteOnly] public NativeArray<ActorState> Destination;

        public void Execute(int index) => Destination[index] = Source[index];
    }
}
