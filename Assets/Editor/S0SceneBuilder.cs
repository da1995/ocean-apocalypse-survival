using System;
using System.IO;
using Aqua.Data;
using Aqua.Player;
using Aqua.SceneFlow;
using Aqua.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Aqua.Editor
{
    public static class S0SceneBuilder
    {
        private const string SceneRoot = "Assets/Scenes/S0";
        private const string PrefabRoot = "Assets/Prefabs/S0";
        private const string ArtRoot = "Assets/Art/S0";
        private const string ConfigAssetPath = "Assets/Data/S0/S0Config.json";
        private const string InputActionsAssetPath = "Assets/InputSystem_Actions.inputactions";

        [MenuItem("Aqua Apocalypse/S0/Rebuild Graybox Scenes")]
        public static void Build()
        {
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigAssetPath);
            if (configAsset == null)
                throw new InvalidOperationException("S0 configuration asset is missing: " + ConfigAssetPath);
            if (!S0RuntimeConfig.TryParse(configAsset.text, out var config, out var configError))
                throw new InvalidOperationException("S0 configuration is invalid: " + configError);
            var actionsAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (actionsAsset == null || actionsAsset.FindActionMap("S0", false) == null)
                throw new InvalidOperationException("S0 input actions asset/map is missing: " + InputActionsAssetPath);

            EnsureDirectories();
            var raftMat = CreateMaterial("S0_Raft", new Color(0.55f, 0.34f, 0.18f));
            var waterMat = CreateMaterial("S0_Water", new Color(0.08f, 0.32f, 0.38f));
            var playerMat = CreateMaterial("S0_Player", new Color(0.96f, 0.55f, 0.08f));
            var interactionMat = CreateMaterial("S0_Interaction", new Color(0.15f, 0.88f, 0.70f));
            var blockerMat = CreateMaterial("S0_Blocker", new Color(0.38f, 0.42f, 0.43f));
            var boundaryMat = CreateMaterial("S0_Boundary", new Color(0.75f, 0.90f, 0.87f, 0.6f));

            BuildBootScene(configAsset, actionsAsset);
            BuildTitleScene();
            BuildErrorScene();
            BuildTestScene(raftMat, waterMat, playerMat, interactionMat, blockerMat, boundaryMat, config, actionsAsset);

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(SceneRoot + "/Boot.unity", true),
                new EditorBuildSettingsScene(SceneRoot + "/Title.unity", true),
                new EditorBuildSettingsScene(SceneRoot + "/TestScene.unity", true),
                new EditorBuildSettingsScene(SceneRoot + "/Error.unity", true)
            };
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("S0 scene build completed: Boot, Title, TestScene, Error");
        }

        [MenuItem("Aqua Apocalypse/S0/Repair Runtime Asset References")]
        public static void RepairRuntimeAssetReferences()
        {
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigAssetPath);
            var actionsAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (configAsset == null || actionsAsset == null)
                throw new InvalidOperationException("S0 runtime configuration or Input Actions asset is missing.");

            RepairSceneReferences(SceneRoot + "/Boot.unity", configAsset, actionsAsset, true);
            RepairSceneReferences(SceneRoot + "/TestScene.unity", configAsset, actionsAsset, false);
            AssetDatabase.SaveAssets();
        }

        private static void EnsureDirectories()
        {
            Directory.CreateDirectory("Assets/Editor");
            Directory.CreateDirectory(SceneRoot);
            Directory.CreateDirectory(PrefabRoot);
            Directory.CreateDirectory(ArtRoot);
        }

        private static Material CreateMaterial(string name, Color color)
        {
            var path = ArtRoot + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }

        private static void BuildBootScene(TextAsset configAsset, InputActionAsset actionsAsset)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var bootstrap = new GameObject("S0Bootstrap");
            var bootstrapController = bootstrap.AddComponent<S0Bootstrap>();
            AssignSerializedAsset(bootstrapController, "configAsset", configAsset);
            AddConfiguredInputService(bootstrap, actionsAsset);
            EditorSceneManager.SaveScene(scene, SceneRoot + "/Boot.unity");
        }

        private static void BuildTitleScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("S0Title").AddComponent<S0TitleController>();
            EditorSceneManager.SaveScene(scene, SceneRoot + "/Title.unity");
        }

        private static void BuildErrorScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("S0Error").AddComponent<S0ErrorController>();
            EditorSceneManager.SaveScene(scene, SceneRoot + "/Error.unity");
        }

        private static void BuildTestScene(Material raftMat, Material waterMat, Material playerMat,
            Material interactionMat, Material blockerMat, Material boundaryMat, S0ConfigData config,
            InputActionAsset actionsAsset)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientLight = new Color(0.28f, 0.34f, 0.35f);
            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.transform.rotation = Quaternion.Euler(50f, -35f, 0f);

            var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.name = "S0_Water";
            water.transform.position = new Vector3(0f, 0f, 2f);
            water.transform.localScale = new Vector3(2.4f, 1f, 2f);
            water.GetComponent<Renderer>().sharedMaterial = waterMat;
            UnityEngine.Object.DestroyImmediate(water.GetComponent<Collider>());

            GameObject firstRaft = null;
            for (var x = 0; x < 2; x++)
            for (var z = 0; z < 2; z++)
            {
                var raft = GameObject.CreatePrimitive(PrimitiveType.Cube);
                raft.name = "S0_RaftModule_" + x + "_" + z;
                raft.transform.position = new Vector3(-5f + x * 2f, 0.15f, 1f + z * 2f);
                raft.transform.localScale = new Vector3(2f, 0.30f, 2f);
                raft.GetComponent<Renderer>().sharedMaterial = raftMat;
                if (firstRaft == null) firstRaft = raft;
            }

            var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blocker.name = "S0_Blocker";
            blocker.transform.position = new Vector3(1f, 0.5f, 4f);
            blocker.transform.localScale = new Vector3(1.5f, 1f, 1.5f);
            blocker.GetComponent<Renderer>().sharedMaterial = blockerMat;

            var interaction = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            interaction.name = "S0_TestInteraction";
            interaction.transform.position = new Vector3(1f, 0.60f, 7f);
            interaction.transform.localScale = new Vector3(0.4f, 0.6f, 0.4f);
            interaction.GetComponent<Renderer>().sharedMaterial = interactionMat;
            var interactable = interaction.AddComponent<S0TestInteractable>();
            SavePrefab(interaction, PrefabRoot + "/S0_TestInteraction.prefab");

            CreateBoundary("North", new Vector3(0f, 0.25f, config.maxZ), new Vector3(config.maxX - config.minX, 0.5f, 0.1f), boundaryMat);
            CreateBoundary("South", new Vector3(0f, 0.25f, config.minZ), new Vector3(config.maxX - config.minX, 0.5f, 0.1f), boundaryMat);
            CreateBoundary("East", new Vector3(config.maxX, 0.25f, (config.minZ + config.maxZ) * 0.5f), new Vector3(0.1f, 0.5f, config.maxZ - config.minZ), boundaryMat);
            CreateBoundary("West", new Vector3(config.minX, 0.25f, (config.minZ + config.maxZ) * 0.5f), new Vector3(0.1f, 0.5f, config.maxZ - config.minZ), boundaryMat);

            var player = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            player.name = "S0_Player";
            player.transform.position = new Vector3(-4f, 0.15f, 2f);
            player.transform.localScale = new Vector3(0.70f, 0.90f, 0.70f);
            player.GetComponent<Renderer>().sharedMaterial = playerMat;
            UnityEngine.Object.DestroyImmediate(player.GetComponent<CapsuleCollider>());
            var characterController = player.AddComponent<CharacterController>();
            characterController.radius = S0NumericConstants.CharacterRadius;
            characterController.height = S0NumericConstants.CharacterHeight;
            characterController.center = new Vector3(0f, S0NumericConstants.CharacterHeight * 0.5f, 0f);
            var playerController = player.AddComponent<S0PlayerController>();
            SavePrefab(player, PrefabRoot + "/S0_Player.prefab");

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.04f, 0.12f, 0.14f);
            cameraObject.AddComponent<AudioListener>();
            var isoCamera = cameraObject.AddComponent<S0IsoCamera>();
            playerController.Configure(null, camera);
            isoCamera.Configure(player.transform);

            var hudObject = new GameObject("S0_HUD");
            var hud = hudObject.AddComponent<S0HudController>();
            var inputObject = new GameObject("S0_Input");
            AddConfiguredInputService(inputObject, actionsAsset);
            var gameplay = new GameObject("S0_Gameplay").AddComponent<S0GameplayController>();
            gameplay.Configure(playerController, hud);

            SavePrefab(firstRaft, PrefabRoot + "/S0_RaftModule.prefab");
            EditorSceneManager.SaveScene(scene, SceneRoot + "/TestScene.unity");
        }

        private static Aqua.Input.S0InputService AddConfiguredInputService(GameObject target, InputActionAsset actionsAsset)
        {
            var input = target.AddComponent<Aqua.Input.S0InputService>();
            AssignSerializedAsset(input, "actionsAsset", actionsAsset);
            return input;
        }

        private static void RepairSceneReferences(string path, TextAsset configAsset, InputActionAsset actionsAsset, bool requireBootstrap)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var bootstraps = 0;
                var inputServices = 0;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var bootstrap in root.GetComponentsInChildren<S0Bootstrap>(true))
                    {
                        AssignSerializedAsset(bootstrap, "configAsset", configAsset);
                        bootstraps++;
                    }
                    foreach (var input in root.GetComponentsInChildren<Aqua.Input.S0InputService>(true))
                    {
                        AssignSerializedAsset(input, "actionsAsset", actionsAsset);
                        inputServices++;
                    }
                }

                if ((requireBootstrap && bootstraps != 1) || inputServices != 1)
                    throw new InvalidOperationException("Unexpected S0 runtime components in " + path +
                                                        ": bootstraps=" + bootstraps + ", inputServices=" + inputServices);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                    throw new InvalidOperationException("Could not save repaired S0 scene: " + path);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void AssignSerializedAsset(UnityEngine.Object target, string propertyName, UnityEngine.Object asset)
        {
            var serializedObject = new SerializedObject(target);
            var property = serializedObject.FindProperty(propertyName);
            if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
                throw new InvalidOperationException("Serialized asset field is missing: " + target.GetType().Name + "." + propertyName);

            property.objectReferenceValue = asset;
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
        }

        private static void CreateBoundary(string name, Vector3 position, Vector3 scale, Material material)
        {
            var boundary = GameObject.CreatePrimitive(PrimitiveType.Cube);
            boundary.name = "S0_Boundary_" + name;
            boundary.transform.position = position;
            boundary.transform.localScale = scale;
            boundary.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static void SavePrefab(GameObject source, string path)
        {
            if (source == null) return;
            PrefabUtility.SaveAsPrefabAsset(source, path);
        }
    }
}
