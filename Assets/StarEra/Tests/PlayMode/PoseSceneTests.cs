using System.Collections;
using System.Linq;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class PoseSceneTests
    {
        private Scene scene;

        private CombatSceneController CreateEncounter(CombatBackend backend, PoseMode poses)
        {
            scene = SceneManager.CreateScene("PoseIntegration");
            var root = new GameObject("CombatOwner");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var template = GameObject.CreatePrimitive(PrimitiveType.Cube);
            template.transform.SetParent(root.transform);
            var prefab = template.AddComponent<ActorView>();
            prefab.Body = template.GetComponent<Renderer>();
            var controller = root.AddComponent<CombatSceneController>();
            controller.Backend = backend;
            controller.Poses = poses;
            controller.AutomaticTicks = false;
            controller.PlayerPrefab = controller.EnemyPrefab = controller.ElitePrefab = prefab;
            root.SetActive(true);
            return controller;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }

        private static void QueueFrame(CombatSceneController controller)
        {
            controller.GetComponent<CombatInput>().RecordFrame(new float2(1, 0), new float2(1, 0), CommandButtons.None);
            controller.AutomaticTicks = true;
            controller.AdvanceFrame(1.0 / 30);
            controller.AutomaticTicks = false;
        }

        private static void CheckRoots(CombatSceneController controller)
        {
            Assert.That(controller.Views.Count, Is.EqualTo(10));
            foreach (var view in controller.Views)
            {
                Assert.That(view.transform.parent, Is.Null);
                Assert.That(view.gameObject.scene, Is.EqualTo(controller.gameObject.scene));
            }
        }

        [UnityTest] public IEnumerator ReferenceMainFrame() => CheckFrame(CombatBackend.Reference, PoseMode.MainThread);
        [UnityTest] public IEnumerator ReferenceJobFrame() => CheckFrame(CombatBackend.Reference, PoseMode.Jobs);
        [UnityTest] public IEnumerator DotsJobFrame() => CheckFrame(CombatBackend.Dots, PoseMode.Jobs);

        private IEnumerator CheckFrame(CombatBackend backend, PoseMode poses)
        {
            var controller = CreateEncounter(backend, poses);
            yield return null;
            CheckRoots(controller);
            QueueFrame(controller);
            Assert.That(controller.Tick, Is.EqualTo(backend == CombatBackend.Dots ? 0ul : 2ul));
            yield return null;
            yield return null;
            Assert.That(controller.Tick, Is.EqualTo(2ul));
            Assert.That(controller.PlayerSnapshot.Position.x, Is.EqualTo(16.2f).Within(0.0001f));
            var player = controller.Views.Single(view => view.ActorId == controller.PlayerId);
            Assert.That(player.transform.position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(Quaternion.Angle(player.transform.rotation, Quaternion.Euler(0, 90, 0)), Is.LessThan(0.01f));
            Assert.That(controller.PoseBurstActive, Is.EqualTo(poses == PoseMode.Jobs));
        }

        [UnityTest] public IEnumerator ReferenceMainOwnership() => CheckOwnership(CombatBackend.Reference, PoseMode.MainThread);
        [UnityTest] public IEnumerator ReferenceJobOwnership() => CheckOwnership(CombatBackend.Reference, PoseMode.Jobs);
        [UnityTest] public IEnumerator DotsJobOwnership() => CheckOwnership(CombatBackend.Dots, PoseMode.Jobs);

        private IEnumerator CheckOwnership(CombatBackend backend, PoseMode poses)
        {
            var controller = CreateEncounter(backend, poses);
            yield return null;
            CheckRoots(controller);
            var owned = controller.Views.ToArray();
            controller.enabled = false;
            foreach (var view in owned) Assert.That(view.gameObject.activeInHierarchy, Is.True, "Disabling only the component must preserve frozen visuals.");
            owned[0].gameObject.SetActive(false);
            controller.gameObject.SetActive(false);
            foreach (var view in owned) Assert.That(view.gameObject.activeInHierarchy, Is.False, "Inactive owners must hide their independent roots.");
            controller.gameObject.SetActive(true);
            Assert.That(owned[0].gameObject.activeSelf, Is.False, "Owner activation must preserve an individually hidden actor.");
            for (int index = 1; index < owned.Length; index++) Assert.That(owned[index].gameObject.activeSelf, Is.True);
            controller.enabled = true;
            owned[0].gameObject.SetActive(true);
            QueueFrame(controller);
            Object.Destroy(controller.gameObject);
            yield return null;
            yield return null;
            Assert.That(controller == null, Is.True);
            foreach (var view in owned) Assert.That(view == null, Is.True, "The controller must reclaim independent roots.");
            yield return SceneManager.UnloadSceneAsync(scene);

            controller = CreateEncounter(backend, poses);
            yield return null;
            owned = controller.Views.ToArray();
            QueueFrame(controller);
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.That(controller == null, Is.True);
            foreach (var view in owned) Assert.That(view == null, Is.True, "Scene unload must complete pending work and reclaim roots.");
        }
    }
}
