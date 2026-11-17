using System;
using System.IO;
using CSObjectWrapEditor;
using StarEra.XluaProbe;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ProbeBuild
{
    private static void Guard(Action work)
    {
        try { work(); EditorApplication.Exit(0); }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(2); }
    }
    public static void EditorSmoke() => Guard(() =>
    {
        string folder = Path.GetFullPath("Evidence/scripts");
        var report = LuaBridgeProbe.Execute(folder, "v1:HP 73");
        File.WriteAllText("Evidence/editor-result.json", JsonUtility.ToJson(report, true));
        Debug.Log("[StarEra.XluaProbe] RESULT " + JsonUtility.ToJson(report));
    });
    public static void Generate() => Guard(() =>
    {
        GeneratorConfig.common_path = Path.GetFullPath("Assets/XLua/Src/Gen/");
        Generator.GenAll();
        AssetDatabase.SaveAssets();
        Debug.Log("[StarEra.XluaProbe] GENERATED");
    });
    public static void Build() => Guard(() =>
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, "Assets/Probe.unity");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetIl2CppCompilerConfiguration(NamedBuildTarget.Standalone, Il2CppCompilerConfiguration.Release);
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Standalone, Il2CppCodeGeneration.OptimizeSpeed);
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Standalone, ManagedStrippingLevel.High);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Probe.unity" }, target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Player, locationPathName = "Output/XluaProbe.exe"
        });
        var summary = report.summary;
        if (summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Probe build failed.");
        File.WriteAllText("Evidence/build-result.json", JsonUtility.ToJson(new BuildEvidence
        {
            guid = summary.guid.ToString(), result = summary.result.ToString(),
            errors = summary.totalErrors, warnings = summary.totalWarnings,
            backend = "IL2CPP", stripping = "High", unity = Application.unityVersion
        }, true));
    });
    [Serializable] private sealed class BuildEvidence
    { public string guid, result, backend, stripping, unity; public int errors, warnings; }
}
