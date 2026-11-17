using StarEra.Simulation;
using UnityEngine;

namespace StarEra.Client
{
    public sealed class ActorView : MonoBehaviour
    {
        public Renderer Body;
        public Transform Weapon;
        public int ActorId { get; private set; }
        private MaterialPropertyBlock properties;
        private Color baseColor;
        private float flashUntil;
        private bool colorInitialized;
        private StarEra.Lua.ISkillPresentation skillFormatter;
        private StarEra.Lua.SkillCue skillCue = StarEra.Lua.SkillCue.Default;
        private ActionKind cueAction;
        private uint cueGeneration;
        private bool hasCue;
        public StarEra.Lua.ISkillPresentation SkillFormatter
        {
            get => skillFormatter;
            set { if (ReferenceEquals(value, skillFormatter)) return; skillFormatter = value; hasCue = false; }
        }

        private void Awake() => InitializeProperties();
        private void InitializeProperties()
        {
            if (properties == null) properties = new MaterialPropertyBlock();
            if (colorInitialized || Body == null) return;
            baseColor = Body != null && Body.sharedMaterial != null
                ? Body.sharedMaterial.GetColor("_BaseColor") : Color.white;
            colorInitialized = true;
        }
        public void Bind(int id)
        {
            InitializeProperties();
            ActorId = id;
            hasCue = false;
            flashUntil = 0;
            properties.Clear();
            if (Body != null) Body.SetPropertyBlock(properties);
        }
        public void Receive(CombatEvent value)
        {
            if (value.Kind == CombatEventKind.Hit && value.Target == ActorId) flashUntil = Time.unscaledTime + 0.15f;
        }
        public void Apply(ActorState actor, ulong tick, float alpha)
        {
            ApplyPose(actor, alpha);
            ApplyFeedback(actor, tick);
        }
        public void ApplyPose(ActorState actor, float alpha)
        {
            var position = Unity.Mathematics.math.lerp(actor.PreviousPosition, actor.Position, alpha);
            transform.position = new Vector3(position.x, 1, position.y);
            transform.rotation = Quaternion.LookRotation(new Vector3(actor.Forward.x, 0, actor.Forward.y), Vector3.up);
        }
        public void ApplyFeedback(ActorState actor, ulong tick)
        {
            InitializeProperties();
            if (!hasCue || cueAction != actor.Action || cueGeneration != actor.Generation)
            {
                skillCue = skillFormatter == null ? StarEra.Lua.SkillCue.Default : skillFormatter.Skill(actor.Action.ToString());
                cueAction = actor.Action; cueGeneration = actor.Generation; hasCue = true;
            }
            if (Body != null)
            {
                if (Body.transform != transform)
                    Body.transform.localRotation = actor.Action == ActionKind.Dead ? Quaternion.Euler(0, 0, 80) : Quaternion.identity;
                Color color = actor.Action == ActionKind.Dead ? Color.gray : Time.unscaledTime < flashUntil ? Color.white : baseColor;
                if (actor.Action == ActionKind.Dodge) color = Color.cyan;
                if (skillCue.Tint && actor.Action != ActionKind.Dead && Time.unscaledTime >= flashUntil)
                    color = new Color(skillCue.Red, skillCue.Green, skillCue.Blue);
                properties.SetColor("_BaseColor", color);
                Body.SetPropertyBlock(properties);
            }
            if (Weapon != null && Weapon != transform)
            {
                var definition = CombatRules.GetDefinition(actor.Action);
                float duration = definition.Windup + definition.Active + definition.Recovery;
                float phase = duration > 0 && tick >= actor.ActionStart ? Mathf.Clamp01((tick - actor.ActionStart) / duration) : 0;
                float swing = definition.Damage > 0 ? Mathf.Sin(phase * Mathf.PI) * skillCue.Swing : 0;
                Weapon.localRotation = Quaternion.Euler(0, -swing, 20);
            }
        }
    }
}
