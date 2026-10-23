using System;
using NUnit.Framework;
using StarEra.Lua;
using StarEra.Networking;
namespace StarEra.Tests
{
    public class StartupPreflightTests
    {
        [Test] public void RealLuaPreflightReleasesBothConsumersBeforeNetworkCreation()
        {
            string script = UnityEngine.Resources.Load<UnityEngine.TextAsset>("Lua/hud.lua").text;
            int hud = LuaHudSession.ActiveSessions, gameplay = LuaGameplaySession.ActiveSessions;
            var host = NetworkEntry.Current;
            StartupUpdateService.Preflight(script);
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(hud));
            Assert.That(LuaGameplaySession.ActiveSessions, Is.EqualTo(gameplay));
            Assert.That(NetworkEntry.Current, Is.SameAs(host));
        }
        [Test] public void InvalidLuaDoesNotLeakOrStartNetwork()
        {
            int hud = LuaHudSession.ActiveSessions, gameplay = LuaGameplaySession.ActiveSessions;
            var host = NetworkEntry.Current;
            Assert.Throws<InvalidOperationException>(() => StartupUpdateService.Preflight("this is invalid Lua"));
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(hud));
            Assert.That(LuaGameplaySession.ActiveSessions, Is.EqualTo(gameplay));
            Assert.That(NetworkEntry.Current, Is.SameAs(host));
        }
    }
}
