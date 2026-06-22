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
            public int errors, warnings;
            public ulong bytes;
        }

        public static void Build()
        {
            try
            {
                const string scene = "Assets/StarEra/Scenes/GrayboxCombat.unity";
                if (!File.Exists(scene)) throw new FileNotFoundException("Graybox scene missing", scene);
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
                PlayerSettings.defaultScreenWidth = 1920;
                PlayerSettings.defaultScreenHeight = 1080;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.productName = "StarEra";
                Directory.CreateDirectory("Builds/Windows");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    locationPathName = "Builds/Windows/StarEra.exe",
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development
                });
                var summary = report.summary;
                var evidence = new Evidence
                {
                    result = summary.result.ToString(), errors = summary.totalErrors,
                    warnings = summary.totalWarnings, bytes = summary.totalSize,
                    target = summary.platform.ToString(), unity = Application.unityVersion,
                    backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone).ToString(),
                    quality = "Balanced (selected at runtime)", duration = summary.totalTime.ToString()
                };
                string json = JsonUtility.ToJson(evidence, true);
                File.WriteAllText("Builds/Windows/build-summary.json", json);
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
