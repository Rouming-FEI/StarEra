using TMPro;
using StarEra.Lua;
using UnityEngine;

namespace StarEra.Client
{
    public sealed class CombatHud : MonoBehaviour
    {
        public CombatSceneController Controller;
        public UnityEngine.UI.Image HealthFill;
        public TextMeshProUGUI HealthText;
        public TextMeshProUGUI SkillsText;
        public TextMeshProUGUI StateText;
        private Simulation.ActionKind lastAction;
        private bool hasState;
        private bool lastDefeated;
        private IHudText textFormatter;
        public IHudText TextFormatter
        {
            get => textFormatter;
            set { textFormatter = value; hasState = false; }
        }
        private void LateUpdate()
        {
            if (Controller == null) return;
            ApplySnapshot(Controller.PlayerSnapshot, Controller.Tick);
        }
        public void ApplySnapshot(Simulation.ActorState actor, ulong tick)
        {
            if (HealthFill != null) HealthFill.rectTransform.anchorMax = new Vector2(
                actor.MaxHealth > 0 ? (float)actor.Health / actor.MaxHealth : 0, 1);
            if (HealthText != null)
            {
                if (textFormatter != null) HealthText.text = textFormatter.Health(actor.Health, actor.MaxHealth);
                else HealthText.SetText("HP {0} / {1}", actor.Health, actor.MaxHealth);
            }
            if (SkillsText != null) SkillsText.SetText("SPACE Dodge {0:1}s     Q Dash {1:1}s     E Slash {2:1}s",
                Remaining(actor.NextDodge, tick), Remaining(actor.NextDash, tick), Remaining(actor.NextSlash, tick));
            bool defeated = actor.Health <= 0;
            if (StateText != null && (!hasState || actor.Action != lastAction || defeated != lastDefeated))
            {
                StateText.text = textFormatter != null ? textFormatter.State(actor.Action.ToString(), defeated)
                    : defeated ? "DEFEATED - R to respawn after 3s" : actor.Action.ToString();
                lastAction = actor.Action;
                lastDefeated = defeated;
                hasState = true;
            }
        }
        private static float Remaining(ulong ready, ulong tick) => ready > tick ? (ready - tick) / 60f : 0;
    }
}
