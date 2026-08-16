using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace StarEra.Dots
{
    public sealed class DotsCombatWorld : ICombatWorld, IDisposable
    {
        private readonly World world;
        private readonly EntityQuery query;
        private readonly int capacity;
        private readonly List<Entity> entities = new List<Entity>();
        private readonly List<ActorState> actors = new List<ActorState>();
        private readonly ReadOnlyCollection<ActorState> actorView;
        private readonly List<CombatEvent> events = new List<CombatEvent>();
        private readonly ReadOnlyCollection<CombatEvent> eventView;
        private readonly List<CombatCommand> single = new List<CombatCommand>(1);
        private readonly CombatSimulationSystem system;
        private readonly bool[] seen;
        private readonly CombatCommand[] scratch;
        private bool disposed, inFlight, readerPending, faulted;
        private int queuedCount;
        private ulong scheduledEnd;

        public DotsCombatWorld(int capacity = 1024)
        {
            if (capacity < 1 || capacity > 1024) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            actorView = actors.AsReadOnly();
            eventView = events.AsReadOnly();
            seen = new bool[capacity];
            scratch = new CombatCommand[capacity];
            world = new World("StarEra Combat");
            try
            {
                query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ActorComponent>());
                system = world.GetOrCreateSystemManaged<CombatSimulationSystem>();
                system.Initialize(capacity);
            }
            catch { world.Dispose(); throw; }
        }
        public int EntityCount { get { CheckAlive(); return query.CalculateEntityCount(); } }
        public int ActorCount => actors.Count;
        public bool IsCreated => !disposed && world.IsCreated;
        public IReadOnlyList<ActorState> Actors => actorView;
        public IReadOnlyList<CombatEvent> Events => eventView;
        public ulong Tick { get; private set; }
        public bool BurstActive { get; private set; }
        public ulong ScheduledTick => inFlight ? scheduledEnd : Tick + (ulong)queuedCount;

        public int SpawnActor(ActorKind kind, float2 position)
        {
            CheckSlotWritable();
            for (int index = 0; index < actors.Count; index++)
            {
                if (!CombatSpawn.CanReuse(actors[index])) continue;
                var next = CombatSpawn.Reuse(actors[index], kind, position);
                SetSlot(index, next);
                return next.Id;
            }
            if (actors.Count >= capacity) throw new InvalidOperationException("Actor capacity reached.");
            var actor = CombatSpawn.Create(actors.Count + 1, kind, position);
            var entity = world.EntityManager.CreateEntity(typeof(ActorComponent), typeof(LocalTransform));
            world.EntityManager.SetComponentData(entity, new ActorComponent { State = actor });
            world.EntityManager.SetComponentData(entity, LocalTransform.FromPosition(new float3(position.x, 1, position.y)));
            entities.Add(entity);
            actors.Add(actor);
            system.After[actor.Id - 1] = actor;
            return actor.Id;
        }
        public ActorState GetActor(int id)
        {
            CheckAlive();
            if (id <= 0 || id > actors.Count) throw new ArgumentOutOfRangeException(nameof(id));
            return actors[id - 1];
        }
        public bool RetireActor(int id, uint generation)
        {
            CheckSlotWritable();
            var actor = GetActor(id);
            if (!CombatSpawn.TryRetire(ref actor, generation)) return false;
            SetSlot(id - 1, actor);
            return true;
        }

        private void CheckSlotWritable()
        {
            CheckAlive();
            if (inFlight || readerPending || queuedCount != 0)
                throw new InvalidOperationException("Cannot change actor slots while a frame or reader is pending.");
        }

        private void SetSlot(int index, ActorState actor)
        {
            world.EntityManager.SetComponentData(entities[index], new ActorComponent { State = actor });
            var transform = LocalTransform.FromPosition(new float3(actor.Position.x, 1, actor.Position.y));
            transform.Rotation = quaternion.LookRotationSafe(new float3(actor.Forward.x, 0, actor.Forward.y), math.up());
            world.EntityManager.SetComponentData(entities[index], transform);
            actors[index] = system.Before[index] = system.After[index] = actor;
            system.Results[index] = default;
            scratch[index] = default;
            seen[index] = false;
            for (int offset = 0; offset < 4; offset++) system.Commands[offset * capacity + index] = default;
        }
        public void Step(CombatCommand command)
        {
            single.Clear();
            single.Add(command);
            Step(command.Tick, single);
        }

        public void Step(ulong tick, IReadOnlyList<CombatCommand> commands)
        {
            CheckAlive();
            if (inFlight || readerPending || queuedCount != 0)
                throw new InvalidOperationException("A frame or reader is already pending.");
            QueueTick(tick, commands);
            ScheduleQueuedTicks();
            Complete();
        }

        public void QueueTick(ulong tick, IReadOnlyList<CombatCommand> commands)
        {
            CheckAlive();
            if (inFlight || readerPending) throw new InvalidOperationException("Complete the previous frame or reader first.");
            if (queuedCount == 4) throw new InvalidOperationException("Frame tick limit reached.");
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            if (ScheduledTick == ulong.MaxValue || tick != ScheduledTick + 1)
                throw new ArgumentOutOfRangeException(nameof(tick));
            for (int index = 0; index < actors.Count; index++) seen[index] = false;
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            for (int index = 0; index < commands.Count; index++)
            {
                var command = commands[index];
                if (GetActor(command.ActorId).Retired)
                    throw new ArgumentException("Retired actor cannot receive commands.", nameof(commands));
                if (command.Tick != tick) throw new ArgumentOutOfRangeException(nameof(commands));
                if (!math.all(math.isfinite(command.Move)) || !math.all(math.isfinite(command.Aim))
                    || (command.Buttons & ~valid) != 0 || seen[command.ActorId - 1])
                    throw new ArgumentException("Invalid or duplicate actor command.", nameof(commands));
                seen[command.ActorId - 1] = true;
                scratch[command.ActorId - 1] = command;
            }
            int offset = queuedCount * capacity;
            for (int index = 0; index < actors.Count; index++)
                system.Commands[offset + index] = new CommandSlot { Value = scratch[index], Present = (byte)(seen[index] ? 1 : 0) };
            queuedCount++;
        }

        public JobHandle ScheduleQueuedTicks()
        {
            CheckAlive();
            if (inFlight || readerPending) throw new InvalidOperationException("A frame or reader is already running.");
            if (queuedCount == 0) return default;
            system.ActorCount = actors.Count;
            system.QueuedCount = queuedCount;
            system.FirstTick = Tick + 1;
            scheduledEnd = Tick + (ulong)queuedCount;
            try { system.Update(); }
            catch
            {
                // Some jobs may have written ECS state. Retrying this frame would advance it twice.
                faulted = true;
                throw;
            }
            inFlight = true;
            queuedCount = 0;
            return system.PendingHandle;
        }

        public JobHandle ScheduleActorCopy(NativeArray<ActorState> destination, JobHandle dependency = default)
        {
            CheckAlive();
            if (readerPending || queuedCount != 0)
                throw new InvalidOperationException("Complete the reader or schedule the queued frame first.");
            if (!destination.IsCreated || destination.Length < actors.Count)
                throw new ArgumentException("Destination must be created and hold every actor.", nameof(destination));
            var copy = new CopyActorsJob { Source = system.After, Destination = destination }
                .Schedule(actors.Count, 64, JobHandle.CombineDependencies(system.PendingHandle, dependency));
            system.RegisterReader(copy);
            readerPending = true;
            return copy;
        }

        public void Complete()
        {
            CheckAlive();
            if (!inFlight && !readerPending) return;
            system.PendingHandle.Complete();
            readerPending = false;
            if (!inFlight) return;
            for (int index = 0; index < actors.Count; index++) actors[index] = system.After[index];
            events.Clear();
            for (int index = 0; index < system.Events.Length; index++) events.Add(system.Events[index]);
            BurstActive = actors.Count > 0 && system.ExecutionMode[0] == 1;
            Tick = scheduledEnd;
            inFlight = false;
        }
        private void CheckAlive()
        {
            if (!IsCreated) throw new ObjectDisposedException(nameof(DotsCombatWorld));
            if (faulted) throw new InvalidOperationException("Combat scheduling failed; dispose and recreate this world.");
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // The Unity shutdown proxy may already have disposed every World.
            if (!world.IsCreated) return;
            system.PendingHandle.Complete();
            query.Dispose();
            world.Dispose();
        }
    }
}
