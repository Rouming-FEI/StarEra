using System;
using Unity.Mathematics;

namespace StarEra.Simulation
{
    public enum ActorKind { Player, Enemy, Elite }
    public enum ActionKind { Idle, Attack1, Attack2, Attack3, Dodge, Dash, Slash, EnemyAttack, Dead }
    [Flags]
    public enum CommandButtons { None = 0, Attack = 1, Dodge = 2, Dash = 4, Slash = 8, Respawn = 16 }

    public struct CombatCommand
    {
        public ulong Tick;
        public int ActorId;
        public float2 Move, Aim;
        public CommandButtons Buttons;
    }

    public struct ActorState
    {
        public int Id, Health, MaxHealth, ComboIndex;
        public uint Generation, ActionSequence;
        public ActorKind Kind;
        public ActionKind Action;
        public float2 Position, PreviousPosition, Forward, MotionDirection, SpawnPosition;
        public ulong ActionStart, NextDodge, NextDash, NextSlash, DeathTick, ComboExpires;
        public bool BufferedAttack, Retired;
    }

    public struct ActionDefinition
    {
        public int Windup, Active, Recovery, Damage, Cooldown;
        public float Range, CosHalfAngle, MoveSpeed;
    }

    public struct HitKey : IEquatable<HitKey>
    {
        public int Attacker, Target;
        public uint AttackerGeneration, TargetGeneration, Sequence;
        public bool Equals(HitKey other) => Attacker == other.Attacker && Target == other.Target
            && AttackerGeneration == other.AttackerGeneration
            && TargetGeneration == other.TargetGeneration && Sequence == other.Sequence;
        public override bool Equals(object obj) => obj is HitKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Attacker;
                hash = hash * 397 ^ Target;
                hash = hash * 397 ^ (int)AttackerGeneration;
                hash = hash * 397 ^ (int)TargetGeneration;
                return hash * 397 ^ (int)Sequence;
            }
        }
    }

    public enum CombatEventKind { ActionStarted, Hit, Died, Respawned }
    public struct CombatEvent
    {
        public ulong Tick;
        public int Source, Target, Amount;
        public uint SourceGeneration, TargetGeneration;
        public CombatEventKind Kind;
    }

    public enum EnemyMode { Idle, Chase, Return }
    public struct EnemyState { public int Target; public EnemyMode Mode; }
    public struct EnemyIntent
    {
        public int ActorId;
        public float2 Move, Aim;
        public bool Attack;
    }
}
