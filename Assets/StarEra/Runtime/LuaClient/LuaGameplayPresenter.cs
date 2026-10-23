using System;
using System.Collections.Generic;
using StarEra.Client;
using StarEra.Simulation;
using TMPro;
using UnityEngine;
namespace StarEra.Lua
{
    [DefaultExecutionOrder(100)]
    public sealed class LuaGameplayPresenter : MonoBehaviour, ISkillPresentation
    {
        private CombatSceneController source;
        private NetworkCombatController network;
        private LuaGameplaySession session;
        private string script;
        private TextMeshProUGUI hint;
        private bool observed, moved;
        private Unity.Mathematics.float2 origin;
        private ActionKind previousAction;
        private uint generation;
        public string Failure { get; private set; }
        public void Initialize(CombatSceneController owner, string text)
        {
            if (source != null || owner == null) throw new InvalidOperationException("Presentation owner is invalid.");
            source = owner; script = text; network = owner.GetComponent<NetworkCombatController>();
            session = new LuaGameplaySession(script);
            if (owner.Hud != null && owner.Hud.SkillsText != null)
            {
                hint = Instantiate(owner.Hud.SkillsText, owner.Hud.SkillsText.transform.parent);
                hint.name = "Lua Training Hint"; hint.fontSize = 18; hint.raycastTarget = false;
                hint.rectTransform.anchoredPosition += new Vector2(0, 32);
            }
        }
        private IReadOnlyList<ActorView> Views => network == null ? source.Views : network.Views;
        private void LateUpdate()
        {
            if (source == null || network != null && !network.HasPlayer) return;
            var actor = network == null ? source.PlayerSnapshot : network.PlayerSnapshot;
            var views = Views;
            if (views != null) foreach (var view in views) if (view != null) view.SkillFormatter = this;
            int signal = 7;
            if (!observed) { observed = true; origin = actor.Position; generation = actor.Generation; previousAction = actor.Action; }
            if (!moved && Unity.Mathematics.math.distance(origin, actor.Position) >= 2) { moved = true; signal = 0; }
            if (generation != actor.Generation) { signal = 6; generation = actor.Generation; }
            else if (actor.Action != previousAction)
            {
                if (actor.Action >= ActionKind.Attack1 && actor.Action <= ActionKind.Attack3) signal = 1;
                else if (actor.Action == ActionKind.Dodge) signal = 2;
                else if (actor.Action == ActionKind.Dash) signal = 3;
                else if (actor.Action == ActionKind.Slash) signal = 4;
                else if (actor.Action == ActionKind.Dead) signal = 5;
            }
            previousAction = actor.Action;
            try
            {
                string label = session == null ? "TRAINING: follow the combat controls" : session.Quest(signal, (int)Math.Min(actor.Generation, int.MaxValue));
                if (hint != null && hint.text != label) hint.text = label;
            }
            catch (Exception error) { Fail(error); }
        }
        public SkillCue Skill(string action)
        {
            try { return session == null ? SkillCue.Default : session.Skill(action); }
            catch (Exception error) { Fail(error); return SkillCue.Default; }
        }
        private void Fail(Exception error)
        {
            Failure = error.ToString(); Release();
            Debug.LogError("[StarEra.Lua] Gameplay presentation disabled; see presenter.Failure.");
        }
        private void Release()
        {
            session?.Dispose(); session = null;
            if (source == null) return;
            var views = Views;
            if (views != null) foreach (var view in views)
                if (view != null && ReferenceEquals(view.SkillFormatter, this)) view.SkillFormatter = null;
        }
        private void OnDisable() => Release();
        private void OnEnable() { if (source != null && session == null && Failure == null) session = new LuaGameplaySession(script); }
        private void OnDestroy() { Release(); if (hint != null) Destroy(hint.gameObject); }
    }
}
