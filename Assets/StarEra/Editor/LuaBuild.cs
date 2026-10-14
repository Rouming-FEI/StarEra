using System;
using System.Collections.Generic;
using System.IO;
using CSObjectWrapEditor;
using StarEra.Lua;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using XLua;

namespace StarEra.Editor
{
    public static class LuaBuild
    {
        public const string Root = "Assets/StarEra/GeneratedLua/";
        private const string Native = Root + "Plugins/x86_64/xlua.dll";
        [LuaCallCSharp] public static List<Type> Export => new List<Type> { typeof(HudPresentationApi) };
        [CSharpCallLua] public static List<Type> Callbacks => new List<Type> { typeof(HealthLabel), typeof(StateLabel) };
        public static void Generate()
        {
            try
            {
                if (!File.Exists(Root + "dependency-source.json")) throw new FileNotFoundException("Run Tools/Lua/Prepare-Lua.ps1 first.");
                ConfigurePlugin();
                GeneratorConfig.common_path = Path.GetFullPath(Root + "Src/Gen/");
                Generator.GenAll(); AssetDatabase.SaveAssets();
                Debug.Log("[StarEra.Lua] GENERATED");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(2); }
        }
        private static void ConfigurePlugin()
        {
            var importer = AssetImporter.GetAtPath(Native) as PluginImporter;
            if (importer == null || !importer.isNativePlugin) throw new InvalidOperationException("Pinned xLua native plugin missing.");
            importer.SetCompatibleWithAnyPlatform(false);
            importer.SetCompatibleWithEditor(true);
            importer.SetEditorData("CPU", "x86_64"); importer.SetEditorData("OS", "Windows");
            importer.SetCompatibleWithPlatform(BuildTarget.StandaloneWindows64, true);
            importer.SetPlatformData(BuildTarget.StandaloneWindows64, "CPU", "x86_64");
            importer.SaveAndReimport();
        }
        internal static void InstallBuildFilter()
        {
            var importer = AssetImporter.GetAtPath(Native) as PluginImporter;
            if (importer != null) importer.SetIncludeInBuildDelegate(_ =>
                EditorUserBuildSettings.standaloneBuildSubtarget != StandaloneBuildSubtarget.Server);
        }
    }
    internal sealed class LuaPluginBuildFilter : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;
        public void OnPreprocessBuild(BuildReport report) => LuaBuild.InstallBuildFilter();
    }
}
