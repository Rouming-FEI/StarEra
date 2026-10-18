using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Lua;
using StarEra.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class CombatHudLuaTests
    {
        [UnityTest] public IEnumerator ActualHudUsesLuaWithoutChangingSnapshotsAndRefreshesWhenFormatterChanges()
        {
            yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive);
            yield return null;
            var scene = SceneManager.GetSceneByName("GrayboxCombat");
            try
            {
                CombatSceneController source = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.GetComponent<CombatSceneController>() != null) source = root.GetComponent<CombatSceneController>();
                Assert.That(source, Is.Not.Null); source.AutomaticTicks = false;
                var hud = source.Hud; hud.enabled = false;
                var property = typeof(CombatHud).GetProperty("TextFormatter");
                Assert.That(property, Is.Not.Null, "HUD must consume the presentation interface.");
                using var first = new LuaHudSession(LuaHudSessionTests.Script.Replace("HP %d", "LIFE %d"));
                property.SetValue(hud, first);
                var actor = source.PlayerSnapshot; actor.Health = 73; actor.MaxHealth = 100;
                var before = actor;
                hud.ApplySnapshot(actor, source.Tick);
                Assert.That(hud.HealthText.text, Is.EqualTo("LIFE 73 / 100"));
                Assert.That(actor, Is.EqualTo(before));
                using var second = new LuaHudSession(LuaHudSessionTests.Script.Replace("return action end", "return 'ACTION:' .. action end"));
                property.SetValue(hud, second); hud.ApplySnapshot(actor, source.Tick);
                Assert.That(hud.StateText.text, Is.EqualTo("ACTION:" + actor.Action));
                property.SetValue(hud, null); hud.ApplySnapshot(actor, source.Tick);
                Assert.That(hud.HealthText.text, Is.EqualTo("HP 73 / 100"));
                actor.Health = 0; hud.ApplySnapshot(actor, source.Tick);
                Assert.That(hud.StateText.text, Is.EqualTo(new HudPresentationApi().DefeatHint));
            }
            finally { SceneManager.UnloadSceneAsync(scene); }
            yield return null; yield return null;
        }
    }
}
