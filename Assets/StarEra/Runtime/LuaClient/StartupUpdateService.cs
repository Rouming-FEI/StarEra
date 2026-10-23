using System;
using StarEra.Updates;
namespace StarEra.Lua
{
    public sealed class StartupUpdateService : IDisposable
    {
        public UpdateTransaction Store { get; }
        private readonly string builtin;
        public StartupUpdateService(string root, StartupTrust trust, string builtin)
        {
            trust.Validate(); this.builtin = builtin;
            Store = new UpdateTransaction(root, path => LocalUpdatePackage.ReadStartup(path, trust), Preflight,
                deferConfirmation: true, builtinResources: trust.resources);
        }
        public UpdateSelection Select() => Store.Select(builtin);
        public void Dispose() => Store.Dispose();
        public static void Preflight(string script)
        {
            int before = LuaHudSession.ActiveSessions;
            using (var probe = new LuaHudSession(script))
            { probe.Health(73, 100); probe.State("Idle", false); probe.State("Dead", true); }
            using (var probe = new LuaGameplaySession(script)) { probe.Quest(7, 1); probe.Skill("Dodge"); }
            if (LuaHudSession.ActiveSessions != before) throw new InvalidOperationException("Lua startup probe leaked a session.");
        }
    }
}
