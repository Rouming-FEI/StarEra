using Unity.NetCode;

namespace StarEra
{
    [UnityEngine.Scripting.Preserve]
    public sealed class StarEraBootstrap : ClientServerBootstrap
    {
        public override bool Initialize(string defaultWorldName)
        {
            // Network Worlds are created by explicit online entry points.
            // Preserve Entities' normal Game World initialization for offline scenes.
            AutoConnectPort = 0;
            UnityEngine.Debug.Log("[StarEra.Bootstrap] Using offline Game World initialization.");
            return false;
        }
    }
}
