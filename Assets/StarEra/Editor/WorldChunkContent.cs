using System.IO;
using StarEra.Client.Streaming;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace StarEra.Editor
{
    public static class WorldChunkContent
    {
        public static void Generate(AddressableAssetSettings settings, AddressableAssetGroup chunks)
        {
            const string folder = "Assets/StarEra/GeneratedAddressables/WorldChunks";
            const string materialPath = "Assets/StarEra/Materials/Ground.mat";
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/StarEra/GeneratedAddressables", "WorldChunks");
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null) throw new FileNotFoundException("World surface material missing.", materialPath);
            var shared = settings.FindGroup("StarEra World Shared") ?? settings.CreateGroup("StarEra World Shared",
                false, false, false, null, typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
            var schema = shared.GetSchema<BundledAssetGroupSchema>();
            schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
            schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
            settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(materialPath), shared).address = "starera/v1/world/surface";
            var plan = new WorldChunkPlan();
            for (int index = 0; index < WorldChunkPlan.Count; index++)
            {
                var root = new GameObject("Chunk_" + index);
                try
                {
                    var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    ground.name = "Surface"; ground.transform.SetParent(root.transform, false);
                    ground.transform.localPosition = new Vector3(64, -0.1f, 64);
                    ground.transform.localScale = new Vector3(128, 0.2f, 128);
                    ground.GetComponent<Renderer>().sharedMaterial = material;
                    var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    marker.name = "Landmark"; marker.transform.SetParent(root.transform, false);
                    marker.transform.localPosition = new Vector3(64, 2, 64);
                    marker.transform.localScale = new Vector3(2, 4, 2);
                    marker.GetComponent<Renderer>().sharedMaterial = material;
                    Object.DestroyImmediate(marker.GetComponent<Collider>());
                    string path = folder + "/chunk-" + index + ".prefab";
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null) throw new IOException("Cannot generate " + path);
                    settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(path), chunks).address = plan.Address(index);
                }
                finally { Object.DestroyImmediate(root); }
            }
            EditorUtility.SetDirty(shared);
        }
    }
}
