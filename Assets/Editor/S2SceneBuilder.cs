using System;
using System.Linq;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>S2 场景集成：向 S1Gameplay 增量添加 S2 根、兴趣点高价值目标、音频（S2_TechnicalContract §6）。幂等。</summary>
    public static class S2SceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/S1/S1Gameplay.unity";

        public static void BuildS2Scene()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            try
            {
                BuildHighValueTargets();
                BuildRoot();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log("S2_SCENE_BUILD ok");
            }
            finally
            {
                // keep scene open state consistent for batch exit
            }
            EditorApplication.Exit(0);
        }

        private static void BuildHighValueTargets()
        {
            var mat = CreateMaterial("S2_HighValue", new Color(0.95f, 0.8f, 0.25f));
            EnsureSalvage("S2_AmmoBox", new Vector3(9.5f, 0.35f, 6.5f),
                new[] { new S1Amount { itemId = "ammo", quantity = 6 }, new S1Amount { itemId = "metal", quantity = 1 } }, mat);
            var medical = CreateMaterial("S2_Medical", new Color(0.95f, 0.96f, 0.94f));
            EnsureSalvage("S2_MedkitCrate", new Vector3(6.5f, 0.35f, 9.5f),
                new[] { new S1Amount { itemId = "medkit_basic", quantity = 1 }, new S1Amount { itemId = "fiber", quantity = 2 } }, medical);
            var crate = GameObject.Find("S2_MedkitCrate");
            if (crate.transform.Find("MedicalMark") == null)
            {
                var mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                mark.name = "MedicalMark"; mark.transform.SetParent(crate.transform, false);
                mark.transform.localPosition = new Vector3(0f, 0.52f, 0f);
                mark.transform.localScale = new Vector3(0.3f, 0.04f, 0.7f);
                UnityEngine.Object.DestroyImmediate(mark.GetComponent<Collider>());
                mark.GetComponent<Renderer>().sharedMaterial = CreateMaterial("S2_MedicalMark", new Color(0.9f, 0.1f, 0.08f));
            }
        }

        private static void EnsureSalvage(string id, Vector3 position, S1Amount[] drops, Material material)
        {
            var existing = GameObject.Find(id);
            var go = existing != null ? existing : GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.GetComponent<MeshFilter>().sharedMesh = cube.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(cube);
            go.name = id;
            go.transform.position = position;
            go.transform.localScale = Vector3.one * 0.65f;
            go.GetComponent<Renderer>().sharedMaterial = material;
            (go.GetComponent<S1SalvageTarget>() ?? go.AddComponent<S1SalvageTarget>()).Configure(id, drops, false);
        }

        private static void BuildRoot()
        {
            var root = GameObject.Find("S2_Root") ?? new GameObject("S2_Root");
            var controller = root.GetComponent<S2GameplayController>() ?? root.AddComponent<S2GameplayController>();
            Assign(controller, "configAsset", AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json"));
            Assign(controller, "manager", FindOrReport<S1GameManager>("S1_GameManager"));
            Assign(controller, "player", FindOrReport<S0PlayerController>("S1_Player"));
            var camera = GameObject.Find("S1_Main Camera");
            if (camera != null) Assign(controller, "targetCamera", camera.GetComponent<Camera>());
            Assign(controller, "rainLoop", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Art/S2/Audio/S2_RainLoop.wav"));
            Assign(controller, "hitClip", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Art/S2/Audio/S2_Hit.wav"));
            Assign(controller, "craftClip", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Art/S2/Audio/S2_Craft.wav"));
            Assign(controller, "shotMaterial", CreateMaterial("S2_Shot", new Color(1f, 0.85f, 0.35f), "Universal Render Pipeline/Unlit"));
            var runtimeLit = CreateMaterial("S2_RuntimeLit", Color.white);
            // Keep the runtime campfire emission variant in the built player, too.
            runtimeLit.EnableKeyword("_EMISSION");
            runtimeLit.SetColor("_EmissionColor", Color.black);
            EditorUtility.SetDirty(runtimeLit);
            Assign(controller, "runtimeLitMaterial", runtimeLit);
            AssetDatabase.SaveAssets();
            var audio = root.GetComponent<AudioSource>() ?? root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.loop = true;
            audio.clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Art/S2/Audio/S2_RainLoop.wav");
        }

        private static Component FindOrReport<T>(string name) where T : Component
        {
            var found = (UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None) as T[]).FirstOrDefault();
            if (found == null) Debug.LogWarning("S2_SCENE_BUILD missing " + typeof(T).Name);
            return found;
        }

        private static void Assign(object target, string field, object value)
        {
            var type = target.GetType();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var serialized = type.GetField(field, flags);
            if (serialized == null) { Debug.LogWarning("S2_SCENE_BUILD field missing: " + field); return; }
            serialized.SetValue(target, value);
        }

        private static Material CreateMaterial(string name, Color color, string shader = "Universal Render Pipeline/Lit")
        {
            var path = "Assets/Art/S2/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            var mat = new Material(Shader.Find(shader)) { color = color };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
