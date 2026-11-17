using System;
using StarEra.Updates;
using UnityEngine;
namespace StarEra.Client
{
    public static class StartupBuildIdentity
    {
        public static StartupTrust Load()
        {
            var asset = Resources.Load<TextAsset>("StarEraStartupTrust.json");
            if (asset == null) throw new InvalidOperationException("Prepare trusted startup configuration before building.");
            var result = JsonUtility.FromJson<StartupTrust>(asset.text);
            if (result == null) throw new FormatException("Startup trust is empty.");
            result.Validate(); return result;
        }
    }
}
