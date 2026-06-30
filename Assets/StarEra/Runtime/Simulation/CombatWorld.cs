using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public sealed class CombatWorld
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
            int health;
            switch (kind)
            {
                case ActorKind.Player: health = 100; break;
                case ActorKind.Enemy: health = 60; break;
                case ActorKind.Elite: health = 240; break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
            if (!math.all(math.isfinite(position)) || math.any(position < 1) || math.any(position > 127))
                throw new ArgumentOutOfRangeException(nameof(position));
            int id = actors.Count + 1;
            actors.Add(new ActorState
            {
                Id = id, Generation = 1, Kind = kind, Health = health, MaxHealth = health,
                Position = position, PreviousPosition = position, SpawnPosition = position,
                Forward = new float2(0, 1), Action = ActionKind.Idle
            });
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
                GetActor(command.ActorId);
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
                var actor = actors[index];
                bool controlled = present[index];
                actor.PreviousPosition = actor.Position;
                if (actor.Action == ActionKind.Dead)
                {
                    brains[index] = default;
                    bool requested = actor.Kind != ActorKind.Player
                        || (controlled && (commandSlots[index].Buttons & CommandButtons.Respawn) != 0);
                    if (requested && CombatRules.TryRespawn(ref actor, Tick))
                        events.Add(new CombatEvent { Tick = Tick, Target = actor.Id, Kind = CombatEventKind.Respawned });
                    actors[index] = actor;
                    continue;
                }
                uint sequence = actor.ActionSequence;
                CombatRules.AdvanceAction(ref actor, Tick);
                var intent = controlled ? commandSlots[index] : new CombatCommand { ActorId = actor.Id, Tick = Tick };
                bool hasIntent = controlled;
                if (!controlled && actor.Kind != ActorKind.Player)
                {
                    var brain = brains[index];
                    var ai = EnemyBrain.Resolve(ref brain, actor, ClosestPlayer(actor.Position));
                    brains[index] = brain;
                    intent.Move = ai.Move;
                    intent.Aim = ai.Aim;
                    intent.Buttons = ai.Attack ? CommandButtons.Attack : CommandButtons.None;
                    hasIntent = true;
                }
                if (hasIntent)
                {
                    if (actor.Action == ActionKind.Idle && math.any(intent.Aim != 0))
                        actor.Forward = NormalizeDirection(intent.Aim);
                    CombatRules.TryStartAction(ref actor, intent, Tick);
                }
                float2 movement = float2.zero;
                if (actor.Action == ActionKind.Idle && hasIntent)
                {
                    float speed = actor.Kind == ActorKind.Player ? 6 : actor.Kind == ActorKind.Enemy ? 2.5f : 2;
                    movement = LimitMovement(intent.Move) * speed;
                }
                else if (actor.Action == ActionKind.Dodge || actor.Action == ActionKind.Dash)
                {
                    var definition = CombatRules.GetDefinition(actor.Action);
                    if (ActionTiming.IsActive(actor.ActionStart, Tick, (uint)definition.Windup, (uint)definition.Active))
                        movement = actor.MotionDirection * definition.MoveSpeed;
                }
                actor.Position = math.clamp(actor.Position + movement / 60f, new float2(1), new float2(127));
                if (actor.ActionSequence != sequence)
                    events.Add(new CombatEvent { Tick = Tick, Source = actor.Id, Target = actor.Id,
                        Kind = CombatEventKind.ActionStarted });
                actors[index] = actor;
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
                if (actor.Kind != ActorKind.Player || actor.Health <= 0) continue;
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
                if (actor.Health <= 0 || actor.Action == ActionKind.Idle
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
                if (source.Health <= 0 || definition.Damage <= 0
                    || !ActionTiming.IsActive(source.ActionStart, Tick, (uint)definition.Windup, (uint)definition.Active)) continue;
                for (int targetIndex = 0; targetIndex < actors.Count; targetIndex++)
                {
                    var target = actors[targetIndex];
                    if (target.Health <= 0 || (target.Kind == ActorKind.Player) == (source.Kind == ActorKind.Player)) continue;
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
                        Amount = applied, Kind = CombatEventKind.Hit });
                    if (target.Health == 0) events.Add(new CombatEvent { Tick = Tick, Source = source.Id,
                        Target = target.Id, Kind = CombatEventKind.Died });
                }
            }
        }
        private static float2 LimitMovement(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum > 1) value /= maximum;
            float squared = math.lengthsq(value);
            return squared > 1 ? value * math.rsqrt(squared) : value;
        }

        internal static float2 NormalizeDirection(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum == 0) return new float2(0, 1);
            value /= maximum;
            return value * math.rsqrt(math.lengthsq(value));
        }
    }
}
