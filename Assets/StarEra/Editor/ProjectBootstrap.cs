using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace StarEra.Editor
{
    public static class ProjectBootstrap
    {
        private static AddAndRemoveRequest request;
        private static double deadline;

        public static void ImportAndSave()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            AssetDatabase.SaveAssets();
            Debug.Log($"[StarEra.Setup] Imported and saved with Unity {Application.unityVersion}");
            EditorApplication.Exit(0);
        }

        public static void InstallDependencies()
        {
            deadline = EditorApplication.timeSinceStartup + 600;
            request = UnityEditor.PackageManager.Client.AddAndRemove(new[]
            {
                "com.unity.mathematics@1.3.3",
                "com.unity.test-framework@1.6.0"
            });
            EditorApplication.update += Poll;
        }

        public static void InstallDotsDependencies()
        {
            deadline = EditorApplication.timeSinceStartup + 600;
            request = UnityEditor.PackageManager.Client.AddAndRemove(new[]
            {
                "com.unity.entities@1.4.4", "com.unity.burst@1.8.28", "com.unity.collections@2.6.4"
            });
            EditorApplication.update += Poll;
        }

        public static void InstallNetworkingDependencies()
        {
            deadline = EditorApplication.timeSinceStartup + 600;
            request = UnityEditor.PackageManager.Client.AddAndRemove(new[]
            {
                "com.unity.netcode@1.14.3", "com.unity.transport@2.6.0"
            });
            EditorApplication.update += Poll;
        }

        public static void InstallStreamingDependencies()
        {
            deadline = EditorApplication.timeSinceStartup + 600;
            request = UnityEditor.PackageManager.Client.AddAndRemove(new[] { "com.unity.addressables@2.10.3" });
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            if (!request.IsCompleted)
            {
                if (EditorApplication.timeSinceStartup <= deadline) return;
                EditorApplication.update -= Poll;
                Debug.LogError("[StarEra.Setup] Package resolution timed out.");
                EditorApplication.Exit(2);
                return;
            }
            EditorApplication.update -= Poll;
            if (request.Status != StatusCode.Success)
            {
                Debug.LogError($"[StarEra.Setup] Package resolution failed: {request.Error.message}");
                EditorApplication.Exit(1);
                return;
            }
            Debug.Log("[StarEra.Setup] Resolved " + string.Join(", ", request.Result
                .Where(package => package.name is "com.unity.mathematics" or "com.unity.test-framework"
                    or "com.unity.entities" or "com.unity.burst" or "com.unity.collections"
                    or "com.unity.netcode" or "com.unity.transport" or "com.unity.addressables"
                    or "com.unity.scriptablebuildpipeline")
                .Select(package => $"{package.name}@{package.version}")));
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(0);
        }
    }
}
