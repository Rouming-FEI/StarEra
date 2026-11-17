using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class CombatTickInputTests
    {
        private ActorState actor;
        private CombatTickInput input;
        private CombatTickInputState state;
        [SetUp] public void SetUp()
        {
            actor = CombatSpawn.Create(10, ActorKind.Player, new float2(64));
            state = default;
            input = new CombatTickInput { Tick = new NetworkTick(100), OriginTick = new NetworkTick(100),
                SessionId = 77, Epoch = 9, ActorId = 10, Generation = 1, Sequence = 1, ObservedTick = 45,
                Move = new float2(1, 0), Aim = new float2(0, 1), Buttons = CommandButtons.Attack };
        }
        [Test]
        public void RepeatedCommandsHoldMovementWithoutRepeatingButtonsOrConfirmation()
        {
            Assert.That(Resolve(100, 50, out var command), Is.True);
            Assert.That(command.Buttons, Is.EqualTo(CommandButtons.Attack));
            Assert.That(command.Move, Is.EqualTo(new float2(1, 0)));
            Assert.That(state.LastSequence, Is.EqualTo(1));
            Assert.That(state.LastTick, Is.EqualTo(50));
            input.Tick = new NetworkTick(105);
            Assert.That(Resolve(105, 55, out command), Is.True);
            Assert.That(command.Buttons, Is.EqualTo(CommandButtons.None));
            Assert.That(command.Move.x, Is.EqualTo(1));
            input.Tick = new NetworkTick(106);
            Assert.That(Resolve(106, 56, out command), Is.True);
            Assert.That(command.Move, Is.EqualTo(float2.zero));
            Assert.That(state.LastTick, Is.EqualTo(50));
        }
        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)]
        [TestCase(6)] [TestCase(7)] [TestCase(8)] [TestCase(9)] [TestCase(10)] [TestCase(11)]
        public void InvalidPayloadCannotClaimSequence(int invalid)
        {
            switch (invalid)
            {
                case 0: input.SessionId++; break;
                case 1: input.Epoch++; break;
                case 2: input.ActorId++; break;
                case 3: input.Generation++; break;
                case 4: input.Sequence = 0; break;
                case 5: input.ObservedTick = 51; break;
                case 6: input.Move.x = float.NaN; break;
                case 7: input.Aim.x = float.PositiveInfinity; break;
                case 8: input.Move.x = 1.01f; break;
                case 9: input.Buttons = (CommandButtons)128; break;
                case 10: input.OriginTick = new NetworkTick(101); break;
                case 11: input.Tick = default; break;
            }
            Assert.That(Resolve(100, 50, out _), Is.False);
            Assert.That(state.HighWater, Is.Zero);
        }
        [Test]
        public void RejectsFutureAndOldSlotsButAcceptsBoundedPastCommandsAcrossWrap()
        {
            Assert.That(Resolve(99, 50, out _), Is.False);
            Assert.That(Resolve(107, 50, out _), Is.False);
            input.Tick = input.OriginTick = new NetworkTick(0x7ffffffe);
            Assert.That(Resolve(1, 50, out var command), Is.True);
            Assert.That(command.Move.x, Is.EqualTo(1));
        }
        [Test]
        public void NewSequenceMayDeliverAnEdgeAfterItsMovementHasExpired()
        {
            input.Tick = new NetworkTick(110);
            Assert.That(Resolve(110, 60, out var command), Is.True);
            Assert.That(command.Move, Is.EqualTo(float2.zero));
            Assert.That(command.Buttons, Is.EqualTo(CommandButtons.Attack));
            Assert.That(state.LastTick, Is.EqualTo(60));
            input.Sequence = 2;
            input.Tick = new NetworkTick(221);
            Assert.That(Resolve(221, 171, out _), Is.False);
            Assert.That(state.HighWater, Is.EqualTo(1));
        }
        [Test]
        public void LifeChangesClearAcknowledgementButPreserveSequenceHighWater()
        {
            Assert.That(Resolve(100, 50, out _), Is.True);
            actor.Generation++;
            CombatTickInputResolver.RefreshLife(actor, ref state);
            Assert.That(state.LastSequence, Is.Zero);
            Assert.That(state.LastTick, Is.Zero);
            Assert.That(state.HighWater, Is.EqualTo(1));
            input.Generation = actor.Generation;
            Assert.That(Resolve(100, 51, out _), Is.False);
            input.Sequence = 2;
            Assert.That(Resolve(100, 51, out _), Is.True);
            actor.Retired = true;
            CombatTickInputResolver.RefreshLife(actor, ref state);
            Assert.That(state.LastSequence, Is.Zero);
            Assert.That(Resolve(100, 52, out _), Is.False);
        }
        [Test]
        public void OldSequencesAndExpiredObservedSnapshotsCannotDriveTheActor()
        {
            input.Sequence = 2;
            Assert.That(Resolve(100, 50, out _), Is.True);
            input.Sequence = 1;
            Assert.That(Resolve(100, 51, out _), Is.False);
            input.Sequence = 3;
            Assert.That(Resolve(100, 166, out _), Is.False);
            Assert.That(state.LastSequence, Is.EqualTo(2));
        }
        private bool Resolve(uint networkTick, ulong tick, out CombatCommand command)
            => CombatTickInputResolver.TryResolve(input, actor, 77, 9, new NetworkTick(networkTick), tick, ref state, out command);
    }
}
