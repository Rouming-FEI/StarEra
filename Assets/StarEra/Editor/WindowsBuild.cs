using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace StarEra.Editor
{
    public static class WindowsBuild
    {
        [Serializable]
        private sealed class Evidence
        {
            public string result, backend, target, unity, quality, duration;
            public string buildGuid, cppConfiguration, codeGeneration;
            public int errors, warnings;
            public ulong bytes;
            public bool development, frameTimingStats;
        }

        public static void Build() => BuildPlayer(true);
        public static void BuildRelease() => BuildPlayer(false);

        private static void BuildPlayer(bool development)
        {
            try
            {
                const string scene = "Assets/StarEra/Scenes/GrayboxCombat.unity";
                if (!File.Exists(scene)) throw new FileNotFoundException("Graybox scene missing", scene);
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone, Il2CppCompilerConfiguration.Release);
                PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Standalone, Il2CppCodeGeneration.OptimizeSpeed);
                PlayerSettings.defaultScreenWidth = 1920;
                PlayerSettings.defaultScreenHeight = 1080;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.productName = "StarEra";
                PlayerSettings.enableFrameTimingStats = true;
                string folder = development ? "Builds/Windows" : "Builds/WindowsRelease";
                Directory.CreateDirectory(folder);
                var preloadedAssets = PlayerSettings.GetPreloadedAssets();
                BuildReport report;
                try
                {
                    report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                    {
                        scenes = new[] { scene },
                        locationPathName = folder + "/StarEra.exe",
                        target = BuildTarget.StandaloneWindows64,
                        options = development ? BuildOptions.Development : BuildOptions.None
                    });
                }
                finally
                {
                    // Package callbacks temporarily preload generated assets and then delete them.
                    PlayerSettings.SetPreloadedAssets(preloadedAssets);
                    AssetDatabase.SaveAssets();
                }
                var summary = report.summary;
                var evidence = new Evidence
                {
                    result = summary.result.ToString(), errors = summary.totalErrors,
                    warnings = summary.totalWarnings, bytes = summary.totalSize,
                    target = summary.platform.ToString(), unity = Application.unityVersion,
                    backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone).ToString(),
                    quality = "Balanced (selected at runtime)", duration = summary.totalTime.ToString(),
                    development = development, frameTimingStats = PlayerSettings.enableFrameTimingStats,
                    buildGuid = summary.guid.ToString(),
                    cppConfiguration = PlayerSettings.GetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone).ToString(),
                    codeGeneration = PlayerSettings.GetIl2CppCodeGeneration(NamedBuildTarget.Standalone).ToString()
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
