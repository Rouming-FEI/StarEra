using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarEra.Editor
{
    public static class WindowsBuild
    {
        [Serializable]
        private sealed class Evidence
        {
            public string result, backend, target, unity, quality, duration;
            public string buildGuid, cppConfiguration, codeGeneration, subtarget;
            public string[] scenes;
            public int errors, warnings;
            public ulong bytes;
            public bool development, frameTimingStats;
        }

        public static void Build() => BuildPlayer(true);
        public static void BuildRelease() => BuildPlayer(false);
        public static void BuildServerRelease() => BuildPlayer(false, true);

        public static void PrepareServerScene()
        {
            const string path = "Assets/StarEra/Scenes/DedicatedServer.unity";
            var scene = File.Exists(path) ? EditorSceneManager.OpenScene(path, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (scene.rootCount != 0) throw new InvalidOperationException("Dedicated Server scene must be empty.");
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException("Cannot save Dedicated Server scene.");
            AssetDatabase.SaveAssets();
            Debug.Log("[StarEra.Build] Dedicated Server scene verified: " + path);
        }

        private static void BuildPlayer(bool development, bool server = false)
        {
            try
            {
                LuaBuild.ValidateForBuild();
                StarEra.Client.StartupBuildIdentity.Load().Validate();
                string scene = server ? "Assets/StarEra/Scenes/DedicatedServer.unity" : "Assets/StarEra/Scenes/GrayboxCombat.unity";
                if (!File.Exists(scene)) throw new FileNotFoundException("Build scene missing; run its preparation entry first.", scene);
                if (server && EditorSceneManager.OpenScene(scene, OpenSceneMode.Single).rootCount != 0)
                    throw new InvalidOperationException("Dedicated Server scene must be empty.");
                string[] scenes = server ? new[] { scene } : new[] { "Assets/StarEra/Scenes/Startup.unity", scene };
                foreach (string entry in scenes) if (!File.Exists(entry)) throw new FileNotFoundException("Build scene missing.", entry);
                var namedTarget = server ? NamedBuildTarget.Server : NamedBuildTarget.Standalone;
                PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetIl2CppCompilerConfiguration(namedTarget, Il2CppCompilerConfiguration.Release);
                PlayerSettings.SetIl2CppCodeGeneration(namedTarget, Il2CppCodeGeneration.OptimizeSpeed);
                PlayerSettings.defaultScreenWidth = 1920;
                PlayerSettings.defaultScreenHeight = 1080;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.productName = "StarEra";
                PlayerSettings.enableFrameTimingStats = true;
                string folder = server ? "Builds/WindowsServerRelease" : development ? "Builds/Windows" : "Builds/WindowsRelease";
                Directory.CreateDirectory(folder);
                var preloadedAssets = PlayerSettings.GetPreloadedAssets();
                BuildReport report;
                try
                {
                    report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                    {
                        scenes = scenes,
                        locationPathName = folder + "/StarEra.exe",
                        target = BuildTarget.StandaloneWindows64,
                        subtarget = (int)(server ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player),
                        options = development ? BuildOptions.Development : BuildOptions.None
                    });
                }
                finally
                {
                    // Package callbacks temporarily preload generated assets and then delete them.
                    PlayerSettings.SetPreloadedAssets(preloadedAssets);
                    // Addressables leaves its generated linker input until the next Editor startup.
                    // Remove only that owned file and an empty generated directory before source verification.
                    const string generatedLink = "Assets/Addressables_Temp/link.xml";
                    if (File.Exists(generatedLink) && !AssetDatabase.DeleteAsset(generatedLink))
                        throw new IOException("Cannot clean the generated Addressables linker input.");
                    const string generatedFolder = "Assets/Addressables_Temp";
                    if (Directory.Exists(generatedFolder) && Directory.GetFileSystemEntries(generatedFolder).Length == 0
                        && !AssetDatabase.DeleteAsset(generatedFolder))
                        throw new IOException("Cannot clean the empty Addressables temporary directory.");
                    AssetDatabase.SaveAssets();
                }
                var summary = report.summary;
                if (!server && summary.result == BuildResult.Succeeded)
                {
                    using var content = StarEra.Updates.ContentSnapshot.Open(folder + "/StarEra_Data/StreamingAssets/aa");
                    if (content.Identity != StarEra.Client.StartupBuildIdentity.Load().resources)
                        throw new InvalidOperationException("Packaged Addressables content differs from trusted identity.");
                }
                string licenses = Path.Combine(folder, "ThirdPartyLicenses");
                Directory.CreateDirectory(licenses);
                File.Copy(LuaBuild.Root + "LICENSE.TXT", Path.Combine(licenses, "xLua.txt"), true);
                var evidence = new Evidence
                {
                    result = summary.result.ToString(), errors = summary.totalErrors,
                    warnings = summary.totalWarnings, bytes = summary.totalSize,
                    target = summary.platform.ToString(), unity = Application.unityVersion,
                    backend = PlayerSettings.GetScriptingBackend(namedTarget).ToString(),
                    subtarget = summary.GetSubtarget<StandaloneBuildSubtarget>().ToString(), scenes = scenes,
                    quality = server ? "Dedicated Server" : "Balanced (selected at runtime)", duration = summary.totalTime.ToString(),
                    development = development, frameTimingStats = PlayerSettings.enableFrameTimingStats,
                    buildGuid = summary.guid.ToString(),
                    cppConfiguration = PlayerSettings.GetIl2CppCompilerConfiguration(namedTarget).ToString(),
                    codeGeneration = PlayerSettings.GetIl2CppCodeGeneration(namedTarget).ToString()
                };
                string json = JsonUtility.ToJson(evidence, true);
                File.WriteAllText(folder + "/build-summary.json", json);
                Debug.Log("[StarEra.Build] " + json);
                EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
