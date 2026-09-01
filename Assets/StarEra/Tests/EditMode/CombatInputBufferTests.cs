using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Mathematics;

namespace StarEra.Tests
{
    public class CombatInputBufferTests
    {
        private ActorState actor;
        private CombatInputBuffer buffer;
        [SetUp] public void SetUp()
        {
            actor = CombatSpawn.Create(10, ActorKind.Player, new float2(64));
            buffer = new CombatInputBuffer(77, 9, actor);
        }

        [Test]
        public void ValidIntentIsConsumedOnceAndMovementExpiresAfterSixTicks()
        {
            var request = Request(1);
            request.Buttons = CommandButtons.Attack;
            Assert.That(buffer.TryEnqueue(request, actor, 100), Is.True);
            var command = buffer.Consume(actor, 101);
            Assert.That(command.ActorId, Is.EqualTo(10));
            Assert.That(command.Tick, Is.EqualTo(101));
            Assert.That(command.Buttons, Is.EqualTo(CommandButtons.Attack));
            Assert.That(command.Move, Is.EqualTo(new float2(1, 0)));
            Assert.That(buffer.LastConsumedSequence, Is.EqualTo(1));
            command = buffer.Consume(actor, 102);
            Assert.That(command.Buttons, Is.EqualTo(CommandButtons.None));
            Assert.That(command.Move, Is.EqualTo(new float2(1, 0)));
            Assert.That(buffer.Consume(actor, 106).Move, Is.EqualTo(float2.zero));
        }

        [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)]
        [TestCase(5)] [TestCase(6)] [TestCase(7)] [TestCase(8)] [TestCase(9)]
        [TestCase(10)] [TestCase(11)] [TestCase(12)]
        public void InvalidPayloadCannotClaimSequenceOrQueueSlot(int invalid)
        {
            var request = Request(1);
            switch (invalid)
            {
                case 0: request.SessionId++; break;
                case 1: request.Epoch++; break;
                case 2: request.ActorId++; break;
                case 3: request.Generation++; break;
                case 4: request.Sequence = 0; break;
                case 5: request.ObservedTick = 0; break;
                case 6: request.ObservedTick = 101; break;
                case 7: request.Move.x = float.NaN; break;
                case 8: request.Aim.y = float.PositiveInfinity; break;
                case 9: request.Move.x = 1.01f; break;
                case 10: request.Aim.y = -1.01f; break;
                case 11: request.Buttons = (CommandButtons)128; break;
                case 12: request.ObservedTick = 1; break;
            }
            ulong now = invalid == 12 ? 122ul : 100ul;
            Assert.That(buffer.TryEnqueue(request, actor, now), Is.False);
            Assert.That(buffer.TryEnqueue(Request(1, now), actor, now), Is.True);
        }

        [Test]
        public void DuplicateAndOldSequencesCannotReplayAnAction()
        {
            Assert.That(buffer.TryEnqueue(Request(2), actor, 100), Is.True);
            Assert.That(buffer.TryEnqueue(Request(2), actor, 100), Is.False);
            Assert.That(buffer.TryEnqueue(Request(1), actor, 100), Is.False);
            buffer.Consume(actor, 101);
            Assert.That(buffer.LastConsumedSequence, Is.EqualTo(2));
        }

        [Test]
        public void FullQueueRejectsWithoutAdvancingSequenceAndPreservesButtonEdges()
        {
            for (ulong sequence = 1; sequence <= 8; sequence++)
            {
                var request = Request(sequence);
                request.Buttons = CommandButtons.Attack;
                Assert.That(buffer.TryEnqueue(request, actor, 100), Is.True);
            }
            Assert.That(buffer.TryEnqueue(Request(9), actor, 100), Is.False);
            for (ulong tick = 101; tick <= 108; tick++)
                Assert.That(buffer.Consume(actor, tick).Buttons, Is.EqualTo(CommandButtons.Attack));
            Assert.That(buffer.TryEnqueue(Request(9, 108), actor, 108), Is.True);
        }

        [Test]
        public void ConsumptionRejectsExpiredOrChangedLifeAndKeepsSequenceHighWater()
        {
            Assert.That(buffer.TryEnqueue(Request(1), actor, 100), Is.True);
            Assert.That(buffer.Consume(actor, 221).Move, Is.EqualTo(float2.zero));
            Assert.That(buffer.LastConsumedSequence, Is.Zero);
            Assert.That(buffer.TryEnqueue(Request(2, 221), actor, 221), Is.True);
            actor.Generation++;
            Assert.That(buffer.Consume(actor, 222).Move, Is.EqualTo(float2.zero));
            var request = Request(2, 222);
            request.Generation = actor.Generation;
            Assert.That(buffer.TryEnqueue(request, actor, 222), Is.False);
            request.Sequence = 3;
            Assert.That(buffer.TryEnqueue(request, actor, 222), Is.True);
            Assert.That(buffer.Consume(actor, 223).Move, Is.EqualTo(new float2(1, 0)));
        }

        [TestCase(true)] [TestCase(false)]
        public void RetiredOrEnemyActorCannotConsumePlayerInput(bool retire)
        {
            Assert.That(buffer.TryEnqueue(Request(1), actor, 100), Is.True);
            if (retire) actor.Retired = true;
            else actor.Kind = ActorKind.Enemy;
            Assert.That(buffer.Consume(actor, 101).Move, Is.EqualTo(float2.zero));
            Assert.That(buffer.TryEnqueue(Request(2), actor, 101), Is.False);
        }

        [Test]
        public void AcknowledgementUsesConsumptionTickAndDoesNotAdvanceForHeldMovement()
        {
            Assert.That(buffer.TryEnqueue(Request(1), actor, 100), Is.True);
            AssertAcknowledgement(0, 0);
            buffer.Consume(actor, 101);
            AssertAcknowledgement(1, 101);
            buffer.Consume(actor, 102);
            AssertAcknowledgement(1, 101);
            buffer.Consume(actor, 106);
            AssertAcknowledgement(1, 101);
        }

        [Test]
        public void BatchedInputsEachConfirmTheirActualSimulationTick()
        {
            for (ulong sequence = 1; sequence <= 8; sequence++)
                Assert.That(buffer.TryEnqueue(Request(sequence), actor, 100), Is.True);
            for (ulong sequence = 1; sequence <= 8; sequence++)
            {
                buffer.Consume(actor, 100 + sequence);
                AssertAcknowledgement(sequence, 100 + sequence);
            }
        }

        [Test]
        public void RejectedOrExpiredInputsNeverClaimConsumption()
        {
            buffer.TryEnqueue(Request(1), actor, 100);
            buffer.Consume(actor, 101);
            var invalid = Request(3, 101);
            invalid.Generation++;
            Assert.That(buffer.TryEnqueue(invalid, actor, 101), Is.False);
            buffer.TryEnqueue(Request(2, 101), actor, 101);
            buffer.Consume(actor, 222);
            AssertAcknowledgement(1, 101);
            Assert.That(buffer.TryEnqueue(Request(3, 222), actor, 222), Is.True);
            buffer.Consume(actor, 223);
            AssertAcknowledgement(3, 223);
        }

        [TestCase(true)] [TestCase(false)]
        public void ReadingAfterLifeChangeClearsConfirmationBeforeTheNextConsumption(bool retired)
        {
            buffer.TryEnqueue(Request(1), actor, 100);
            buffer.Consume(actor, 101);
            if (retired) actor.Retired = true; else actor.Generation++;
            AssertAcknowledgement(0, 0);
            if (retired) return;
            var request = Request(1, 102);
            request.Generation = actor.Generation;
            Assert.That(buffer.TryEnqueue(request, actor, 102), Is.False, "Life changes must not rewind the connection sequence.");
            request.Sequence = 2;
            Assert.That(buffer.TryEnqueue(request, actor, 102), Is.True);
            buffer.Consume(actor, 103);
            AssertAcknowledgement(2, 103);
        }

        private void AssertAcknowledgement(ulong sequence, ulong tick)
        {
            buffer.ReadAcknowledgement(actor, out var actualSequence, out var actualTick);
            Assert.That(actualSequence, Is.EqualTo(sequence));
            Assert.That(actualTick, Is.EqualTo(tick));
        }

        private static CombatInputRequest Request(ulong sequence, ulong observed = 100) => new CombatInputRequest
        {
            SessionId = 77, Epoch = 9, ActorId = 10, Generation = 1, Sequence = sequence,
            ObservedTick = observed, Move = new float2(1, 0), Aim = new float2(0, 1)
        };
    }
}
