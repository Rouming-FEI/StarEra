namespace StarEra.Lua
{
    public readonly struct SkillCue
    {
        public readonly float Red, Green, Blue, Swing;
        public readonly bool Tint;
        public SkillCue(float red, float green, float blue, float swing, bool tint = true)
        { Red = red; Green = green; Blue = blue; Swing = swing; Tint = tint; }
        public static SkillCue Default => new SkillCue(1, 1, 1, 120, false);
    }
    public interface ISkillPresentation { SkillCue Skill(string action); }
}
