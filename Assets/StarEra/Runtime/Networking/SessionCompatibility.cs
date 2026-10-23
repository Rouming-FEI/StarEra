using System;
namespace StarEra.Networking
{
    public sealed class SessionCompatibility
    {
        public int Presentation { get; }
        public int Script { get; }
        public int MinimumScript { get; }
        public string Resources { get; }
        public static SessionCompatibility ControlledBuiltin => new SessionCompatibility(1, 0, new string('0', 64));
        public SessionCompatibility(int presentation, int script, string resources, int minimumScript = 0)
        {
            if (presentation < 1 || script < 0 || minimumScript < 0 || resources == null || resources.Length != 64)
                throw new ArgumentException("Invalid release compatibility metadata.");
            foreach (char c in resources)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) throw new ArgumentException("Content identity requires lowercase SHA-256.");
            Presentation = presentation; Script = script; Resources = resources; MinimumScript = minimumScript;
        }
        public bool Accepts(SessionCompatibility client) => client != null && client.Presentation == Presentation
            && client.Resources == Resources && client.Script >= MinimumScript;
    }
}
