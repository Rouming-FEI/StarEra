using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class DotsSceneLifecycleTests
    {
        private GameObject root;
        private Material material;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (root != null) Object.Destroy(root);
            if (material != null) Object.Destroy(material);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DisablingAQueuedHitStillDeliversItsViewFeedback()
            => VerifyQueuedHit(true, 1);

        [UnityTest]
        public IEnumerator ThirtyFpsFrameRetainsEarlierHitFeedbackWithoutReplayingIt()
            => VerifyQueuedHit(false, 2);

        private IEnumerator VerifyQueuedHit(bool disable, int ticksPerFrame)
        {
            root = new GameObject("DotsDisableTest");
            root.SetActive(false);
            var template = GameObject.CreatePrimitive(PrimitiveType.Cube);
            template.transform.SetParent(root.transform);
            material = new Material(Shader.Find("HDRP/Lit"));
            material.SetColor("_BaseColor", Color.blue);
            var prefab = template.AddComponent<ActorView>();
            prefab.Body = template.GetComponent<Renderer>();
            prefab.Body.sharedMaterial = material;
            var controller = root.AddComponent<CombatSceneController>();
            controller.Backend = CombatBackend.Dots;
            controller.AutomaticTicks = false;
            controller.PlayerPrefab = prefab;
            root.SetActive(true);
            yield return null;
            var reference = new CombatWorld();
            foreach (var actor in controller.Actors) reference.SpawnActor(actor.Kind, actor.Position);
            bool queuedHit = false;
            for (ulong tick = 1; tick <= 1200; tick++)
            {
                var command = new CombatCommand { ActorId = controller.PlayerId, Tick = tick, Aim = new float2(0, 1) };
                reference.Step(command);
                foreach (var value in reference.Events)
                    queuedHit |= value.Kind == CombatEventKind.Hit && value.Target == controller.PlayerId;
                if (queuedHit)
                {
                    controller.AutomaticTicks = true;
                    root.GetComponent<CombatInput>().RecordFrame(float2.zero, command.Aim, CommandButtons.None);
                    controller.AdvanceFrame(ticksPerFrame / 60.0);
                    break;
                }
                controller.AdvanceOneTick(command);
            }
            Assert.That(queuedHit, Is.True, "The encounter must produce a queued player hit.");
            Assert.That(controller.PlayerSnapshot.Health, Is.EqualTo(100));
            controller.AutomaticTicks = false;
            ulong previous = controller.Tick;
            if (disable)
            {
                root.SetActive(false);
                Assert.That(controller.PlayerSnapshot.Health, Is.LessThan(100), "Disable must finish the queued tick.");
                root.SetActive(true);
            }
            yield return null;
            yield return null;
            Assert.That(controller.Tick, Is.EqualTo(previous + (ulong)ticksPerFrame));
            Assert.That(controller.PlayerSnapshot.Health, Is.LessThan(100));
            var player = System.Array.Find(root.GetComponentsInChildren<ActorView>(), view => view.ActorId == controller.PlayerId);
            var properties = new MaterialPropertyBlock();
            player.Body.GetPropertyBlock(properties);
            Assert.That(properties.GetColor("_BaseColor"), Is.EqualTo(Color.white), "The completed hit must flash the player view.");
            yield return new WaitForSecondsRealtime(0.2f);
            yield return null;
            player.Body.GetPropertyBlock(properties);
            Assert.That(properties.GetColor("_BaseColor"), Is.EqualTo(Color.blue), "Later frames must not replay the same hit.");
        }
    }
}
