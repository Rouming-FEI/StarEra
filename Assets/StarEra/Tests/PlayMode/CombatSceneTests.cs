using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Simulation;
using StarEra.Networking;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace StarEra.Tests
{
    public class CombatSceneTests
    {
        private GameObject root;
        private Scene loaded;

        [Test]
        public void OfflineStartupDoesNotCreateNetworkWorlds()
        {
            var defaultWorld = World.DefaultGameObjectInjectionWorld;
            Assert.That(defaultWorld, Is.Not.Null);
            Assert.That(defaultWorld.Flags, Is.EqualTo(WorldFlags.Game));
            foreach (var world in World.All)
            {
                Assert.That(world.Flags.HasFlag(WorldFlags.GameServer), Is.False, world.Name);
                Assert.That(world.Flags.HasFlag(WorldFlags.GameClient), Is.False, world.Name);
                Assert.That(world.Flags.HasFlag(WorldFlags.GameThinClient), Is.False, world.Name);
            }
        }

        [UnityTest]
        public IEnumerator OnlineEntryKeepsTheOfflineEncounterDisabled()
        {
            var original = World.DefaultGameObjectInjectionWorld;
            bool background = Application.runInBackground;
            var host = NetworkEntry.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }),
                _ => Assert.Fail("A normal online session must not automatically exit."));
            var networkWorld = host.Session.World;
            try
            {
                root = new GameObject("OnlineEncounterIsolation");
                var controller = root.AddComponent<CombatSceneController>();
                yield return null;
                Assert.That(NetworkEntry.IsOnline, Is.True);
                Assert.That(controller.enabled, Is.False);
                Assert.That(controller.ActorCount, Is.Zero);
                Assert.That(controller.Views.Count, Is.Zero);
                Assert.That(root.GetComponent<CombatInput>().enabled, Is.False);
                Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(original));
            }
            finally
            {
                host.Session.Dispose();
                Object.Destroy(host.gameObject);
                Application.runInBackground = background;
            }
            yield return null;
            Assert.That(NetworkEntry.IsOnline, Is.False);
            Assert.That(networkWorld.IsCreated, Is.False);
            Assert.That(World.DefaultGameObjectInjectionWorld, Is.SameAs(original));
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (root != null) Object.Destroy(root);
            if (loaded.IsValid() && loaded.isLoaded) yield return SceneManager.UnloadSceneAsync(loaded);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DotsFrameWaitsForLateUpdateBeforePublishing()
        {
            root = new GameObject("DotsFrameTest");
            root.SetActive(false);
            var controller = root.AddComponent<CombatSceneController>();
            controller.Backend = CombatBackend.Dots;
            root.SetActive(true);
            root.GetComponent<CombatInput>().RecordFrame(new float2(1, 0), new float2(1, 0), CommandButtons.None);
            controller.AdvanceFrame(1.0 / 30);
            Assert.That(controller.Tick, Is.EqualTo(0ul));
            Assert.That(controller.PlayerSnapshot.Position.x, Is.EqualTo(16));
            yield return null;
            yield return null;
            Assert.That(controller.Tick, Is.GreaterThanOrEqualTo(2ul));
            Assert.That(controller.PlayerSnapshot.Position.x, Is.GreaterThanOrEqualTo(16.19f));
        }

        [UnityTest]
        public IEnumerator ControllerCanOwnAndReleaseADotsWorld()
        {
            root = new GameObject("DotsControllerTest");
            root.SetActive(false);
            var controller = root.AddComponent<CombatSceneController>();
            controller.Backend = CombatBackend.Dots;
            controller.AutomaticTicks = false;
            root.SetActive(true);
            yield return null;
            Assert.That(controller.UsesDots, Is.True);
            Assert.That(controller.ActorCount, Is.EqualTo(10));
            controller.AdvanceOneTick(new CombatCommand { ActorId = controller.PlayerId, Tick = 1,
                Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(controller.PlayerSnapshot.Position.x, Is.EqualTo(16.1f).Within(0.001f));
            Object.Destroy(root);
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

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void FrameClockKeepsMovementEqualAcrossRenderRates(int framesPerSecond)
        {
            root = new GameObject("FrameClockTest");
            var controller = root.AddComponent<CombatSceneController>();
            controller.AutomaticTicks = false;
            var input = root.GetComponent<CombatInput>();
            for (int frame = 0; frame < framesPerSecond; frame++)
            {
                input.RecordFrame(new float2(1, 0), new float2(1, 0), CommandButtons.None);
                controller.AdvanceFrame(1.0 / framesPerSecond);
            }
            Assert.That(controller.Tick, Is.EqualTo(60ul));
            Assert.That(controller.PlayerSnapshot.Position.x, Is.EqualTo(22).Within(0.002f));
        }

        [Test]
        public void OneClickAtThirtyFpsCannotStartOrBufferASecondAttack()
        {
            root = new GameObject("OneClickTest");
            var controller = root.AddComponent<CombatSceneController>();
            controller.AutomaticTicks = false;
            var input = root.GetComponent<CombatInput>();
            for (int frame = 0; frame < 20; frame++)
            {
                input.RecordFrame(float2.zero, new float2(0, 1), frame == 0 ? CommandButtons.Attack : CommandButtons.None);
                controller.AdvanceFrame(1.0 / 30);
            }
            Assert.That(controller.Tick, Is.EqualTo(40ul));
            Assert.That(controller.PlayerSnapshot.ActionSequence, Is.EqualTo(1u));
            Assert.That(controller.PlayerSnapshot.Action, Is.EqualTo(ActionKind.Idle));
            Assert.That(controller.PlayerSnapshot.BufferedAttack, Is.False);
        }

        [Test]
        public void LongFrameHasABoundedCatchUpAndRecordsDiscardedTime()
        {
            root = new GameObject("CatchUpTest");
            var controller = root.AddComponent<CombatSceneController>();
            controller.AutomaticTicks = false;
            controller.AdvanceFrame(1);
            Assert.That(controller.Tick, Is.EqualTo(4ul));
            Assert.That(controller.DiscardedWallTime, Is.EqualTo(1 - 4.0 / 60).Within(0.000001));
        }

        [UnityTest]
        public IEnumerator GrayboxSceneBindsViewsCameraAndSurvivesDeathAndRespawn()
        {
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
            loaded = SceneManager.GetSceneByName("GrayboxCombat");
            CombatSceneController controller = null;
            foreach (var item in loaded.GetRootGameObjects())
                if (item.TryGetComponent(out CombatSceneController found)) controller = found;
            Assert.That(controller, Is.Not.Null);
            controller.AutomaticTicks = false;
            yield return null;
            var views = controller.Views;
            Assert.That(views.Count, Is.EqualTo(10));
            foreach (var view in views)
            {
                Assert.That(view.Body, Is.Not.Null);
                Assert.That(view.Body.sharedMaterial, Is.Not.Null);
                Assert.That(view.Weapon, Is.Not.Null);
            }
            Assert.That(controller.Orbit.Target, Is.Not.Null);
            Assert.That(controller.Orbit.Target.GetComponent<ActorView>().ActorId, Is.EqualTo(controller.PlayerId));
            Assert.That(controller.Hud, Is.Not.Null);
            foreach (var rect in controller.Hud.GetComponentsInChildren<RectTransform>())
                Assert.That(rect.rect.width > 0 && rect.rect.height > 0, Is.True, rect.name);
            bool died = false;
            for (int step = 0; step < 1200 && controller.PlayerSnapshot.Generation == 1; step++)
            {
                var buttons = controller.PlayerSnapshot.Health == 0 ? CommandButtons.Respawn : CommandButtons.None;
                controller.AdvanceOneTick(new CombatCommand { ActorId = controller.PlayerId,
                    Tick = controller.Tick + 1, Aim = new float2(0, 1), Buttons = buttons });
                if (controller.PlayerSnapshot.Health == 0) died = true;
            }
            yield return null;
            Assert.That(died, Is.True, "Enemies must be able to defeat the player.");
            Assert.That(controller.PlayerSnapshot.Generation, Is.EqualTo(2u));
            Assert.That(controller.PlayerSnapshot.Health, Is.EqualTo(100));
            Assert.That(controller.Orbit.Target.position.x, Is.EqualTo(16).Within(0.001f));
            Assert.That(controller.Views.Count, Is.EqualTo(10));
            yield return SceneManager.UnloadSceneAsync(loaded);
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
            loaded = SceneManager.GetSceneByName("GrayboxCombat");
            int controllers = 0;
            foreach (var item in loaded.GetRootGameObjects())
                if (item.TryGetComponent(out CombatSceneController found))
                {
                    controller = found;
                    controller.AutomaticTicks = false;
                    controllers++;
                }
            yield return null;
            Assert.That(controllers, Is.EqualTo(1));
            Assert.That(controller.PlayerSnapshot.Generation, Is.EqualTo(1u));
            Assert.That(controller.Views.Count, Is.EqualTo(10));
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
