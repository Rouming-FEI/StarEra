using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class DotsSceneReloadTests
    {
        private Scene scene;

        private CombatSceneController CreateEncounter()
        {
            scene = SceneManager.CreateScene("DotsReloadTest");
            var root = new GameObject("Combat");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var controller = root.AddComponent<CombatSceneController>();
            controller.Backend = CombatBackend.Dots;
            controller.AutomaticTicks = false;
            root.SetActive(true);
            return controller;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }

        [UnityTest]
        public IEnumerator SceneUnloadAndRecreationOwnSeparateDotsWorlds()
        {
            var first = CreateEncounter();
            yield return null;
            first.AdvanceOneTick(new CombatCommand { ActorId = first.PlayerId, Tick = 1, Move = new float2(1, 0) });
            Assert.That(first.PlayerSnapshot.Position.x, Is.GreaterThan(16));
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.That(first == null, Is.True, "Scene unload must destroy its controller.");

            var second = CreateEncounter();
            yield return null;
            Assert.That(second.UsesDots, Is.True);
            Assert.That(second.ActorCount, Is.EqualTo(10));
            Assert.That(second.Tick, Is.EqualTo(0ul));
            Assert.That(second.PlayerSnapshot.Position, Is.EqualTo(new float2(16)));
            Assert.That(second.PlayerSnapshot.Generation, Is.EqualTo(1u));
            Assert.That(second.PlayerSnapshot.Health, Is.EqualTo(100));
            second.AdvanceOneTick(new CombatCommand { ActorId = second.PlayerId, Tick = 1, Buttons = CommandButtons.Attack });
            Assert.That(second.PlayerSnapshot.Action, Is.EqualTo(ActionKind.Attack1));
        }
    }
}
