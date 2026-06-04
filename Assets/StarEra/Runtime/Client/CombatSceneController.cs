using StarEra.Simulation;
using UnityEngine;
using Unity.Mathematics;
using System.Collections.Generic;

namespace StarEra.Client
{
    [RequireComponent(typeof(CombatInput))]
    public sealed class CombatSceneController : MonoBehaviour
    {
        private CombatWorld world;
        private CombatInput input;
        private double accumulator;
        public bool AutomaticTicks { get; set; } = true;
        public double DiscardedWallTime { get; private set; }
        public int ActorCount => world.Actors.Count;
        public int PlayerId { get; private set; }
        public ulong Tick => world.Tick;
        public ActorState PlayerSnapshot => world.GetActor(PlayerId);
        public IReadOnlyList<ActorState> Actors => world.Actors;
        public IReadOnlyList<CombatEvent> Events => world.Events;

        private void Awake()
        {
            input = GetComponent<CombatInput>();
            world = new CombatWorld();
            PlayerId = world.SpawnActor(ActorKind.Player, new float2(16));
            foreach (var position in new[] { new float2(24,20), new float2(28,20), new float2(24,24),
                new float2(28,24), new float2(32,20), new float2(32,24), new float2(36,20), new float2(36,24) })
                world.SpawnActor(ActorKind.Enemy, position);
            world.SpawnActor(ActorKind.Elite, new float2(44,32));
            int quality = System.Array.IndexOf(QualitySettings.names, "Balanced");
            if (quality >= 0) QualitySettings.SetQualityLevel(quality, true);
            if (!Application.isBatchMode)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void Update()
        {
            if (!AutomaticTicks) return;
            input.ReadFrame();
            accumulator += Time.deltaTime;
            const double step = 1.0 / 60;
            if (accumulator > 4 * step)
            {
                DiscardedWallTime += accumulator - 4 * step;
                accumulator = 4 * step;
            }
            while (accumulator >= step)
            {
                AdvanceOneTick(input.ConsumeForTick(PlayerId, world.Tick + 1));
                accumulator -= step;
            }
        }

        public void AdvanceOneTick(CombatCommand command) => world.Step(command);
        private void OnDisable() { if (input != null) input.Clear(); }
    }
}
