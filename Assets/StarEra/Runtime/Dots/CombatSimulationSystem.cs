using System;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Transforms;

namespace StarEra.Dots
{
    [DisableAutoCreation]
    public partial class CombatSimulationSystem : SystemBase
    {
        public NativeArray<ActorState> Before, After;
        public NativeArray<ActorTickResult> Results;
        public NativeArray<CommandSlot> Commands;
        public NativeArray<byte> ExecutionMode;
        public NativeList<CombatEvent> Events;
        public NativeHashSet<HitKey> Hits;
        public NativeList<HitKey> HitKeys;
        public int Capacity, ActorCount, QueuedCount;
        public ulong FirstTick;
        private EntityQuery actorQuery;
        public JobHandle PendingHandle => Dependency;

        public void RegisterReader(JobHandle reader)
        {
            Dependency = JobHandle.CombineDependencies(Dependency, reader);
        }

        protected override void OnCreate()
        {
            actorQuery = GetEntityQuery(ComponentType.ReadWrite<ActorComponent>(),
                ComponentType.ReadWrite<LocalTransform>());
        }

        public void Initialize(int capacity)
        {
            if (Before.IsCreated) throw new InvalidOperationException("System already initialized.");
            Capacity = capacity;
            Before = new NativeArray<ActorState>(capacity, Allocator.Persistent);
            After = new NativeArray<ActorState>(capacity, Allocator.Persistent);
            Results = new NativeArray<ActorTickResult>(capacity, Allocator.Persistent);
            Commands = new NativeArray<CommandSlot>(capacity * 4, Allocator.Persistent);
            ExecutionMode = new NativeArray<byte>(1, Allocator.Persistent);
            Events = new NativeList<CombatEvent>(capacity * 8, Allocator.Persistent);
            Hits = new NativeHashSet<HitKey>(capacity * capacity, Allocator.Persistent);
            HitKeys = new NativeList<HitKey>(capacity * capacity, Allocator.Persistent);
        }

        protected override void OnUpdate()
        {
            var handle = new ClearEventsJob { Events = Events }.Schedule(Dependency);
            try
            {
                for (int slot = 0; slot < QueuedCount; slot++)
                {
                    ulong tick = FirstTick + (ulong)slot;
                    if (ActorCount == 0) continue;
                    handle = new SnapshotJob { Before = Before }.ScheduleParallel(actorQuery, handle);
                    handle = new AdvanceActorsJob { Before = Before, After = After, Results = Results, ExecutionMode = ExecutionMode,
                        Commands = Commands, CommandOffset = slot * Capacity, Count = ActorCount, Tick = tick }
                        .ScheduleParallel(actorQuery, handle);
                    var candidates = new NativeStream(ActorCount, Allocator.TempJob);
                    try
                    {
                        handle = new FindHitsJob { States = After, Count = ActorCount, Tick = tick,
                            Writer = candidates.AsWriter() }.Schedule(ActorCount, 32, handle);
                        handle = new ResolveHitsJob { States = After, Results = Results, Count = ActorCount,
                            Tick = tick, Reader = candidates.AsReader(), Hits = Hits, HitKeys = HitKeys, Events = Events }
                            .Schedule(handle);
                        var release = candidates.Dispose(handle);
                        handle = JobHandle.CombineDependencies(handle, release);
                        handle = new CommitActorsJob { After = After }.ScheduleParallel(actorQuery, handle);
                    }
                    catch
                    {
                        handle.Complete();
                        if (candidates.IsCreated) candidates.Dispose();
                        throw;
                    }
                }
            }
            finally { Dependency = handle; }
        }

        protected override void OnDestroy()
        {
            Dependency.Complete();
            if (Before.IsCreated) Before.Dispose();
            if (After.IsCreated) After.Dispose();
            if (Results.IsCreated) Results.Dispose();
            if (Commands.IsCreated) Commands.Dispose();
            if (ExecutionMode.IsCreated) ExecutionMode.Dispose();
            if (Events.IsCreated) Events.Dispose();
            if (Hits.IsCreated) Hits.Dispose();
            if (HitKeys.IsCreated) HitKeys.Dispose();
        }
    }
}
