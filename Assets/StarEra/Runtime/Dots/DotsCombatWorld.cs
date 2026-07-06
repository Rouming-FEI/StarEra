using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarEra.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace StarEra.Dots
{
    public sealed class DotsCombatWorld : IDisposable
    {
        private readonly World world;
        private readonly EntityQuery query;
        private readonly int capacity;
        private readonly List<Entity> entities = new List<Entity>();
        private readonly List<ActorState> actors = new List<ActorState>();
        private readonly ReadOnlyCollection<ActorState> actorView;
        private bool disposed;

        public DotsCombatWorld(int capacity = 1024)
        {
            if (capacity < 1 || capacity > 1024) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            actorView = actors.AsReadOnly();
            world = new World("StarEra Combat");
            query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ActorComponent>());
        }
        public int EntityCount { get { CheckAlive(); return query.CalculateEntityCount(); } }
        public int ActorCount => actors.Count;
        public IReadOnlyList<ActorState> Actors => actorView;

        public int SpawnActor(ActorKind kind, float2 position)
        {
            CheckAlive();
            if (actors.Count >= capacity) throw new InvalidOperationException("Actor capacity reached.");
            var actor = CombatSpawn.Create(actors.Count + 1, kind, position);
            var entity = world.EntityManager.CreateEntity(typeof(ActorComponent), typeof(LocalTransform));
            world.EntityManager.SetComponentData(entity, new ActorComponent { State = actor });
            world.EntityManager.SetComponentData(entity, LocalTransform.FromPosition(new float3(position.x, 1, position.y)));
            entities.Add(entity);
            actors.Add(actor);
            return actor.Id;
        }
        public ActorState GetActor(int id)
        {
            CheckAlive();
            if (id <= 0 || id > actors.Count) throw new ArgumentOutOfRangeException(nameof(id));
            return actors[id - 1];
        }
        private void CheckAlive() { if (disposed) throw new ObjectDisposedException(nameof(DotsCombatWorld)); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            query.Dispose();
            world.Dispose();
        }
    }
}
