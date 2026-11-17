using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StarEra.Client
{
    public sealed class CombatInput : MonoBehaviour
    {
        private float2 movement, aim = new float2(0, 1);
        private CommandButtons pending;
        public float Yaw { get; private set; }
        public float Pitch { get; private set; } = 15;

        public void ReadFrame()
        {
            if (!Application.isFocused) { Clear(); return; }
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null) { Clear(); return; }
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                bool capture = Cursor.lockState != CursorLockMode.Locked;
                Cursor.lockState = capture ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !capture;
                Clear();
            }
            if (Cursor.lockState != CursorLockMode.Locked) { Clear(); return; }
            if (mouse != null)
            {
                var look = mouse.delta.ReadValue();
                Yaw += look.x * 0.15f;
                Pitch = Mathf.Clamp(Pitch - look.y * 0.15f, -20, 60);
            }
            float horizontal = (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0);
            float vertical = (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0);
            var rotation = Quaternion.Euler(0, Yaw, 0);
            var forward = rotation * Vector3.forward;
            var direction = forward * vertical + rotation * Vector3.right * horizontal;
            CommandButtons buttons = CommandButtons.None;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) buttons |= CommandButtons.Attack;
            if (keyboard.spaceKey.wasPressedThisFrame) buttons |= CommandButtons.Dodge;
            if (keyboard.qKey.wasPressedThisFrame) buttons |= CommandButtons.Dash;
            if (keyboard.eKey.wasPressedThisFrame) buttons |= CommandButtons.Slash;
            if (keyboard.rKey.wasPressedThisFrame) buttons |= CommandButtons.Respawn;
            RecordFrame(new float2(direction.x, direction.z), new float2(forward.x, forward.z), buttons);
        }

        public void RecordFrame(float2 move, float2 direction, CommandButtons buttons)
        {
            movement = move;
            aim = direction;
            pending |= buttons;
        }

        public CombatCommand ConsumeForTick(int actorId, ulong tick)
        {
            var command = new CombatCommand { ActorId = actorId, Tick = tick, Move = movement,
                Aim = aim, Buttons = pending };
            pending = CommandButtons.None;
            return command;
        }

        public void Clear() { movement = float2.zero; pending = CommandButtons.None; }
        private void OnApplicationFocus(bool focused) { if (!focused) Clear(); }
        private void OnDisable() => Clear();
    }
}
