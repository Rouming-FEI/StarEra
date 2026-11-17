using System;
using System.Runtime.CompilerServices;
using XLua;
namespace StarEra.Lua
{
    public sealed class LuaHudSession : IHudText, IDisposable
    {
        private LuaEnv env;
        private HealthLabel healthLabel;
        private StateLabel stateLabel;
        private bool hasHealth, hasState, disposed;
        private int lastHealth, lastMaximum;
        private string lastAction, healthText, stateText;
        private bool lastDefeated;
        public static int ActiveSessions { get; private set; }
        public int Executions { get; private set; }
        public LuaHudSession(string script)
        {
            if (string.IsNullOrWhiteSpace(script) || script.Length > 65536) throw new ArgumentException("Invalid HUD script.", nameof(script));
            env = new LuaEnv(); ActiveSessions++;
            try { Initialize(script); }
            catch (Exception error)
            { Dispose(); throw new InvalidOperationException("Lua HUD initialization failed.", error); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Initialize(string script)
        {
            if (!DelegateBridge.Gen_Flag) throw new InvalidOperationException("Run LuaBuild.Generate before using Lua HUD.");
            env.Global.Set("api", new HudPresentationApi());
            env.DoString(script, "hud");
            healthLabel = env.Global.Get<HealthLabel>("health");
            stateLabel = env.Global.Get<StateLabel>("state");
            if (healthLabel == null || stateLabel == null) throw new InvalidOperationException("HUD script requires health and state functions.");
        }
        public string Health(int health, int maximum)
        {
            CheckAlive();
            if (hasHealth && health == lastHealth && maximum == lastMaximum) return healthText;
            try
            {
                string text = CallHealth(health, maximum); Validate(text);
                healthText = text; lastHealth = health; lastMaximum = maximum; hasHealth = true; return text;
            }
            catch (Exception error) { Dispose(); throw new InvalidOperationException("Lua HUD health failed.", error); }
        }
        public string State(string action, bool defeated)
        {
            CheckAlive();
            if (action == null || action.Length > 128) throw new ArgumentException("Invalid action label.", nameof(action));
            if (hasState && action == lastAction && defeated == lastDefeated) return stateText;
            try
            {
                string text = CallState(action, defeated); Validate(text);
                stateText = text; lastAction = action; lastDefeated = defeated; hasState = true; return text;
            }
            catch (Exception error) { Dispose(); throw new InvalidOperationException("Lua HUD state failed.", error); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private string CallHealth(int health, int maximum) { Executions++; return healthLabel(health, maximum); }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private string CallState(string action, bool defeated) { Executions++; return stateLabel(action, defeated); }
        private static void Validate(string text)
        { if (text == null || text.Length > 512) throw new InvalidOperationException("HUD result must contain at most 512 characters."); }
        private void CheckAlive() { if (disposed) throw new ObjectDisposedException(nameof(LuaHudSession)); }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            // These delegates never leave the session. Explicitly unregister their native references,
            // including when a thrown callback still remains on the managed exception stack.
            (healthLabel?.Target as LuaBase)?.Dispose();
            (stateLabel?.Target as LuaBase)?.Dispose();
            healthLabel = null; stateLabel = null;
            if (env == null) return;
            env.Dispose(); env = null; ActiveSessions--;
        }
    }
}
