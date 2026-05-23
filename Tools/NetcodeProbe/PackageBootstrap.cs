using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace StarEra.NetcodeProbe
{
    // Copied into the isolated probe's Assets/Editor directory, never the game.
    public static class PackageBootstrap
    {
        private static AddAndRemoveRequest request;
        private static double deadline;

        public static void Install()
        {
            deadline = EditorApplication.timeSinceStartup + 600;
            request = Client.AddAndRemove(new[]
            {
                "com.unity.netcode@1.14.3",
                "com.unity.test-framework@1.6.0"
            });
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            if (!request.IsCompleted)
            {
                if (EditorApplication.timeSinceStartup <= deadline)
                    return;
                EditorApplication.update -= Poll;
                Debug.LogError("[NetcodeProbe] Package installation timed out.");
                EditorApplication.Exit(2);
                return;
            }

            EditorApplication.update -= Poll;
            if (request.Status != StatusCode.Success)
            {
                Debug.LogError($"[NetcodeProbe] Package installation failed: {request.Error.message}");
                EditorApplication.Exit(1);
                return;
            }

            Debug.Log("[NetcodeProbe] Resolved " + string.Join(", ",
                request.Result.Select(package => $"{package.name}@{package.version}")));
            EditorApplication.Exit(0);
        }
    }
}
