using NUnit.Framework;
using StarEra.Lua;
namespace StarEra.Tests
{
    public class LuaGameplaySessionTests
    {
        private const string Script = "function quest(s,c) return 'stage='..s end function skill(a,l) return '0,1,1,80' end";
        [Test] public void ScriptControlsQuestTextAndSkillCue()
        {
            using var session = new LuaGameplaySession(Script);
            Assert.That(session.Quest(3, 1), Is.EqualTo("stage=3"));
            var cue = session.Skill("Dodge");
            Assert.That(cue.Tint, Is.True); Assert.That(cue.Red, Is.Zero); Assert.That(cue.Swing, Is.EqualTo(80));
        }
        [Test] public void RepeatedSnapshotAndActionDoNotReenterLua()
        {
            using var session = new LuaGameplaySession(Script);
            for (int i = 0; i < 10; i++) { session.Quest(3, 1); session.Skill("Dodge"); }
            Assert.That(session.Executions, Is.EqualTo(2));
        }
        [Test] public void InvalidCueDisposesCallbackAndEnvironment()
        {
            using var session = new LuaGameplaySession("function skill(a,l) return 'nan,2,0,999' end");
            Assert.Throws<System.InvalidOperationException>(() => session.Skill("Dodge"));
            Assert.That(LuaGameplaySession.ActiveSessions, Is.Zero);
        }
        [Test] public void HudOnlyLegacyScriptKeepsPresentationFallback()
        {
            using var session = new LuaGameplaySession("function health(h,m) return 'hp' end");
            Assert.That(session.Skill("Slash").Tint, Is.False);
            Assert.That(session.Quest(2, 1), Is.Not.Empty);
        }
    }
}
