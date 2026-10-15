using System;
using System.IO;
using Aqua.Data;
using Aqua.SceneFlow;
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
        private const string ConfigAssetPath = "Assets/Data/S0/S0Config.json";
        private const string InputActionsAssetPath = "Assets/InputSystem_Actions.inputactions";

        [MenuItem("Aqua Apocalypse/Scene Flow/Rebuild Boot Title Error")]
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
            BuildBootScene(configAsset, actionsAsset);
            BuildTitleScene();
            BuildErrorScene();
            var gameplayScenes = Array.FindAll(EditorBuildSettings.scenes,
                entry => !entry.path.StartsWith(SceneRoot + "/", StringComparison.Ordinal));
            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(SceneRoot + "/Boot.unity", true),
                new EditorBuildSettingsScene(SceneRoot + "/Title.unity", true),
                new EditorBuildSettingsScene(SceneRoot + "/Error.unity", true)
            };
            scenes.AddRange(gameplayScenes);
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("Scene flow build completed: Boot, Title, Error");
        }

        [MenuItem("Aqua Apocalypse/Scene Flow/Repair Boot Asset References")]
        public static void RepairRuntimeAssetReferences()
        {
            var configAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigAssetPath);
            var actionsAsset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(InputActionsAssetPath);
            if (configAsset == null || actionsAsset == null)
                throw new InvalidOperationException("S0 runtime configuration or Input Actions asset is missing.");

            RepairSceneReferences(SceneRoot + "/Boot.unity", configAsset, actionsAsset, true);
            AssetDatabase.SaveAssets();
        }

        private static void EnsureDirectories()
        {
            Directory.CreateDirectory("Assets/Editor");
            Directory.CreateDirectory(SceneRoot);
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
            var source = new GameObject("S1_TitleFlow").AddComponent<Aqua.S1.S1TitleGameSource>();
            AssignSerializedAsset(source, "configAsset", AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json"));
            EditorSceneManager.SaveScene(scene, SceneRoot + "/Title.unity");
        }

        private static void BuildErrorScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("S0Error").AddComponent<S0ErrorController>();
            EditorSceneManager.SaveScene(scene, SceneRoot + "/Error.unity");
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

    }
}
