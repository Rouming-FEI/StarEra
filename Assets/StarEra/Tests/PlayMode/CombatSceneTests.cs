using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class CombatSceneTests
    {
        private GameObject root;
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (root != null) Object.Destroy(root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ControllerCreatesTheEncounterAndAdvancesItsRules()
        {
            root = new GameObject("ControllerTest");
            var controller = root.AddComponent<CombatSceneController>();
            controller.AutomaticTicks = false;
            yield return null;
            Assert.That(controller.ActorCount, Is.EqualTo(10));
            Assert.That(controller.PlayerSnapshot.Health, Is.EqualTo(100));
            controller.AdvanceOneTick(new CombatCommand { ActorId = controller.PlayerId, Tick = 1,
                Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(controller.Tick, Is.EqualTo(1ul));
            Assert.That(controller.PlayerSnapshot.Position.x, Is.EqualTo(16.1f).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator InputButtonsAreConsumedOnceWhileMovementIsRetained()
        {
            root = new GameObject("InputTest");
            var input = root.AddComponent<CombatInput>();
            input.RecordFrame(new float2(1, 0), new float2(0, 1), CommandButtons.Attack);
            var first = input.ConsumeForTick(1, 1);
            var second = input.ConsumeForTick(1, 2);
            Assert.That(first.Buttons, Is.EqualTo(CommandButtons.Attack));
            Assert.That(second.Buttons, Is.EqualTo(CommandButtons.None));
            Assert.That(second.Move, Is.EqualTo(new float2(1, 0)));
            Assert.That(second.Tick, Is.EqualTo(2ul));
            yield return null;
        }
    }
}
