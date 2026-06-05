using UnityEngine;

namespace StarEra.Client
{
    [DefaultExecutionOrder(100)]
    public sealed class OrbitCamera : MonoBehaviour
    {
        public Transform Target;
        public CombatInput Input;
        public float Distance = 6;
        private void LateUpdate()
        {
            if (Target == null || Input == null) return;
            var rotation = Quaternion.Euler(Input.Pitch, Input.Yaw, 0);
            var centre = Target.position + Vector3.up * 1.5f;
            transform.SetPositionAndRotation(centre + rotation * new Vector3(0, 0, -Distance), rotation);
        }
    }
}
