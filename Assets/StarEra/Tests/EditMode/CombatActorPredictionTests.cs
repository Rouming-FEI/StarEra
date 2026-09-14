using NUnit.Framework;
using StarEra.Networking;
using StarEra.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Unity.NetCode;

namespace StarEra.Tests
{
    public class CombatActorPredictionTests
    {
        private World world;
        private DynamicBuffer<CombatTickInput> history;
        private CombatPredictedState prediction;
        [SetUp] public void SetUp()
        {
            world = new World("ActorPredictionTest");
            history = world.EntityManager.AddBuffer<CombatTickInput>(world.EntityManager.CreateEntity());
            prediction = new CombatPredictedState { State = CombatSpawn.Create(10, ActorKind.Player, new float2(64)),
                SimulationTick = 50, NetworkTick = new NetworkTick(100).SerializedData, CommandDriven = true };
        }
        [TearDown] public void TearDown() => world.Dispose();
        [Test]
        public void ReplaysSharedMovementAtEachMappedTickAndNeverMutatesTheAuthoritativeValue()
        {
            var authority = prediction;
            Add(101, CommandButtons.None);
            Assert.That(Advance(104), Is.True);
            Assert.That(prediction.State.Position.x, Is.EqualTo(64.4f).Within(0.0001f));
            Assert.That(prediction.SimulationTick, Is.EqualTo(54));
            Assert.That(authority.State.Position.x, Is.EqualTo(64));
            Assert.That(prediction.Input.LastTick, Is.EqualTo(51));
            var once = prediction;
            Assert.That(Advance(104), Is.False);
            Assert.That(prediction, Is.EqualTo(once));
        }
        [Test]
        public void RestoringAnAuthoritativeBackupReplaysAnActionOnlyOnce()
        {
            Add(101, CommandButtons.Dodge);
            var backup = prediction;
            Assert.That(Advance(104), Is.True);
            var expected = prediction;
            prediction = backup;
            Assert.That(Advance(104), Is.True);
            Assert.That(prediction.State, Is.EqualTo(expected.State));
            Assert.That(prediction.State.ActionSequence, Is.EqualTo(1));
            Assert.That(Advance(105), Is.True);
            Assert.That(prediction.State.ActionSequence, Is.EqualTo(1));
        }
        [Test]
        public void NoInputAdvancesExistingActionsAndDeathNeverPredictsRespawn()
        {
            prediction.State.Action = ActionKind.Attack1;
            prediction.State.ActionStart = 30;
            Assert.That(Advance(101), Is.True);
            Assert.That(prediction.State.Action, Is.EqualTo(ActionKind.Idle));
            prediction.State.Action = ActionKind.Dead;
            prediction.State.Health = 0;
            prediction.State.DeathTick = 1;
            prediction.SimulationTick = 300;
            Add(102, CommandButtons.Respawn);
            Assert.That(Advance(102), Is.True);
            Assert.That(prediction.State.Generation, Is.EqualTo(1));
            Assert.That(prediction.State.Health, Is.Zero);
        }
        [TestCase(99u)] [TestCase(105u)] [TestCase(0u)]
        public void RejectsBackwardsInvalidOrOverlargeReplayWithoutChangingState(uint tick)
        {
            var before = prediction;
            var end = tick == 0 ? default : new NetworkTick(tick);
            Assert.That(CombatActorPrediction.TryAdvance(ref prediction, end, history, 77, 9), Is.False);
            Assert.That(prediction, Is.EqualTo(before));
        }
        [Test]
        public void HandlesWrapAndRefusesLegacyRpcMode()
        {
            prediction.NetworkTick = new NetworkTick(0x7ffffffe).SerializedData;
            Assert.That(Advance(1), Is.True);
            Assert.That(prediction.SimulationTick, Is.EqualTo(53));
            prediction.CommandDriven = false;
            var before = prediction;
            Assert.That(Advance(2), Is.False);
            Assert.That(prediction, Is.EqualTo(before));
        }
        private bool Advance(uint tick) => CombatActorPrediction.TryAdvance(ref prediction, new NetworkTick(tick), history, 77, 9);
        private void Add(uint tick, CommandButtons buttons)
        {
            history.AddCommandData(new CombatTickInput { Tick = new NetworkTick(tick), OriginTick = new NetworkTick(tick),
                SessionId = 77, Epoch = 9, ActorId = 10, Generation = 1, Sequence = 1, ObservedTick = 50,
                Move = new float2(1, 0), Aim = new float2(0, 1), Buttons = buttons });
        }
    }
}
