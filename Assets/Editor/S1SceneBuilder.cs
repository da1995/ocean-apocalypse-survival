using System;
using System.IO;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Aqua.Editor
{
    public static class S1SceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/S1/S1Gameplay.unity";
        private const string ConfigPath = "Assets/Data/S1/S1Config.json";
        private const string ActionsPath = "Assets/InputSystem_Actions.inputactions";
        private const string ArtPath = "Assets/Art/S1";

        [MenuItem("Aqua Apocalypse/S1/Build Gameplay Graybox")]
        public static void Build()
        {
            Directory.CreateDirectory("Assets/Scenes/S1");
            Directory.CreateDirectory("Assets/Prefabs/S1");
            Directory.CreateDirectory(ArtPath);
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigPath);
            var actionsAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ActionsPath);
            if (configAsset == null || actionsAsset == null) throw new InvalidOperationException("S1 config or actions asset missing.");
            if (!S1ConfigRuntime.Initialize(configAsset, out var configError)) throw new InvalidOperationException(configError);
            var raftMat = CreateMaterial("S1_Raft", new Color(0.55f, 0.34f, 0.18f));
            var waterMat = CreateMaterial("S1_Water", new Color(0.08f, 0.32f, 0.38f));
            var salvageMat = CreateMaterial("S1_Salvage", new Color(0.30f, 0.88f, 0.72f));
            var dangerMat = CreateMaterial("S1_Danger", new Color(0.78f, 0.25f, 0.18f));
            var facilityMat = CreateMaterial("S1_Facility", new Color(0.95f, 0.72f, 0.25f));
            var enemyMat = CreateMaterial("S1_Enemy", new Color(0.84f, 0.20f, 0.16f));

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientLight = new Color(0.28f, 0.34f, 0.35f);
            var sun = new GameObject("S1_Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.1f; sun.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            var water = GameObject.CreatePrimitive(PrimitiveType.Plane); water.name = "S1_Water"; water.transform.position = new Vector3(0f, 0f, 2f); water.transform.localScale = new Vector3(4f, 1f, 3.5f); water.GetComponent<Renderer>().sharedMaterial = waterMat; UnityEngine.Object.DestroyImmediate(water.GetComponent<Collider>());

            var raftRoot = new GameObject("S1_Raft").transform; raftRoot.position = new Vector3(-4f, 0f, 2f);
            for (var x = 0; x < 2; x++) for (var z = 0; z < 2; z++)
            {
                var raft = GameObject.CreatePrimitive(PrimitiveType.Cube); raft.name = "S1_RaftModule_" + x + "_" + z; raft.transform.SetParent(raftRoot, false); raft.transform.localPosition = new Vector3(-1f + x * 2f, 0.15f, -1f + z * 2f); raft.transform.localScale = new Vector3(2f, 0.3f, 2f); raft.GetComponent<Renderer>().sharedMaterial = raftMat;
            }
            var danger = GameObject.CreatePrimitive(PrimitiveType.Cube); danger.name = "S1_HalfSunkRepairBoat"; danger.transform.position = new Vector3(8f, 0.6f, 8f); danger.transform.localScale = new Vector3(8f, 1.2f, 4f); danger.GetComponent<Renderer>().sharedMaterial = dangerMat;
            var dangerCollider = danger.GetComponent<Collider>(); dangerCollider.isTrigger = true;

            CreateSalvage("S1_Salvage_01", new Vector3(1f, 0.35f, 4f), new[] { new S1Amount { itemId = "wood", quantity = 8 }, new S1Amount { itemId = "metal", quantity = 2 }, new S1Amount { itemId = "plastic", quantity = 2 } }, true, salvageMat);
            CreateSalvage("S1_Salvage_02", new Vector3(4f, 0.35f, 5f), new[] { new S1Amount { itemId = "plastic", quantity = 2 }, new S1Amount { itemId = "fiber", quantity = 1 } }, false, salvageMat);
            CreateSalvage("S1_Salvage_03", new Vector3(7f, 0.35f, 5f), new[] { new S1Amount { itemId = "metal", quantity = 2 }, new S1Amount { itemId = "canned_food", quantity = 1 } }, false, salvageMat);
            CreateSalvage("S1_Salvage_04", new Vector3(10f, 0.35f, 4f), new[] { new S1Amount { itemId = "wood", quantity = 6 }, new S1Amount { itemId = "metal", quantity = 3 } }, false, salvageMat);
            CreateSalvage("S1_Salvage_05", new Vector3(11f, 0.35f, 9f), new[] { new S1Amount { itemId = "wood", quantity = 2 } }, false, salvageMat);

            var playerObject = GameObject.CreatePrimitive(PrimitiveType.Capsule); playerObject.name = "S1_Player"; playerObject.transform.position = new Vector3(-4f, 0.15f, 2f); playerObject.transform.localScale = new Vector3(0.70f, 0.90f, 0.70f); playerObject.GetComponent<Renderer>().sharedMaterial = CreateMaterial("S1_Player", new Color(0.96f, 0.55f, 0.08f)); UnityEngine.Object.DestroyImmediate(playerObject.GetComponent<CapsuleCollider>()); playerObject.AddComponent<CharacterController>(); var player = playerObject.AddComponent<S0PlayerController>();
            var cameraObject = new GameObject("S1_Main Camera"); cameraObject.tag = "MainCamera"; var camera = cameraObject.AddComponent<Camera>(); camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.04f, 0.12f, 0.14f); cameraObject.AddComponent<AudioListener>(); var iso = cameraObject.AddComponent<S0IsoCamera>(); iso.Configure(player.transform);
            var inputObject = new GameObject("S1_Input"); var input = inputObject.AddComponent<Aqua.Input.S0InputService>(); Assign(input, "actionsAsset", actionsAsset);
            var facilityRoot = new GameObject("S1_Facilities").transform; var enemyRoot = new GameObject("S1_Enemies").transform;
            var hud = new GameObject("S1_HUD").AddComponent<S1HudController>();
            var manager = new GameObject("S1_GameManager").AddComponent<S1GameManager>(); manager.Configure(configAsset, player, hud, raftRoot, facilityRoot, enemyRoot); Assign(manager, "facilityMaterial", facilityMat); Assign(manager, "enemyMaterial", enemyMat);
            var perfHarness = new GameObject("S1_PerfHarness").AddComponent<S1PerfHarness>(); Assign(perfHarness, "manager", manager);
            new GameObject("S1_PerfSampler").AddComponent<S0PerfSampler>();

            AddBoundary("North", new Vector3(0f, 0.25f, 12f), new Vector3(24f, 0.5f, 0.1f)); AddBoundary("South", new Vector3(0f, 0.25f, -8f), new Vector3(24f, 0.5f, 0.1f)); AddBoundary("East", new Vector3(12f, 0.25f, 2f), new Vector3(0.1f, 0.5f, 20f)); AddBoundary("West", new Vector3(-12f, 0.25f, 2f), new Vector3(0.1f, 0.5f, 20f));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AppendBuildScene(ScenePath);
            EnsureTitleEntry();
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("S1 gameplay graybox built: " + ScenePath);
        }

        private static void CreateSalvage(string id, Vector3 position, S1Amount[] drops, bool guarantee, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere); go.name = id; go.transform.position = position; go.transform.localScale = Vector3.one * 0.65f; go.GetComponent<Renderer>().sharedMaterial = material; var target = go.AddComponent<S1SalvageTarget>(); target.Configure(id, drops, guarantee);
        }
        private static Material CreateMaterial(string name, Color color)
        {
            var path = ArtPath + "/" + name + ".mat"; var material = AssetDatabase.LoadAssetAtPath<Material>(path); if (material == null) { material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")); AssetDatabase.CreateAsset(material, path); } if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color); if (material.HasProperty("_Color")) material.SetColor("_Color", color); return material;
        }
        private static void AddBoundary(string name, Vector3 position, Vector3 scale) { var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = "S1_Boundary_" + name; go.transform.position = position; go.transform.localScale = scale; }
        private static void Assign(UnityEngine.Object target, string propertyName, UnityEngine.Object value) { var so = new SerializedObject(target); var p = so.FindProperty(propertyName); if (p == null) throw new InvalidOperationException(propertyName); p.objectReferenceValue = value; so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(target); }
        private static void AppendBuildScene(string path)
        {
            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes); if (scenes.Exists(x => x.path == path)) return; scenes.Add(new EditorBuildSettingsScene(path, true)); EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static void EnsureTitleEntry()
        {
            const string titlePath = "Assets/Scenes/S0/Title.unity";
            var title = EditorSceneManager.OpenScene(titlePath, OpenSceneMode.Additive);
            try
            {
                S1TitleGameSource source = null;
                foreach (var root in title.GetRootGameObjects())
                    if ((source = root.GetComponentInChildren<S1TitleGameSource>(true)) != null) break;
                if (source == null)
                {
                    var entry = new GameObject("S1_TitleFlow");
                    SceneManager.MoveGameObjectToScene(entry, title);
                    source = entry.AddComponent<S1TitleGameSource>();
                }
                Assign(source, "configAsset", AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigPath));
                EditorSceneManager.MarkSceneDirty(title);
                EditorSceneManager.SaveScene(title);
            }
            finally { EditorSceneManager.CloseScene(title, true); }
        }
    }
}
