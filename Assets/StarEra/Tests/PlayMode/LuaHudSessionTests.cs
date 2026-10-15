using System;
using NUnit.Framework;
using StarEra.Lua;

namespace StarEra.Tests
{
    public class LuaHudSessionTests
    {
        public const string Script = @"
            function health(hp, maximum) return string.format('HP %d / %d', hp, maximum) end
            function state(action, defeated) if defeated then return api.DefeatHint end return action end";
        [Test] public void RealLuaUsesGeneratedCallbacksAndReadOnlyApiThenCachesUnchangedValues()
        {
            int baseline = LuaHudSession.ActiveSessions;
            using (var session = new LuaHudSession(Script))
            {
                Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline + 1));
                Assert.That(session.Health(73, 100), Is.EqualTo("HP 73 / 100"));
                Assert.That(session.State("Idle", false), Is.EqualTo("Idle"));
                Assert.That(session.Executions, Is.EqualTo(2));
                session.Health(73, 100); session.State("Idle", false);
                Assert.That(session.Executions, Is.EqualTo(2));
                Assert.That(session.State("Idle", true), Is.EqualTo(new HudPresentationApi().DefeatHint));
                Assert.That(session.Executions, Is.EqualTo(3));
            }
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
        }
        [Test] public void IndependentSessionsDoNotReuseEachOthersScriptStateOrCaches()
        {
            using var first = new LuaHudSession(Script);
            using var second = new LuaHudSession(Script.Replace("HP %d", "LIFE %d"));
            Assert.That(first.Health(20, 40), Is.EqualTo("HP 20 / 40"));
            Assert.That(second.Health(20, 40), Is.EqualTo("LIFE 20 / 40"));
            first.Dispose(); first.Dispose();
            Assert.Throws<ObjectDisposedException>(() => first.Health(20, 40));
            Assert.That(second.Health(21, 40), Is.EqualTo("LIFE 21 / 40"));
        }
        [Test] public void SyntaxMissingFunctionAndInitializationErrorsReleaseTheirNativeSession()
        {
            int baseline = LuaHudSession.ActiveSessions;
            Assert.Throws<ArgumentException>(() => new LuaHudSession(""));
            Assert.Throws<InvalidOperationException>(() => new LuaHudSession("bad lua {"));
            Assert.Throws<InvalidOperationException>(() => new LuaHudSession("function health() return 'ok' end"));
            Assert.Throws<InvalidOperationException>(() => new LuaHudSession("error('init failed')"));
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
        }
        [Test] public void RuntimeFailureAndUnboundedOutputInvalidateTheSessionAndReleaseItsNativeState()
        {
            int baseline = LuaHudSession.ActiveSessions;
            using var failing = new LuaHudSession(Script + "\nfunction health() error('bad label') end");
            var failure = Assert.Throws<InvalidOperationException>(() => failing.Health(1, 2));
            Assert.Throws<ObjectDisposedException>(() => failing.State("Idle", false));
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline), failure.ToString());
            using var longText = new LuaHudSession(Script + "\nfunction state() return string.rep('x', 513) end");
            Assert.Throws<InvalidOperationException>(() => longText.State("Idle", false));
            Assert.That(LuaHudSession.ActiveSessions, Is.EqualTo(baseline));
        }
    }
}
