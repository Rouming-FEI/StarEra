using TMPro;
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
        private void LateUpdate()
        {
            if (Controller == null) return;
            var actor = Controller.PlayerSnapshot;
            if (HealthFill != null) HealthFill.rectTransform.anchorMax = new Vector2(
                actor.MaxHealth > 0 ? (float)actor.Health / actor.MaxHealth : 0, 1);
            if (HealthText != null) HealthText.SetText("HP {0} / {1}", actor.Health, actor.MaxHealth);
            if (SkillsText != null) SkillsText.SetText("SPACE Dodge {0:1}s     Q Dash {1:1}s     E Slash {2:1}s",
                Remaining(actor.NextDodge), Remaining(actor.NextDash), Remaining(actor.NextSlash));
            if (StateText != null && (!hasState || actor.Action != lastAction))
            {
                StateText.text = actor.Health <= 0 ? "DEFEATED - R to respawn after 3s" : actor.Action.ToString();
                lastAction = actor.Action;
                hasState = true;
            }
        }
        private float Remaining(ulong ready) => ready > Controller.Tick ? (ready - Controller.Tick) / 60f : 0;
    }
}
