using System;
using System.Collections;
using System.Text.RegularExpressions;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Lua;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class LuaHudPresenterTests
    {
        [UnityTest] public IEnumerator OwnerDisableEnableAndSceneUnloadReleaseAndRecreateOnlyTheirOwnSession()
        {
            int baseline = LuaHudSession.ActiveSessions;
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive); yield return null;
            var scene = SceneManager.GetSceneByName("GrayboxCombat");
            try
            {
                var source = Find(scene); source.AutomaticTicks = false;
                var presenter = source.gameObject.AddComponent<LuaHudPresenter>(); presenter.Initialize(source.Hud);
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline + 1));
                Assert.That(source.Hud.TextFormatter, Is.SameAs(presenter));
                Assert.That(presenter.Health(17, 100), Is.EqualTo("HP 17 / 100"));
                presenter.enabled = false;
                Assert.That(source.Hud.TextFormatter, Is.Null);
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
                presenter.enabled = true;
                Assert.That(source.Hud.TextFormatter, Is.SameAs(presenter));
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline + 1));
                source.Hud.enabled = false;
                var actor = source.PlayerSnapshot; actor.Health = 17;
                source.Hud.ApplySnapshot(actor, source.Tick);
                Assert.That(source.Hud.HealthText.text, Is.EqualTo("HP 17 / 100"), "Network path calls ApplySnapshot even when HUD Update is disabled.");
            }
            finally { SceneManager.UnloadSceneAsync(scene); }
            yield return null; yield return null;
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
        }
        [UnityTest] public IEnumerator BadInitializationAndCallbackCannotLeaveADeadFormatterAttached()
        {
            int baseline = LuaHudSession.ActiveSessions;
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive); yield return null;
            var scene = SceneManager.GetSceneByName("GrayboxCombat");
            try
            {
                var source = Find(scene); source.AutomaticTicks = false; source.Hud.enabled = false;
                var presenter = source.gameObject.AddComponent<LuaHudPresenter>();
                Assert.Throws<InvalidOperationException>(() => presenter.Initialize(source.Hud, "error('init failed')"));
                Assert.That(source.Hud.TextFormatter, Is.Null);
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
                presenter.Initialize(source.Hud, LuaHudSessionTests.Script + "\nfunction health() error('bad label') end");
                LogAssert.Expect(LogType.Error, new Regex("\\[StarEra.Lua\\] HUD disabled:"));
                var actor = source.PlayerSnapshot; actor.Health = 17; actor.MaxHealth = 100;
                source.Hud.ApplySnapshot(actor, source.Tick);
                Assert.That(source.Hud.HealthText.text, Is.EqualTo("HP 17 / 100"));
                Assert.That(source.Hud.TextFormatter, Is.Null);
                Assert.That(presenter.Failure, Is.Not.Empty);
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
            }
            finally { SceneManager.UnloadSceneAsync(scene); }
            yield return null; yield return null;
        }
        private static CombatSceneController Find(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponent<CombatSceneController>() != null) return root.GetComponent<CombatSceneController>();
            throw new InvalidOperationException("Combat owner missing.");
        }
    }
}
