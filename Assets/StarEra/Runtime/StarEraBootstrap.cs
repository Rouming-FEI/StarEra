using Unity.NetCode;
using StarEra.Networking;

namespace StarEra
{
    [UnityEngine.Scripting.Preserve]
    public sealed class StarEraBootstrap : ClientServerBootstrap
    {
        public override bool Initialize(string defaultWorldName)
        {
            AutoConnectPort = 0;
            try
            {
#if UNITY_SERVER
                const bool dedicatedServer = true;
#else
                const bool dedicatedServer = false;
#endif
                var options = NetworkLaunchOptions.Parse(System.Environment.GetCommandLineArgs(), dedicatedServer);
                if (options.Role != NetworkRole.Offline)
                {
                    NetworkEntry.Start(options, StarEra.Client.GameExit.Request);
                    return true;
                }
            }
            catch (System.Exception error)
            {
                UnityEngine.Debug.LogException(error);
                if (UnityEngine.Application.isEditor) throw;
                StarEra.Client.GameExit.Request(2);
                return true;
            }
            UnityEngine.Debug.Log("[StarEra.Bootstrap] Using offline Game World initialization.");
            return false;
        }
    }
}
