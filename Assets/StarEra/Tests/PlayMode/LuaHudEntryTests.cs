using System;
using System.Collections;
using NUnit.Framework;
using StarEra.Client;
using StarEra.Lua;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace StarEra.Tests
{
    public class LuaHudEntryTests
    {
        [Test] public void NormalClientsInstallButServerAndExistingExperimentsKeepTheirOwnEntry()
        {
            Assert.That(LuaHudEntry.ShouldInstall(new[] { "--connect", "127.0.0.1" }), Is.True);
            Assert.That(LuaHudEntry.ShouldInstall(Array.Empty<string>()), Is.True);
            foreach (string flag in new[] { "--server", "--benchmark", "--smoke", "--streaming-smoke", "--world-streaming-smoke" })
                Assert.That(LuaHudEntry.ShouldInstall(new[] { flag }), Is.False, flag);
        }
        [UnityTest] public IEnumerator ActualSceneInstallsBeforeStartAndCleansUpAfterUnload()
        {
            int baseline = LuaHudSession.ActiveSessions;
            LuaHudPresenter presenter = null;
            void Loaded(Scene scene, LoadSceneMode mode)
            { if (scene.name == "GrayboxCombat") presenter = LuaHudEntry.InstallForScene(scene); }
            SceneManager.sceneLoaded += Loaded;
            Scene scene = default;
            try
            {
                yield return SceneManager.LoadSceneAsync("GrayboxCombat", LoadSceneMode.Additive); yield return null;
                scene = SceneManager.GetSceneByName("GrayboxCombat");
                Assert.That(presenter, Is.Not.Null);
                var source = presenter.GetComponent<CombatSceneController>(); source.AutomaticTicks = false;
                Assert.That(source.Hud.TextFormatter, Is.SameAs(presenter));
                source.Hud.ApplySnapshot(source.PlayerSnapshot, source.Tick);
                Assert.That(source.Hud.HealthText.text, Does.StartWith("HP "));
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline + 1));
                Assert.Throws<InvalidOperationException>(() => LuaHudEntry.InstallForScene(scene));
            }
            finally { SceneManager.sceneLoaded -= Loaded; if (scene.IsValid()) SceneManager.UnloadSceneAsync(scene); }
            yield return null; yield return null;
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
        }
    }
}
