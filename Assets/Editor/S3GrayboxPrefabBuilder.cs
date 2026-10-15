using System;
using System.Collections.Generic;
using Aqua.S3;
using UnityEditor;
using UnityEngine;

namespace Aqua.EditorTools
{
    public static class S3GrayboxPrefabBuilder
    {
        private const string PrefabFolder = "Assets/Prefabs/S3";
        private const string ArtFolder = "Assets/Art/S3";
        private static readonly Dictionary<S3ModuleKind, Color> ModuleColors = new Dictionary<S3ModuleKind, Color>
        {
            { S3ModuleKind.DeckPanel, new Color(0.42f, 0.34f, 0.25f) },
            { S3ModuleKind.WallSegment, new Color(0.38f, 0.40f, 0.39f) },
            { S3ModuleKind.Storage, new Color(0.38f, 0.45f, 0.43f) },
            { S3ModuleKind.Purifier, new Color(0.50f, 0.55f, 0.54f) },
            { S3ModuleKind.Campfire, new Color(0.53f, 0.38f, 0.28f) },
            { S3ModuleKind.Workbench, new Color(0.45f, 0.41f, 0.35f) },
            { S3ModuleKind.Lighting, new Color(0.50f, 0.46f, 0.32f) },
            { S3ModuleKind.RepairPoint, new Color(0.38f, 0.43f, 0.47f) }
        };

        [MenuItem("Aqua Apocalypse/S3/Build Prefabs")]
        public static void Build()
        {
            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabFolder);
            EnsureFolder("Assets/Art");
            EnsureFolder(ArtFolder);

            foreach (S3ModuleKind kind in Enum.GetValues(typeof(S3ModuleKind)))
                BuildModule(kind);
            BuildPreviewPrefab();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("S3 prefabs rebuilt with dedicated presentation sprites and gameplay colliders.");
        }

        [MenuItem("Aqua Apocalypse/S3/Build Dedicated Art Prefabs")]
        public static void BuildDedicatedArtPrefabs()
        {
            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabFolder);
            EnsureFolder("Assets/Art");
            EnsureFolder(ArtFolder);

            foreach (S3ModuleKind kind in Enum.GetValues(typeof(S3ModuleKind)))
                BuildModule(kind);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("S3 module prefabs rebuilt with dedicated art.");
        }

        private static void BuildModule(S3ModuleKind kind)
        {
            var title = KindName(kind);
            var hasDedicatedArt = HasDedicatedArt(kind);
            var root = new GameObject((hasDedicatedArt ? "S3_ART_" : "TECH_GRAYBOX_S3_") + title);
            try
            {
                var marker = root.AddComponent<S3ModuleMarker>();
                var interaction = null as Transform;
                if (kind != S3ModuleKind.DeckPanel && kind != S3ModuleKind.WallSegment)
                    interaction = CreateInteractionPoint(root.transform).transform;
                if (hasDedicatedArt) marker.ConfigureArt(kind, interaction);
                else marker.ConfigureGraybox(kind, interaction);

                var material = hasDedicatedArt ? null : CreateMaterial("S3_TECH_GRAYBOX_" + title, ModuleColors[kind]);
                switch (kind)
                {
                    case S3ModuleKind.DeckPanel: BuildDeck(root, material); break;
                    case S3ModuleKind.WallSegment: BuildWall(root, material); break;
                    case S3ModuleKind.Storage: BuildStorage(root, material); break;
                    case S3ModuleKind.Purifier: BuildPurifier(root, material); break;
                    case S3ModuleKind.Campfire: BuildCampfire(root, material); break;
                    case S3ModuleKind.Workbench: BuildWorkbench(root, material); break;
                    case S3ModuleKind.Lighting: BuildLighting(root, material); break;
                    case S3ModuleKind.RepairPoint: BuildRepairPoint(root, material); break;
                }

                if (hasDedicatedArt) AddArtVisual(root.transform, kind, ArtSpriteKey(kind));

                var path = PrefabPath(kind, title);
                MigratePrefabPath(kind, title, path);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void BuildDeck(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(2f, 0.3f, 2f), new Vector3(0f, -0.15f, 0f));
            for (var index = 0; index < 4; index++)
                AddVisual(root.transform, "GrayboxPlank_" + index, new Vector3(0f, -0.15f, -0.75f + index * 0.5f),
                    new Vector3(1.96f, 0.28f, 0.46f), material);
        }

        private static void BuildWall(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(1f, 0.8f, 0.12f), new Vector3(0f, 0.4f, 0f));
            AddVisual(root.transform, "GrayboxWallPanel", new Vector3(0f, 0.4f, 0f), new Vector3(0.88f, 0.68f, 0.1f), material);
            AddVisual(root.transform, "GrayboxWallPost_W", new Vector3(-0.45f, 0.4f, 0f), new Vector3(0.08f, 0.8f, 0.11f), material);
            AddVisual(root.transform, "GrayboxWallPost_E", new Vector3(0.45f, 0.4f, 0f), new Vector3(0.08f, 0.8f, 0.11f), material);
        }

        private static void BuildStorage(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.78f, 0.72f, 0.78f), new Vector3(0f, 0.36f, 0f));
            AddVisual(root.transform, "GrayboxStorageBody", new Vector3(0f, 0.31f, 0f), new Vector3(0.66f, 0.56f, 0.66f), material);
            AddVisual(root.transform, "GrayboxStorageLid", new Vector3(0f, 0.62f, 0f), new Vector3(0.76f, 0.08f, 0.76f), material);
        }

        private static void BuildPurifier(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.78f, 0.78f, 0.78f), new Vector3(0f, 0.39f, 0f));
            AddVisual(root.transform, "GrayboxPurifierBase", new Vector3(0f, 0.23f, 0f), new Vector3(0.72f, 0.4f, 0.64f), material);
            AddVisual(root.transform, "GrayboxPurifierTank", new Vector3(0f, 0.58f, 0f), new Vector3(0.32f, 0.28f, 0.32f), material);
            AddVisual(root.transform, "GrayboxPurifierPipe", new Vector3(0.22f, 0.64f, -0.08f), new Vector3(0.08f, 0.36f, 0.08f), material);
        }

        private static void BuildCampfire(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.76f, 0.34f, 0.76f), new Vector3(0f, 0.17f, 0f));
            AddVisual(root.transform, "GrayboxFireBase", new Vector3(0f, 0.06f, 0f), new Vector3(0.68f, 0.12f, 0.68f), material);
            AddVisual(root.transform, "GrayboxFuelLog_A", new Vector3(0f, 0.17f, 0f), new Vector3(0.54f, 0.1f, 0.12f), material);
            AddVisual(root.transform, "GrayboxFuelLog_B", new Vector3(0f, 0.19f, 0f), new Vector3(0.12f, 0.1f, 0.54f), material);
        }

        private static void BuildWorkbench(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.8f, 0.76f, 0.78f), new Vector3(0f, 0.38f, 0f));
            AddVisual(root.transform, "GrayboxWorkbenchTop", new Vector3(0f, 0.69f, 0f), new Vector3(0.78f, 0.12f, 0.74f), material);
            for (var x = -1; x <= 1; x += 2)
                for (var z = -1; z <= 1; z += 2)
                    AddVisual(root.transform, "GrayboxWorkbenchLeg_" + x + "_" + z,
                        new Vector3(x * 0.31f, 0.34f, z * 0.29f), new Vector3(0.08f, 0.66f, 0.08f), material);
        }

        private static void BuildLighting(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.34f, 1f, 0.34f), new Vector3(0f, 0.5f, 0f));
            if (material == null) return;
            AddVisual(root.transform, "GrayboxLightBase", new Vector3(0f, 0.08f, 0f), new Vector3(0.3f, 0.16f, 0.3f), material);
            AddVisual(root.transform, "GrayboxLightMast", new Vector3(0f, 0.49f, 0f), new Vector3(0.1f, 0.68f, 0.1f), material);
            AddVisual(root.transform, "GrayboxLightHead", new Vector3(0f, 0.86f, 0f), new Vector3(0.28f, 0.16f, 0.28f), material);
        }

        private static void BuildRepairPoint(GameObject root, Material material)
        {
            AddCollider(root, new Vector3(0.78f, 0.76f, 0.78f), new Vector3(0f, 0.38f, 0f));
            if (material == null) return;
            AddVisual(root.transform, "GrayboxRepairToolbox", new Vector3(0f, 0.22f, 0f), new Vector3(0.68f, 0.4f, 0.56f), material);
            AddVisual(root.transform, "GrayboxRepairFrame", new Vector3(0f, 0.56f, 0f), new Vector3(0.52f, 0.08f, 0.42f), material);
            AddVisual(root.transform, "GrayboxRepairPost_A", new Vector3(-0.22f, 0.4f, 0f), new Vector3(0.07f, 0.72f, 0.07f), material);
            AddVisual(root.transform, "GrayboxRepairPost_B", new Vector3(0.22f, 0.4f, 0f), new Vector3(0.07f, 0.72f, 0.07f), material);
        }

        private static void BuildPreviewPrefab()
        {
            var root = new GameObject("TECH_GRAYBOX_S3_PlacementPreview");
            try
            {
                root.AddComponent<S3PlacementPreview>();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + "/S3_GRAYBOX_PlacementPreview.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void AddArtVisual(Transform parent, S3ModuleKind kind, string spriteKey)
        {
            var sprite = EnsureSpriteImported(spriteKey);
            var visual = new GameObject("ArtVisual");
            visual.transform.SetParent(parent, false);
            var renderer = visual.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.color = Color.white;
            visual.AddComponent<Aqua.Presentation.AquaBillboardSprite>();
            var bounds = sprite.bounds;
            var height = kind == S3ModuleKind.DeckPanel ? 2f : 1f;
            var scale = height / Mathf.Max(0.0001f, bounds.size.y);
            visual.transform.localScale = new Vector3(scale, scale, scale);
            visual.transform.localPosition = new Vector3(0f, -bounds.min.y * scale, 0f);
        }

        private static Sprite EnsureSpriteImported(string key)
        {
            var path = "Assets/Resources/AquaSprites/" + key + ".png";
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null) throw new InvalidOperationException("Could not import sprite: " + path);
            return sprite;
        }

        private static bool HasDedicatedArt(S3ModuleKind kind) => true;

        private static string ArtSpriteKey(S3ModuleKind kind) => kind switch
        {
            S3ModuleKind.DeckPanel => "build_deck_complete",
            S3ModuleKind.WallSegment => "build_wall_complete",
            S3ModuleKind.Storage => "facility_storage_basic_idle",
            S3ModuleKind.Purifier => "facility_purifier_basic_idle",
            S3ModuleKind.Campfire => "campfire_cooking_idle",
            S3ModuleKind.Workbench => "facility_workbench_basic_idle",
            S3ModuleKind.Lighting => "lighting_lamp_world",
            S3ModuleKind.RepairPoint => "repair_station",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };

        private static string PrefabPath(S3ModuleKind kind, string title) =>
            PrefabFolder + "/S3_" + title + ".prefab";

        private static void MigratePrefabPath(S3ModuleKind kind, string title, string newPath)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(newPath) != null) return;
            var oldPath = PrefabFolder + "/S3_GRAYBOX_" + title + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(oldPath) == null) return;
            var error = AssetDatabase.MoveAsset(oldPath, newPath);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException("Could not migrate S3 prefab: " + error);
        }

        private static GameObject CreateInteractionPoint(Transform parent)
        {
            var point = new GameObject("InteractionPoint");
            point.transform.SetParent(parent, false);
            point.transform.localPosition = new Vector3(0f, 0.05f, -0.55f);
            return point;
        }

        private static void AddCollider(GameObject root, Vector3 size, Vector3 center)
        {
            var collider = root.AddComponent<BoxCollider>();
            collider.size = size;
            collider.center = center;
        }

        private static void AddVisual(Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            if (material == null) return;
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = name;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = localPosition;
            visual.transform.localScale = localScale;
            UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static Material CreateMaterial(string name, Color color)
        {
            var path = ArtFolder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) throw new InvalidOperationException("No supported shader is available for S3 grayboxes.");
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static string KindName(S3ModuleKind kind)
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

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var separator = path.LastIndexOf('/');
            var parent = path.Substring(0, separator);
            var name = path.Substring(separator + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }

}
