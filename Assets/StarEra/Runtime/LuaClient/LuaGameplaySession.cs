using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using XLua;
namespace StarEra.Lua
{
    public sealed class LuaGameplaySession : IDisposable, ISkillPresentation
    {
        public static int ActiveSessions { get; private set; }
        public int Executions { get; private set; }
        private LuaEnv env;
        private HealthLabel quest;
        private StateLabel skill;
        private readonly Dictionary<string, SkillCue> cues = new Dictionary<string, SkillCue>(StringComparer.Ordinal);
        private int lastStage = -1, lastCycle;
        private string lastQuest;
        private bool disposed;
        public LuaGameplaySession(string script)
        {
            if (string.IsNullOrWhiteSpace(script) || script.Length > 65536) throw new ArgumentException("Invalid presentation script.");
            env = new LuaEnv(); ActiveSessions++;
            try { Initialize(script); }
            catch { Dispose(); throw; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private void Initialize(string script)
        {
            env.Global.Set("api", new HudPresentationApi()); env.DoString(script, "gameplay");
            quest = env.Global.Get<HealthLabel>("quest"); skill = env.Global.Get<StateLabel>("skill");
        }
        public string Quest(int stage, int cycle)
        {
            Alive();
            if (stage < 0 || stage > 7 || cycle < 0) throw new ArgumentOutOfRangeException();
            if (lastQuest != null && stage == lastStage && cycle == lastCycle) return lastQuest;
            try
            {
                string text = quest == null ? "TRAINING: move, attack, dodge, dash, slash, then respawn" : CallQuest(stage, cycle);
                if (text == null || text.Length > 512) throw new InvalidOperationException("Quest text exceeds bounds.");
                lastStage = stage; lastCycle = cycle; return lastQuest = text;
            }
            catch (Exception error) { Dispose(); throw new InvalidOperationException("Lua quest presentation failed.", error); }
        }
        public SkillCue Skill(string action)
        {
            Alive();
            if (action == null || action.Length > 128) throw new ArgumentException("Invalid skill action.");
            if (cues.TryGetValue(action, out var cue)) return cue;
            try
            {
                if (cues.Count >= 32) throw new InvalidOperationException("Too many presentation actions.");
                string text = skill == null ? "default" : CallSkill(action);
                cue = Parse(text); cues.Add(action, cue); return cue;
            }
            catch (Exception error) { Dispose(); throw new InvalidOperationException("Lua skill presentation failed.", error); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private string CallQuest(int stage, int cycle) { Executions++; return quest(stage, cycle); }
        [MethodImpl(MethodImplOptions.NoInlining)] private string CallSkill(string action) { Executions++; return skill(action, false); }
        private static SkillCue Parse(string text)
        {
            if (text == "default") return SkillCue.Default;
            if (text == null || text.Length > 96) throw new FormatException("Invalid skill cue.");
            var fields = text.Split(','); var values = new float[4];
            if (fields.Length != 4) throw new FormatException("Skill cue requires RGB and swing.");
            for (int i = 0; i < 4; i++)
                if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                    || float.IsNaN(values[i]) || float.IsInfinity(values[i]) || values[i] < 0 || values[i] > (i == 3 ? 180 : 1))
                    throw new FormatException("Skill cue outside presentation bounds.");
            return new SkillCue(values[0], values[1], values[2], values[3]);
        }
        private void Alive() { if (disposed) throw new ObjectDisposedException(nameof(LuaGameplaySession)); }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            (quest?.Target as LuaBase)?.Dispose(); (skill?.Target as LuaBase)?.Dispose(); quest = null; skill = null;
            env?.Dispose(); env = null; ActiveSessions--; cues.Clear();
        }
    }
}
