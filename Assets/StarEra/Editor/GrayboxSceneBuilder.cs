using System;
using System.IO;
using TMPro;
using StarEra.Client;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.UI;

namespace StarEra.Editor
{
    public static class GrayboxSceneBuilder
    {
        private const string Base = "Assets/StarEra/";
        [MenuItem("StarEra/Upgrade Graybox Dependencies")]
        public static void UpgradeDependencies()
        {
            try
            {
                string path = Base + "Scenes/GrayboxCombat.unity";
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var controller in root.GetComponentsInChildren<CombatSceneController>(true))
                        if (controller.GetComponent<ActorViewVisibility>() == null)
                            controller.gameObject.AddComponent<ActorViewVisibility>();
                Validate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Cannot save graybox dependencies.");
                AssetDatabase.SaveAssets();
                Debug.Log("[StarEra.Scene] Dependencies saved: " + path);
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        [MenuItem("StarEra/Create Graybox Scene")]
        public static void Create()
        {
            try
            {
                foreach (var folder in new[] { "Scenes", "Prefabs", "Materials" })
                    if (!AssetDatabase.IsValidFolder(Base + folder)) AssetDatabase.CreateFolder("Assets/StarEra", folder);
                string scenePath = Base + "Scenes/GrayboxCombat.unity";
                if (File.Exists(scenePath))
                {
                    Validate(EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single));
                    Debug.Log("[StarEra.Scene] Existing scene verified: " + scenePath);
                    if (Application.isBatchMode) EditorApplication.Exit(0);
                    return;
                }
                if (AssetDatabase.FindAssets("LiberationSans SDF t:TMP_FontAsset").Length == 0)
                {
                    var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMP_Text).Assembly);
                    AssetDatabase.importPackageCompleted += FontImported;
                    AssetDatabase.importPackageFailed += FontImportFailed;
                    AssetDatabase.ImportPackage(Path.Combine(package.resolvedPath,
                        "Package Resources/TMP Essential Resources.unitypackage"), false);
                    return;
                }
                var fontIds = AssetDatabase.FindAssets("LiberationSans SDF t:TMP_FontAsset");
                if (fontIds.Length == 0) throw new InvalidOperationException("TMP font import failed.");
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(fontIds[0]));
                var scene = EditorSceneManager.OpenScene("Assets/OutdoorsScene.unity", OpenSceneMode.Single);
                var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "ArenaGround";
                ground.transform.position = new Vector3(64, 0, 64);
                ground.transform.localScale = new Vector3(12.8f, 1, 12.8f);
                ground.GetComponent<Renderer>().sharedMaterial = Material("Ground", new Color(0.12f, 0.17f, 0.2f));
                var root = new GameObject("CombatScene");
                var controller = root.AddComponent<CombatSceneController>();
                controller.PlayerPrefab = Prefab("Player", new Color(0.12f, 0.65f, 0.9f), 1);
                controller.EnemyPrefab = Prefab("Enemy", new Color(0.8f, 0.24f, 0.16f), 0.85f);
                controller.ElitePrefab = Prefab("Elite", new Color(0.65f, 0.2f, 0.8f), 1.2f);
                var camera = Camera.main;
                if (camera == null) throw new InvalidOperationException("Template camera missing.");
                controller.Orbit = camera.gameObject.AddComponent<OrbitCamera>();
                camera.fieldOfView = 65;
                controller.Hud = Hud(controller, font);
                Validate(scene);
                if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new IOException("Could not save graybox scene.");
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true),
                    new EditorBuildSettingsScene("Assets/OutdoorsScene.unity", false) };
                AssetDatabase.SaveAssets();
                Debug.Log("[StarEra.Scene] Created " + scenePath);
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                else throw;
            }
        }

        [MenuItem("StarEra/Disable Graybox HUD Raycasts")]
        public static void DisableHudRaycasts()
        {
            var scene = EditorSceneManager.OpenScene(Base + "Scenes/GrayboxCombat.unity", OpenSceneMode.Single);
            Validate(scene);
            foreach (var root in scene.GetRootGameObjects())
                foreach (var hud in root.GetComponentsInChildren<CombatHud>(true))
                    foreach (var graphic in hud.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save HUD settings.");
            Debug.Log("[StarEra.Scene] Disabled HUD raycasts");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void Validate(UnityEngine.SceneManagement.Scene scene)
        {
            CombatSceneController controller = null;
            int count = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var item in root.GetComponentsInChildren<CombatSceneController>(true))
                { controller = item; count++; }
            if (count != 1 || controller == null || controller.Orbit == null || controller.Hud == null)
                throw new InvalidOperationException("Graybox controller, camera or HUD missing/duplicated.");
            foreach (var view in new[] { controller.PlayerPrefab, controller.EnemyPrefab, controller.ElitePrefab })
                if (view == null || view.Body == null || view.Body.sharedMaterial == null || view.Weapon == null)
                    throw new InvalidOperationException("Graybox prefab or material reference missing.");
            var hud = controller.Hud;
            if (hud.HealthFill == null || hud.HealthText == null || hud.SkillsText == null || hud.StateText == null)
                throw new InvalidOperationException("Graybox HUD reference missing.");
        }

        private static void FontImported(string name)
        {
            AssetDatabase.importPackageCompleted -= FontImported;
            AssetDatabase.importPackageFailed -= FontImportFailed;
            EditorApplication.delayCall += Create;
        }

        private static void FontImportFailed(string name, string message)
        {
            AssetDatabase.importPackageCompleted -= FontImported;
            AssetDatabase.importPackageFailed -= FontImportFailed;
            Debug.LogError("TMP import failed: " + message);
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }

        private static CombatHud Hud(CombatSceneController controller, TMP_FontAsset font)
        {
            var root = new GameObject("CombatHud", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CombatHud));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var hud = root.GetComponent<CombatHud>();
            hud.Controller = controller;
            Label(root.transform, font, "Title", "STAR ERA  /  GREYBOX", new Vector2(32, -28), new Vector2(650, 48), 28);
            hud.HealthText = Label(root.transform, font, "Health", "", new Vector2(32, -82), new Vector2(360, 35), 22);
            var bar = new GameObject("HealthBar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(root.transform, false);
            var rect = bar.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(32, -126);
            rect.sizeDelta = new Vector2(300, 12);
            bar.GetComponent<Image>().color = new Color(0.05f, 0.08f, 0.12f, 0.9f);
            bar.GetComponent<Image>().raycastTarget = false;
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(bar.transform, false);
            var fillRect = fill.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            hud.HealthFill = fill.GetComponent<Image>();
            hud.HealthFill.color = new Color(0.15f, 0.8f, 0.85f);
            hud.HealthFill.raycastTarget = false;
            hud.StateText = Label(root.transform, font, "State", "", new Vector2(32, -156), new Vector2(640, 35), 20);
            hud.SkillsText = Label(root.transform, font, "Skills", "", new Vector2(32, -930), new Vector2(1500, 42), 22);
            Label(root.transform, font, "Controls", "WASD Move   Mouse Camera   LMB Combo   SPACE Dodge   Q Dash   E Slash   R Respawn   ESC Cursor",
                new Vector2(32, -980), new Vector2(1820, 60), 20);
            return hud;
        }

        private static TextMeshProUGUI Label(Transform parent, TMP_FontAsset font, string name,
            string text, Vector2 position, Vector2 size, float fontSize)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            root.transform.SetParent(parent, false);
            var rect = root.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var label = root.GetComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = fontSize;
            label.color = Color.white;
            label.text = text;
            label.raycastTarget = false;
            return label;
        }

        private static UnityEngine.Material Material(string name, Color color)
        {
            string path = Base + "Materials/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(path);
            if (existing != null) return existing;
            var shader = Shader.Find("HDRP/Lit");
            if (shader == null) throw new InvalidOperationException("HDRP/Lit unavailable.");
            var material = new UnityEngine.Material(shader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.3f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static ActorView Prefab(string name, Color color, float scale)
        {
            string path = Base + "Prefabs/" + name + ".prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing.GetComponent<ActorView>();
            var root = new GameObject(name);
            var view = root.AddComponent<ActorView>();
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(scale, scale, scale);
            UnityEngine.Object.DestroyImmediate(body.GetComponent<Collider>());
            view.Body = body.GetComponent<Renderer>();
            view.Body.sharedMaterial = Material(name, color);
            var weapon = GameObject.CreatePrimitive(PrimitiveType.Cube);
            weapon.name = "Weapon";
            weapon.transform.SetParent(root.transform, false);
            weapon.transform.localPosition = new Vector3(0.55f * scale, 0.2f, 0.65f);
            weapon.transform.localScale = new Vector3(0.12f, 0.15f, 1.3f);
            weapon.GetComponent<Renderer>().sharedMaterial = view.Body.sharedMaterial;
            UnityEngine.Object.DestroyImmediate(weapon.GetComponent<Collider>());
            view.Weapon = weapon.transform;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab.GetComponent<ActorView>();
        }
    }
}
