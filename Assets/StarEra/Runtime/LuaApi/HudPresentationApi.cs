namespace StarEra.Lua
{
    public interface IHudText
    {
        string Health(int health, int maximum);
        string State(string action, bool defeated);
    }
    public delegate string HealthLabel(int health, int maximum);
    public delegate string StateLabel(string action, bool defeated);
    // Values only: no authority, network, scene objects or callbacks cross this boundary.
    public sealed class HudPresentationApi
    {
        public string DefeatHint => "DEFEATED - R to respawn after 3s";
    }
}
