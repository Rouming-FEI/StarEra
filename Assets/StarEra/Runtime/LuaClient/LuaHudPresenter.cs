using System;
using StarEra.Client;
using UnityEngine;
namespace StarEra.Lua
{
    public sealed class LuaHudPresenter : MonoBehaviour, IHudText
    {
        private CombatHud hud;
        private string script;
        private LuaHudSession session;
        public string Failure { get; private set; }
        public void Initialize(CombatHud hud, string script = null)
        {
            if (this.hud != null || session != null) throw new InvalidOperationException("Lua HUD owner is already initialized.");
            if (hud == null || hud.gameObject.scene != gameObject.scene) throw new ArgumentException("HUD must share its owner's scene.", nameof(hud));
            if (!isActiveAndEnabled || hud.TextFormatter != null) throw new InvalidOperationException("Lua HUD requires an enabled owner and an available formatter slot.");
            if (script == null)
            {
                var asset = Resources.Load<TextAsset>("Lua/hud.lua");
                if (asset == null) throw new InvalidOperationException("Built-in HUD Lua script is missing.");
                script = asset.text;
            }
            var created = new LuaHudSession(script);
            this.hud = hud; this.script = script; session = created;
            hud.TextFormatter = this;
        }
        public string Health(int health, int maximum)
        {
            try { if (session != null) return session.Health(health, maximum); }
            catch (Exception error) { Fail(error); }
            return $"HP {health} / {maximum}";
        }
        public string State(string action, bool defeated)
        {
            try { if (session != null) return session.State(action, defeated); }
            catch (Exception error) { Fail(error); }
            return defeated ? new HudPresentationApi().DefeatHint : action;
        }
        private void Fail(Exception error)
        {
            Failure = error.ToString(); Close();
            Debug.LogError("[StarEra.Lua] HUD disabled: script callback failed; see presenter.Failure.");
        }
        private void Close()
        {
            if (hud != null && ReferenceEquals(hud.TextFormatter, this)) hud.TextFormatter = null;
            session?.Dispose(); session = null;
        }
        private void OnEnable()
        {
            if (hud == null || session != null || Failure != null) return;
            try
            {
                if (hud.TextFormatter != null) throw new InvalidOperationException("HUD formatter slot is occupied.");
                session = new LuaHudSession(script); hud.TextFormatter = this;
            }
            catch (Exception error) { Fail(error); }
        }
        private void OnDisable() => Close();
        private void OnDestroy() => Close();
    }
}
