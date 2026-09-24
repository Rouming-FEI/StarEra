using System;
using System.Collections.Generic;
using StarEra.Simulation;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Networking
{
    public struct CombatAoiSettings : IComponentData
    {
        public float EnterRadius, ExitRadius, MaxHeight, ThreatRadius;
        public uint ExitDelayTicks, ThreatRetentionTicks;
        public static CombatAoiSettings Default => new CombatAoiSettings
            { EnterRadius = 64, ExitRadius = 80, MaxHeight = 12, ExitDelayTicks = 30,
                ThreatRadius = 256, ThreatRetentionTicks = 180 };
        internal bool Matches(CombatAoiSettings other) => EnterRadius == other.EnterRadius
            && ExitRadius == other.ExitRadius && MaxHeight == other.MaxHeight && ExitDelayTicks == other.ExitDelayTicks
            && ThreatRadius == other.ThreatRadius && ThreatRetentionTicks == other.ThreatRetentionTicks;
    }
    // Server-owned spatial metadata. Missing metadata explicitly means the current flat region 0, height 0.
    public struct CombatAoiSpace : IComponentData { public int Region; public float Height; }
    public struct CombatAoiStatus : IComponentData
    {
        public ulong Tick;
        public int IndexedActors, Observers, RelevantPairs;
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(SimulationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(CombatServerSystem))]
    [UpdateAfter(typeof(EndSimulationEntityCommandBufferSystem))]
    [UpdateBefore(typeof(GhostSendSystem))]
    public partial class CombatAoiSystem : SystemBase
    {
        private sealed class Subscription
        {
            public ulong Epoch;
            public int ActorId;
            public uint Generation;
            public AoiObserver Observer;
            public CombatThreatCache Threats;
            public readonly Dictionary<int, uint> Relevant = new Dictionary<int, uint>(Capacity);
        }
        private const int Capacity = 1024, MaxObservers = 32;
        private readonly AoiQuadtree tree = new AoiQuadtree(0, new float2(1024), Capacity);
        private readonly Dictionary<int, Entity> actorsById = new Dictionary<int, Entity>(Capacity);
        private readonly Dictionary<Entity, Subscription> subscriptions = new Dictionary<Entity, Subscription>(MaxObservers);
        private readonly HashSet<Entity> live = new HashSet<Entity>();
        private readonly List<Entity> removed = new List<Entity>(MaxObservers);
        private readonly CombatNetworkClock clock = new CombatNetworkClock();
        private EntityQuery actors, connections, relevancy, times, sessions;
        private Entity settingsEntity;
        private CombatAoiSettings previous;
        private NetworkTick lastEventBatch;
        internal NetworkTick UpdatedNetworkTick { get; private set; }

        protected override void OnCreate()
        {
            actors = GetEntityQuery(typeof(CombatGhostState), typeof(GhostInstance));
            connections = GetEntityQuery(typeof(CombatPlayerConnection), typeof(SessionConnection),
                typeof(NetworkId), typeof(NetworkStreamConnection), typeof(NetworkStreamInGame));
            relevancy = GetEntityQuery(typeof(GhostRelevancy));
            times = GetEntityQuery(typeof(NetworkTime));
            sessions = GetEntityQuery(typeof(SessionStatus));
            settingsEntity = EntityManager.CreateEntity(typeof(CombatAoiSettings), typeof(CombatAoiStatus));
            EntityManager.SetComponentData(settingsEntity, CombatAoiSettings.Default);
            RequireForUpdate(relevancy); RequireForUpdate(times); RequireForUpdate(sessions);
        }

        protected override void OnUpdate()
        {
            var time = times.GetSingleton<NetworkTime>();
            if (!time.ServerTick.IsValid || clock.Advance(time.ServerTick, time.SimulationStepBatchSize) == 0) return;
            var settings = EntityManager.GetComponentData<CombatAoiSettings>(settingsEntity);
            if (!settings.Matches(previous))
            {
                // Validate before discarding the current caches. Invalid configuration must fail visibly.
                NewObserver(settings);
                NewThreats(settings);
                subscriptions.Clear(); previous = settings;
            }
            // The framework owns the map. Complete its previous readers before clear/capacity/write.
            EntityManager.CompleteAllTrackedJobs();
            var relevance = relevancy.GetSingleton<GhostRelevancy>();
            relevance.GhostRelevancyMode = GhostRelevancyMode.SetIsRelevant;
            var map = relevance.GhostRelevancySet;
            map.Clear();
            if (map.Capacity < Capacity * MaxObservers) map.Capacity = Capacity * MaxObservers;
            tree.Clear(); actorsById.Clear(); live.Clear();
            ulong sessionId = sessions.GetSingleton<SessionStatus>().SessionId;
            using (var current = actors.ToEntityArray(Allocator.Temp))
                foreach (var entity in current)
                {
                    var ghost = EntityManager.GetComponentData<CombatGhostState>(entity);
                    if (ghost.State.Retired || ghost.SessionId != sessionId) continue;
                    var space = EntityManager.HasComponent<CombatAoiSpace>(entity)
                        ? EntityManager.GetComponentData<CombatAoiSpace>(entity) : default;
                    tree.Add(new AoiPoint(ghost.State.Id, ghost.State.Generation, ghost.State.Position, space.Region, space.Height));
                    actorsById.Add(ghost.State.Id, entity);
                }
            int pairs = 0;
            var server = World.GetExistingSystemManaged<CombatServerSystem>();
            IReadOnlyList<CombatEvent> events = server != null && server.EventBatchTick.IsValid
                && server.EventBatchTick != lastEventBatch ? server.CapturedEvents : Array.Empty<CombatEvent>();
            using (var current = connections.ToEntityArray(Allocator.Temp))
            {
                // Release departed identities before admitting replacements at the observer limit.
                foreach (var connection in current)
                    if (!EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                        && !EntityManager.HasComponent<SessionJoinRejected>(connection)) live.Add(connection);
                removed.Clear();
                foreach (var pair in subscriptions) if (!live.Contains(pair.Key)) removed.Add(pair.Key);
                foreach (var connection in removed) subscriptions.Remove(connection);
                live.Clear();
                foreach (var connection in current)
                {
                    if (EntityManager.HasComponent<NetworkStreamRequestDisconnect>(connection)
                        || EntityManager.HasComponent<SessionJoinRejected>(connection)) continue;
                    var owner = EntityManager.GetComponentData<CombatPlayerConnection>(connection);
                    var identity = EntityManager.GetComponentData<SessionConnection>(connection);
                    int networkId = EntityManager.GetComponentData<NetworkId>(connection).Value;
                    if (owner.Epoch != identity.ConnectionEpoch || owner.NetworkId != networkId
                        || !tree.TryGet(owner.ActorId, out var point)) continue;
                    var ownedEntity = actorsById[owner.ActorId];
                    var published = EntityManager.GetComponentData<CombatGhostState>(ownedEntity);
                    if (published.OwnerEpoch != owner.Epoch || published.State.Kind != ActorKind.Player
                        || !EntityManager.HasComponent<GhostOwner>(ownedEntity)
                        || EntityManager.GetComponentData<GhostOwner>(ownedEntity).NetworkId != networkId) continue;
                    live.Add(connection);
                    if (!subscriptions.TryGetValue(connection, out var cache) || cache.Epoch != owner.Epoch
                        || cache.ActorId != owner.ActorId || cache.Generation != point.Generation)
                    {
                        if (subscriptions.Count >= MaxObservers && !subscriptions.ContainsKey(connection))
                            throw new InvalidOperationException("AOI observer capacity exceeded.");
                        subscriptions[connection] = cache = new Subscription { Epoch = owner.Epoch,
                            ActorId = owner.ActorId, Generation = point.Generation, Observer = NewObserver(settings),
                            Threats = NewThreats(settings) };
                    }
                    cache.Observer.Update(clock.Tick, point, tree);
                    cache.Threats.Update(clock.Tick, point, tree, events);
                    cache.Relevant.Clear();
                    foreach (var target in cache.Observer.Current)
                    {
                        cache.Relevant[target.Id] = target.Generation;
                        AddRelevant(networkId, target.Id, ref map, ref pairs);
                    }
                    foreach (var target in cache.Threats.Current)
                    {
                        cache.Relevant[target.Id] = target.Generation;
                        AddRelevant(networkId, target.Id, ref map, ref pairs);
                    }
                    // Ownership remains visible even when future spatial filters change.
                    AddRelevant(networkId, owner.ActorId, ref map, ref pairs);
                    cache.Relevant[point.Id] = point.Generation;
                }
            }
            removed.Clear();
            foreach (var pair in subscriptions) if (!live.Contains(pair.Key)) removed.Add(pair.Key);
            foreach (var connection in removed) subscriptions.Remove(connection);
            EntityManager.SetComponentData(relevancy.GetSingletonEntity(), relevance);
            EntityManager.SetComponentData(settingsEntity, new CombatAoiStatus
                { Tick = clock.Tick, IndexedActors = tree.Count, Observers = subscriptions.Count, RelevantPairs = pairs });
            UpdatedNetworkTick = time.ServerTick;
            if (server != null) lastEventBatch = server.EventBatchTick;
        }

        internal bool AllowsEvent(Entity connection, CombatEvent value)
        {
            if (!subscriptions.TryGetValue(connection, out var cache)) return false;
            if (value.Source == cache.ActorId || value.Target == cache.ActorId) return true;
            return cache.Relevant.TryGetValue(value.Source, out uint source) && source == value.SourceGeneration
                || cache.Relevant.TryGetValue(value.Target, out uint target) && target == value.TargetGeneration;
        }

        private void AddRelevant(int networkId, int actorId,
            ref NativeParallelHashMap<RelevantGhostForConnection, int> map, ref int count)
        {
            int ghostId = EntityManager.GetComponentData<GhostInstance>(actorsById[actorId]).ghostId;
            if (ghostId > 0 && map.TryAdd(new RelevantGhostForConnection(networkId, ghostId), 1)) count++;
        }
        private static AoiObserver NewObserver(CombatAoiSettings value)
            => new AoiObserver(value.EnterRadius, value.ExitRadius, value.ExitDelayTicks, value.MaxHeight, Capacity);
        private static CombatThreatCache NewThreats(CombatAoiSettings value)
            => new CombatThreatCache(value.ThreatRetentionTicks, value.ThreatRadius, value.MaxHeight, value.ExitRadius);
    }
}
