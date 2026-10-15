using System;
using System.Collections.Generic;
using Aqua.Player;
using Aqua.S1;
using Aqua.S3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aqua.EditorTools
{
    public static class S3SceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/S1/S1Gameplay.unity";
        private const string PrefabFolder = "Assets/Prefabs/S3/";

        [MenuItem("Aqua Apocalypse/S3/Build Construction Runtime")]
        public static void BuildS3Scene()
        {
            BuildRuntimeConfigAssets();
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            BuildRoot();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("S3-003 construction runtime scene integration built: " + ScenePath);
        }

        private static void BuildRoot()
        {
            var root = GameObject.Find("S3_Root") ?? new GameObject("S3_Root");
            var controller = root.GetComponent<S3BuildController>() ?? root.AddComponent<S3BuildController>();

            AssignObject(controller, "manager", RequireComponent<S1GameManager>("S1_GameManager"));
            AssignObject(controller, "player", RequireComponent<S0PlayerController>("S1_Player"));
            AssignObject(controller, "raftRoot", RequireTransform("S1_Raft"));
            AssignObject(controller, "targetCamera", RequireComponent<Camera>("S1_Main Camera"));
            AssignObject(controller, "previewPrefab", RequireAsset<S3PlacementPreview>(
                PrefabFolder + "S3_GRAYBOX_PlacementPreview.prefab"));

            var prefabs = new List<GameObject>();
            foreach (S3ModuleKind kind in Enum.GetValues(typeof(S3ModuleKind)))
            {
                var path = PrefabPath(kind);
                prefabs.Add(RequireAsset<GameObject>(path));
            }
            AssignObjectArray(controller, "modulePrefabs", prefabs.ToArray());
            EditorUtility.SetDirty(controller);
        }

        public static void BuildRuntimeConfigAssets()
        {
            const string path = "Assets/Resources/S3ConfigAssets.asset";
            var asset = AssetDatabase.LoadAssetAtPath<S3ConfigAssets>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<S3ConfigAssets>();
                AssetDatabase.CreateAsset(asset, path);
            }
            asset.s2Config = RequireAsset<TextAsset>("Assets/Data/S2/S2Config.json");
            EditorUtility.SetDirty(asset); AssetDatabase.SaveAssets();
        }

        private static T RequireComponent<T>(string objectName) where T : Component
        {
            var gameObject = GameObject.Find(objectName);
            var component = gameObject != null ? gameObject.GetComponent<T>() : null;
            if (component == null)
                throw new InvalidOperationException("S3 scene build missing " + typeof(T).Name + ": " + objectName);
            return component;
        }

        private static Transform RequireTransform(string objectName)
        {
            var gameObject = GameObject.Find(objectName);
            if (gameObject == null)
                throw new InvalidOperationException("S3 scene build missing transform: " + objectName);
            return gameObject.transform;
        }

        private static T RequireAsset<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
                throw new InvalidOperationException("S3 scene build missing asset: " + path);
            return asset;
        }

        private static void AssignObject(UnityEngine.Object target, string propertyName, UnityEngine.Object value)
        {
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(propertyName);
            if (property == null)
                throw new InvalidOperationException("S3 scene build field missing: " + propertyName);
            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AssignObjectArray(UnityEngine.Object target, string propertyName, IReadOnlyList<GameObject> values)
        {
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(propertyName);
            if (property == null || !property.isArray)
                throw new InvalidOperationException("S3 scene build array field missing: " + propertyName);
            property.arraySize = values.Count;
            for (var index = 0; index < values.Count; index++)
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static string PrefabName(S3ModuleKind kind)
        {
            switch (kind)
            {
                case S3ModuleKind.DeckPanel: return "DeckPanel_2x2";
                case S3ModuleKind.WallSegment: return "WallSegment_1m";
                case S3ModuleKind.Storage: return "Storage_1x1";
                case S3ModuleKind.Purifier: return "Purifier_1x1";
                case S3ModuleKind.Campfire: return "Campfire_1x1";
                case S3ModuleKind.Workbench: return "Workbench_1x1";
                case S3ModuleKind.Lighting: return "Lighting_1x1";
                case S3ModuleKind.RepairPoint: return "RepairPoint_1x1";
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }
        }

        private static string PrefabPath(S3ModuleKind kind)
        {
            var prefix = kind == S3ModuleKind.Lighting || kind == S3ModuleKind.RepairPoint
                ? "S3_"
                : "S3_GRAYBOX_";
            return PrefabFolder + prefix + PrefabName(kind) + ".prefab";
        }
    }
}
