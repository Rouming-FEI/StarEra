using StarEra.Simulation;
using Unity.Mathematics;
using UnityEngine;

namespace StarEra.Networking
{
    public sealed partial class NetworkSessionHost
    {
        private bool smoothingProved;

        private void CaptureSmokeSmoothing(SessionStatus status)
        {
            if (status.ActiveConnections != 1) return;
            using var query = Session.World.EntityManager.CreateEntityQuery(typeof(RemoteSmoothingStatus));
            if (query.IsEmptyIgnoreFilter) return;
            var history = query.GetSingleton<RemoteSmoothingStatus>();
            if (history.Histories < 2 || history.MaxSamples < 4 || history.MaxSamples > 64
                || history.CatmullFrames == 0 || history.RenderTick == 0) return;
            if (smokeInput == null) smokeInput = new NetworkCombatClient(Session);
            if (!smokeInput.Read(smokeActors)) return;
            int players = 0, enemies = 0, local = 0;
            foreach (var actor in smokeActors)
            {
                if (actor.IsLocal)
                {
                    if (actor.Presentation.IsValid) throw new System.InvalidOperationException("Local actor used remote smoothing.");
                    local++;
                    continue;
                }
                if (!actor.Presentation.IsValid) continue;
                if (!math.all(math.isfinite(actor.Presentation.Position))
                    || !math.all(math.isfinite(actor.Presentation.Forward)))
                    throw new System.InvalidOperationException("Remote presentation pose is not finite.");
                if (actor.State.Kind == ActorKind.Player) players++; else enemies++;
            }
            if (local != 1 || players < 1 || enemies < 1) return;
            smoothingProved = true;
            Debug.Log($"[StarEra.Network] SMOOTHING passed=True remotePlayers={players} enemies={enemies} samples={history.MaxSamples} catmull={history.CatmullFrames} linear={history.LinearFrames} held={history.HeldFrames} extrapolated={history.ExtrapolatedFrames} discontinuities={history.Discontinuities} rejected={history.RejectedHistories} tick={history.RenderTick} session={status.SessionId} epoch={status.ConnectionEpoch}");
        }
    }
}
