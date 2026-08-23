using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public sealed class CombatWorld : ICombatWorld
    {
        private readonly List<ActorState> actors = new List<ActorState>();
        private readonly List<ActorState> snapshot = new List<ActorState>();
        private readonly List<CombatEvent> events = new List<CombatEvent>();
        private readonly ReadOnlyCollection<ActorState> actorView;
        private readonly ReadOnlyCollection<CombatEvent> eventView;
        private readonly HashSet<HitKey> hits = new HashSet<HitKey>();
        private readonly List<HitKey> expiredHits = new List<HitKey>();
        private readonly List<EnemyState> brains = new List<EnemyState>();
        private readonly List<CombatCommand> commandSlots = new List<CombatCommand>();
        private readonly List<bool> present = new List<bool>();
        private readonly List<CombatCommand> single = new List<CombatCommand>(1);

        public ulong Tick { get; private set; }
        public IReadOnlyList<ActorState> Actors => actorView;
        public IReadOnlyList<CombatEvent> Events => eventView;

        public CombatWorld()
        {
            actorView = actors.AsReadOnly();
            eventView = events.AsReadOnly();
        }

        public int SpawnActor(ActorKind kind, float2 position)
        {
            for (int index = 0; index < actors.Count; index++)
            {
                if (!CombatSpawn.CanReuse(actors[index])) continue;
                var next = CombatSpawn.Reuse(actors[index], kind, position);
                SetSlot(index, next);
                return next.Id;
            }
            int id = actors.Count + 1;
            actors.Add(CombatSpawn.Create(id, kind, position));
            brains.Add(default);
            snapshot.Add(actors[id - 1]);
            commandSlots.Add(default);
            present.Add(false);
            return id;
        }

        public ActorState GetActor(int id)
        {
            if (id <= 0 || id > actors.Count) throw new ArgumentOutOfRangeException(nameof(id));
            return actors[id - 1];
        }

        public bool RetireActor(int id, uint generation)
        {
            var actor = GetActor(id);
            if (!CombatSpawn.TryRetire(ref actor, generation)) return false;
            SetSlot(id - 1, actor);
            return true;
        }

        private void SetSlot(int index, ActorState actor)
        {
            actors[index] = snapshot[index] = actor;
            brains[index] = default;
            commandSlots[index] = default;
            present[index] = false;
        }

        public void Step(CombatCommand command)
        {
            single.Clear();
            single.Add(command);
            Step(command.Tick, single);
        }

        public void Step(ulong tick, IReadOnlyList<CombatCommand> commands)
        {
            if (commands == null) throw new ArgumentNullException(nameof(commands));
            if (Tick == ulong.MaxValue) throw new InvalidOperationException("Simulation clock exhausted.");
            if (tick != Tick + 1) throw new ArgumentOutOfRangeException(nameof(tick));
            for (int index = 0; index < actors.Count; index++) present[index] = false;
            const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
                | CommandButtons.Slash | CommandButtons.Respawn;
            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                var command = commands[commandIndex];
                if (GetActor(command.ActorId).Retired)
                    throw new ArgumentException("Retired actor cannot receive commands.", nameof(commands));
                if (command.Tick != tick) throw new ArgumentOutOfRangeException(nameof(command.Tick));
                if (!math.all(math.isfinite(command.Move)) || !math.all(math.isfinite(command.Aim)))
                    throw new ArgumentException("Movement and aim must be finite.", nameof(commands));
                if ((command.Buttons & ~valid) != 0 || present[command.ActorId - 1])
                    throw new ArgumentException("Unknown buttons or duplicate actor command.", nameof(commands));
                commandSlots[command.ActorId - 1] = command;
                present[command.ActorId - 1] = true;
            }

            for (int index = 0; index < actors.Count; index++) snapshot[index] = actors[index];
            events.Clear();
            Tick++;
            for (int index = 0; index < actors.Count; index++)
            {
                var actor = snapshot[index];
                var target = !actor.Retired && !present[index] && actor.Kind != ActorKind.Player && actor.Health > 0
                    ? ClosestPlayer(actor.Position) : default;
                var result = ActorTick.Advance(actor, brains[index], commandSlots[index], present[index], target, Tick);
                actors[index] = result.Actor;
                brains[index] = result.Brain;
                if (result.Respawned) events.Add(new CombatEvent { Tick = Tick, Target = result.Actor.Id,
                    TargetGeneration = result.Actor.Generation, Kind = CombatEventKind.Respawned });
                if (result.ActionStarted) events.Add(new CombatEvent { Tick = Tick, Source = result.Actor.Id,
                    Target = result.Actor.Id, SourceGeneration = result.Actor.Generation,
                    TargetGeneration = result.Actor.Generation, Kind = CombatEventKind.ActionStarted });
            }
            RemoveExpiredHits();
            ResolveHits();
        }

        private ActorState ClosestPlayer(float2 position)
        {
            ActorState closest = default;
            float distance = float.PositiveInfinity;
            foreach (var actor in snapshot)
            {
                if (actor.Retired || actor.Kind != ActorKind.Player || actor.Health <= 0) continue;
                float current = math.distancesq(position, actor.Position);
                if (current >= distance) continue;
                closest = actor;
                distance = current;
            }
            return closest;
        }


        private void RemoveExpiredHits()
        {
            expiredHits.Clear();
            foreach (var hit in hits)
            {
                var actor = actors[hit.Attacker - 1];
                var target = actors[hit.Target - 1];
                if (actor.Retired || target.Retired || actor.Health <= 0 || actor.Action == ActionKind.Idle
                    || actor.Generation != hit.AttackerGeneration || actor.ActionSequence != hit.Sequence
                    || target.Generation != hit.TargetGeneration) expiredHits.Add(hit);
            }
            foreach (var hit in expiredHits) hits.Remove(hit);
        }

        private void ResolveHits()
        {
            for (int sourceIndex = 0; sourceIndex < actors.Count; sourceIndex++)
            {
                var source = actors[sourceIndex];
                var definition = CombatRules.GetDefinition(source.Action);
                if (source.Retired || source.Health <= 0 || definition.Damage <= 0
                    || !ActionTiming.IsActive(source.ActionStart, Tick, (uint)definition.Windup, (uint)definition.Active)) continue;
                for (int targetIndex = 0; targetIndex < actors.Count; targetIndex++)
                {
                    var target = actors[targetIndex];
                    if (target.Retired || target.Health <= 0
                        || (target.Kind == ActorKind.Player) == (source.Kind == ActorKind.Player)) continue;
                    var key = new HitKey { Attacker = source.Id, Target = target.Id, Sequence = source.ActionSequence,
                        AttackerGeneration = source.Generation, TargetGeneration = target.Generation };
                    if (hits.Contains(key)) continue;
                    bool overlaps = source.Action == ActionKind.Dash
                        ? HitMath.InSweep(source.PreviousPosition, source.Position, target.Position, definition.Range)
                        : HitMath.InArc(source.Position, source.Forward, target.Position, definition.Range, definition.CosHalfAngle);
                    if (!overlaps) continue;
                    int damage = source.Kind == ActorKind.Elite && source.Action == ActionKind.EnemyAttack ? 25 : definition.Damage;
                    int applied = CombatRules.ApplyDamage(ref target, damage, Tick);
                    if (applied == 0) continue;
                    hits.Add(key);
                    actors[targetIndex] = target;
                    events.Add(new CombatEvent { Tick = Tick, Source = source.Id, Target = target.Id,
                        SourceGeneration = source.Generation, TargetGeneration = target.Generation,
                        Amount = applied, Kind = CombatEventKind.Hit });
                    if (target.Health == 0) events.Add(new CombatEvent { Tick = Tick, Source = source.Id,
                        Target = target.Id, SourceGeneration = source.Generation,
                        TargetGeneration = target.Generation, Kind = CombatEventKind.Died });
                }
            }
        }
    }
}
