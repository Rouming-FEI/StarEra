using System;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace StarEra.Editor
{
    // The code-owned content list is the source of truth; settings and bundles are build products.
    public static class StreamingContentBuild
    {
        public static void BuildAndExit()
        {
            try { Build(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        public static void Build()
        {
            const string prefab = "Assets/StarEra/Prefabs/Player.prefab";
            if (!File.Exists(prefab)) throw new FileNotFoundException("Streaming probe prefab missing.", prefab);
            var settings = AddressableAssetSettings.Create("Assets/StarEra/GeneratedAddressables", "StarEraContent", false, true);
            var builder = ScriptableObject.CreateInstance<BuildScriptPackedMode>();
            try
            {
                settings.OverridePlayerVersion = "starera-content-v1";
                settings.ContentStateBuildPath = "Library/StarEraAddressables";
                var group = settings.FindGroup("StarEra Local Content") ?? settings.CreateGroup(
                    "StarEra Local Content", true, false, false, null, typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
                var schema = group.GetSchema<BundledAssetGroupSchema>();
                schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
                schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
                schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
                var entry = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(prefab), group);
                entry.address = "starera/v1/probe/player";
                WorldChunkContent.Generate(settings, group);
                EditorUtility.SetDirty(settings);
                EditorUtility.SetDirty(group);
                AssetDatabase.SaveAssets();
                var result = builder.BuildData<AddressablesPlayerBuildResult>(new AddressablesDataBuilderInput(settings));
                if (result == null || !string.IsNullOrEmpty(result.Error))
                    throw new InvalidOperationException("Addressables content build failed: " + result?.Error);
                string runtime = Addressables.BuildPath + "/settings.json";
                if (!File.Exists(runtime)) throw new FileNotFoundException("Addressables runtime data missing.", runtime);
                Debug.Log($"[StarEra.Streaming] CONTENT built=True version=v1 address={entry.address} runtime={runtime}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(builder);
            }
        }
    }
}
