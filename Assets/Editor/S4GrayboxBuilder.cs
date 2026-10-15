using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aqua.S4;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.EditorTools
{
    /// <summary>
    /// Builds the independent S4-002 representative-route scene. All generated objects are
    /// explicitly marked Technical Graybox and are not final art assets.
    /// </summary>
    public static class S4GrayboxBuilder
    {
        private const string ScenePath = "Assets/Scenes/S4/S4RegionGraybox.unity";
        private const string DataPath = "Assets/Data/S4/S4RegionContent.json";
        private const string PrefabFolder = "Assets/Prefabs/S4";
        private const string ArtFolder = "Assets/Art/S4";
        private const string GrayboxMarkerScriptPath = "Assets/Scripts/S4/S4GrayboxPoi.cs";
        private const string TechnicalStatus = "Technical Graybox - not final art";

        private static readonly Vector2[] RegionOrigins =
        {
            new Vector2(0f, 0f),
            new Vector2(28f, 0f),
            new Vector2(0f, 25f),
            new Vector2(28f, 25f)
        };

        private static readonly Dictionary<S4GrayboxPoiKind, Color> PoiColors =
            new Dictionary<S4GrayboxPoiKind, Color>
            {
                { S4GrayboxPoiKind.Entry, new Color(0.10f, 0.86f, 0.95f) },
                { S4GrayboxPoiKind.OrdinaryResource, new Color(0.30f, 0.86f, 0.40f) },
                { S4GrayboxPoiKind.Danger, new Color(0.95f, 0.22f, 0.16f) },
                { S4GrayboxPoiKind.HighValue, new Color(1.00f, 0.70f, 0.10f) },
                { S4GrayboxPoiKind.Exit, new Color(0.32f, 0.50f, 1.00f) },
                { S4GrayboxPoiKind.Landmark, new Color(0.78f, 0.32f, 0.95f) }
            };

        [MenuItem("Aqua Apocalypse/S4/Build Region Technical Graybox")]
        public static void Build()
        {
            EnsureFolder("Assets/Scenes");
            EnsureFolder("Assets/Scenes/S4");
            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabFolder);
            EnsureFolder("Assets/Art");
            EnsureFolder(ArtFolder);

            EnsureGrayboxMarkerScriptImported();
            var database = LoadAndValidateContent();
            BuildMaterials();
            BuildPointPrefabs();
            BuildScene(database);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("S4-002 independent region technical graybox built: " + ScenePath +
                      " (Technical Graybox - not final art)");
        }

        private static S4RegionContentDatabase LoadAndValidateContent()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(DataPath);
            if (asset == null) throw new InvalidOperationException("Missing S4-001 content asset: " + DataPath);
            var database = JsonUtility.FromJson<S4RegionContentDatabase>(asset.text);
            var errors = S4RegionContentValidator.Validate(database);
            if (errors.Count > 0)
                throw new InvalidOperationException("S4-001 content validation failed: " + string.Join("; ", errors));
            return database;
        }

        private static void BuildMaterials()
        {
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Water", new Color(0.06f, 0.32f, 0.38f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Shallows", new Color(0.13f, 0.50f, 0.57f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Mangrove", new Color(0.18f, 0.39f, 0.22f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_GarbageCurrent", new Color(0.35f, 0.36f, 0.34f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_SkylineRuins", new Color(0.31f, 0.35f, 0.42f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_SafeRoute", new Color(0.24f, 0.82f, 0.76f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_HighValueRoute", new Color(0.94f, 0.46f, 0.10f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Reef", new Color(0.32f, 0.31f, 0.25f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Root", new Color(0.24f, 0.22f, 0.14f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Container", new Color(0.51f, 0.23f, 0.17f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Building", new Color(0.26f, 0.29f, 0.34f));
            CreateOrUpdateMaterial("S4_TECH_GRAYBOX_Label", new Color(0.93f, 0.96f, 0.92f));
            foreach (var pair in PoiColors)
                CreateOrUpdateMaterial("S4_TECH_GRAYBOX_POI_" + pair.Key, pair.Value);
        }

        private static void EnsureGrayboxMarkerScriptImported()
        {
            AssetDatabase.ImportAsset(GrayboxMarkerScriptPath, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if (AssetDatabase.LoadAssetAtPath<MonoScript>(GrayboxMarkerScriptPath) == null)
                throw new InvalidOperationException("S4 graybox marker script was not imported: " + GrayboxMarkerScriptPath);
        }

        private static void BuildPointPrefabs()
        {
            foreach (S4GrayboxPoiKind kind in Enum.GetValues(typeof(S4GrayboxPoiKind)))
            {
                var root = new GameObject("TECH_GRAYBOX_S4_POI_" + kind);
                try
                {
                    var marker = root.AddComponent<S4GrayboxPoi>();
                    if (marker == null)
                        throw new InvalidOperationException("Unity could not add S4GrayboxPoi to the prefab template.");
                    marker.Configure("template", "template", kind);
                    var material = RequireMaterial("S4_TECH_GRAYBOX_POI_" + kind);
                    BuildPoiVisual(root.transform, kind, material);
                    var path = PrefabFolder + "/S4_GRAYBOX_POI_" + kind + ".prefab";
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static void BuildScene(S4RegionContentDatabase database)
        {
            if (File.Exists(Path.Combine(Directory.GetCurrentDirectory(), ScenePath)))
                AssetDatabase.DeleteAsset(ScenePath);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("S4_002_TechnicalGraybox");
            var sceneMarker = root.AddComponent<S4GrayboxSceneMarker>();
            sceneMarker.Configure("S4-002-TECHNICAL-GRAYBOX", S4ContractVersion.InterfaceVersion, DataPath);

            CreateDirectionalLight(root.transform);
            var camera = CreateCamera(root.transform);
            CreateSceneTitle(root.transform, camera);

            for (var index = 0; index < database.regions.Length; index++)
            {
                var definition = database.regions[index];
                var origin = RegionOrigins[index];
                BuildRegion(root.transform, definition, origin, camera);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static void BuildRegion(Transform sceneRoot, S4RegionContentDefinition definition,
            Vector2 origin, Camera camera)
        {
            var regionRoot = new GameObject("S4_REGION_" + definition.id);
            regionRoot.transform.SetParent(sceneRoot, false);
            regionRoot.transform.localPosition = new Vector3(origin.x, 0f, origin.y);
            var regionMarker = regionRoot.AddComponent<S4GrayboxRegion>();
            regionMarker.Configure(definition);

            var groundMaterial = RequireMaterial(RegionMaterialName(definition.id));
            var water = CreateBlock(regionRoot.transform, "TECH_GRAYBOX_Water", new Vector3(0f, -0.35f, 0f),
                new Vector3(22f, 0.5f, 18f), RequireMaterial("S4_TECH_GRAYBOX_Water"), Vector3.zero);
            water.name = "TECH_GRAYBOX_RegionFloor";
            CreateBlock(regionRoot.transform, "TECH_GRAYBOX_RegionPad", new Vector3(0f, -0.08f, 0f),
                new Vector3(20.8f, 0.18f, 16.8f), groundMaterial, Vector3.zero);
            BuildRegionBorder(regionRoot.transform);
            BuildRegionThemeGeometry(regionRoot.transform, definition.id);

            var points = GetPointLayout(definition.id);
            var pointPrefabByKind = new Dictionary<S4GrayboxPoiKind, GameObject>();
            foreach (S4GrayboxPoiKind kind in Enum.GetValues(typeof(S4GrayboxPoiKind)))
                pointPrefabByKind[kind] = AssetDatabase.LoadAssetAtPath<GameObject>(
                    PrefabFolder + "/S4_GRAYBOX_POI_" + kind + ".prefab");

            var entry = SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.Entry],
                definition.id, definition.entryNodeId, S4GrayboxPoiKind.Entry, points.entry, camera,
                "入口\n" + definition.displayName);
            var ordinary = SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.OrdinaryResource],
                definition.id, definition.ordinaryNodeId, S4GrayboxPoiKind.OrdinaryResource, points.ordinary, camera,
                "普通资源");
            var danger = SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.Danger],
                definition.id, definition.dangerNodeId, S4GrayboxPoiKind.Danger, points.danger, camera,
                "危险点");
            var high = SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.HighValue],
                definition.id, definition.highValueNodeId, S4GrayboxPoiKind.HighValue, points.highValue, camera,
                "高价值点");
            var exit = SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.Exit],
                definition.id, definition.exitNodeId, S4GrayboxPoiKind.Exit, points.exit, camera,
                "撤离\n" + definition.exitNodeId.Split('.').Last());
            SpawnPoint(regionRoot.transform, pointPrefabByKind[S4GrayboxPoiKind.Landmark],
                definition.id, definition.stablePoiId + ".landmark", S4GrayboxPoiKind.Landmark, points.landmark, camera,
                "地标\n" + definition.stablePoiId, definition.stablePoiId);

            BuildRoute(regionRoot.transform, definition, "safe", definition.safeRouteId,
                new[] { points.entry, points.ordinary, points.exit }, RequireMaterial("S4_TECH_GRAYBOX_SafeRoute"));
            BuildRoute(regionRoot.transform, definition, "high_value", definition.highValueRouteId,
                new[] { points.entry, points.danger, points.highValue, points.landmark, points.exit },
                RequireMaterial("S4_TECH_GRAYBOX_HighValueRoute"));

            // Retain named references in the hierarchy for quick editor inspection.
            entry.name = "POI_ENTRY_" + definition.entryNodeId;
            ordinary.name = "POI_RESOURCE_" + definition.ordinaryNodeId;
            danger.name = "POI_DANGER_" + definition.dangerNodeId;
            high.name = "POI_HIGH_VALUE_" + definition.highValueNodeId;
            exit.name = "POI_EXIT_" + definition.exitNodeId;
        }

        private static GameObject SpawnPoint(Transform parent, GameObject prefab, string regionId,
            string nodeId, S4GrayboxPoiKind kind, Vector2 localPosition, Camera camera, string label,
            string stablePoiId = null)
        {
            if (prefab == null) throw new InvalidOperationException("Missing S4 graybox point prefab: " + kind);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            instance.transform.localPosition = new Vector3(localPosition.x, 0.18f, localPosition.y);
            instance.transform.localRotation = Quaternion.identity;
            var marker = instance.GetComponent<S4GrayboxPoi>();
            if (marker == null)
                throw new InvalidOperationException("S4 graybox prefab is missing S4GrayboxPoi: " + prefab.name);
            marker.Configure(regionId, nodeId, kind,
                kind == S4GrayboxPoiKind.Landmark ? (stablePoiId ?? string.Empty) : string.Empty);
            CreateLabel(instance.transform, label, camera);
            return instance;
        }

        private static void BuildRoute(Transform parent, S4RegionContentDefinition definition,
            string routeType, string routeId, IReadOnlyList<Vector2> points, Material material)
        {
            var routeRoot = new GameObject("ROUTE_" + routeType + "_" + routeId);
            routeRoot.transform.SetParent(parent, false);
            var marker = routeRoot.AddComponent<S4GrayboxRouteMarker>();
            marker.Configure(definition.id, routeId, routeType);
            for (var index = 0; index < points.Count - 1; index++)
            {
                var from = new Vector3(points[index].x, 0.04f, points[index].y);
                var to = new Vector3(points[index + 1].x, 0.04f, points[index + 1].y);
                var segment = CreateRouteSegment(routeRoot.transform, routeType + "_Segment_" + index,
                    from, to, material);
                segment.transform.SetSiblingIndex(index);
            }
        }

        private static GameObject CreateRouteSegment(Transform parent, string name, Vector3 from,
            Vector3 to, Material material)
        {
            var midpoint = (from + to) * 0.5f;
            var direction = to - from;
            var length = new Vector2(direction.x, direction.z).magnitude;
            var segment = CreateBlock(parent, name, midpoint,
                new Vector3(0.28f, 0.08f, Math.Max(0.1f, length)), material, Vector3.zero);
            segment.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
            return segment;
        }

        private static void BuildRegionBorder(Transform parent)
        {
            var material = RequireMaterial("S4_TECH_GRAYBOX_Label");
            CreateBlock(parent, "Border_N", new Vector3(0f, 0.02f, 8.25f), new Vector3(21f, 0.08f, 0.12f), material, Vector3.zero);
            CreateBlock(parent, "Border_S", new Vector3(0f, 0.02f, -8.25f), new Vector3(21f, 0.08f, 0.12f), material, Vector3.zero);
            CreateBlock(parent, "Border_W", new Vector3(-10.45f, 0.02f, 0f), new Vector3(0.12f, 0.08f, 16.5f), material, Vector3.zero);
            CreateBlock(parent, "Border_E", new Vector3(10.45f, 0.02f, 0f), new Vector3(0.12f, 0.08f, 16.5f), material, Vector3.zero);
        }

        private static void BuildRegionThemeGeometry(Transform parent, string regionId)
        {
            switch (regionId)
            {
                case S4RegionIds.Shallows:
                    BuildShallowsGeometry(parent);
                    break;
                case S4RegionIds.Mangrove:
                    BuildMangroveGeometry(parent);
                    break;
                case S4RegionIds.GarbageCurrent:
                    BuildGarbageGeometry(parent);
                    break;
                case S4RegionIds.SkylineRuins:
                    BuildSkylineGeometry(parent);
                    break;
            }
        }

        private static void BuildShallowsGeometry(Transform parent)
        {
            var reef = RequireMaterial("S4_TECH_GRAYBOX_Reef");
            for (var index = 0; index < 5; index++)
                CreateBlock(parent, "Reef_Ridge_" + index, new Vector3(-1.2f + index * 0.8f, 0.18f, 0.2f + index * 0.35f),
                    new Vector3(0.65f, 0.42f, 1.2f), reef, new Vector3(0f, index * 13f, 0f));
            var barge = RequireMaterial("S4_TECH_GRAYBOX_Container");
            CreateBlock(parent, "Half_Sunken_Barge_Hull", new Vector3(5.4f, 0.35f, 4.4f),
                new Vector3(4.0f, 0.7f, 1.5f), barge, new Vector3(0f, -12f, 0f));
            CreateBlock(parent, "Half_Sunken_Barge_Crane", new Vector3(6.5f, 1.5f, 4.8f),
                new Vector3(0.25f, 3.0f, 0.25f), barge, new Vector3(0f, 0f, 18f));
        }

        private static void BuildMangroveGeometry(Transform parent)
        {
            var root = RequireMaterial("S4_TECH_GRAYBOX_Root");
            for (var index = 0; index < 7; index++)
            {
                var x = -5.5f + index * 1.55f;
                CreateBlock(parent, "Root_Gate_" + index, new Vector3(x, 0.7f, -0.3f + (index % 2) * 1.1f),
                    new Vector3(0.28f, 1.4f, 2.4f), root, new Vector3(0f, (index % 2) * 22f, 0f));
            }
            var camp = RequireMaterial("S4_TECH_GRAYBOX_Container");
            CreateBlock(parent, "Waterproof_Camp", new Vector3(4.0f, 0.45f, 4.2f), new Vector3(2.8f, 0.9f, 1.8f), camp, Vector3.zero);
            CreateBlock(parent, "Camp_Flag", new Vector3(5.4f, 1.8f, 4.2f), new Vector3(0.15f, 3.6f, 0.15f), camp, Vector3.zero);
        }

        private static void BuildGarbageGeometry(Transform parent)
        {
            var container = RequireMaterial("S4_TECH_GRAYBOX_Container");
            for (var index = 0; index < 5; index++)
            {
                var x = -5.5f + index * 2.5f;
                CreateBlock(parent, "Floating_Container_" + index, new Vector3(x, 0.45f, 1.4f + (index % 2) * 1.1f),
                    new Vector3(2.0f, 0.9f, 1.2f), container, new Vector3(0f, index * 9f, 0f));
            }
            var current = RequireMaterial("S4_TECH_GRAYBOX_HighValueRoute");
            for (var index = 0; index < 3; index++)
                CreateBlock(parent, "Current_Arrow_" + index, new Vector3(-1.0f + index * 1.5f, 0.12f, -0.9f),
                    new Vector3(0.9f, 0.08f, 0.18f), current, Vector3.zero);
            CreateBlock(parent, "Broken_Container_Bridge", new Vector3(5.2f, 0.75f, 4.1f),
                new Vector3(4.2f, 1.5f, 1.5f), container, new Vector3(0f, 8f, 0f));
            CreateBlock(parent, "Red_Signal", new Vector3(6.9f, 1.5f, 4.8f), new Vector3(0.18f, 3.0f, 0.18f),
                RequireMaterial("S4_TECH_GRAYBOX_POI_Danger"), Vector3.zero);
        }

        private static void BuildSkylineGeometry(Transform parent)
        {
            var building = RequireMaterial("S4_TECH_GRAYBOX_Building");
            CreateBlock(parent, "Leaning_Building_A", new Vector3(-5.7f, 2.4f, 2.9f), new Vector3(2.8f, 4.8f, 2.8f),
                building, new Vector3(0f, -10f, -4f));
            CreateBlock(parent, "Leaning_Building_B", new Vector3(-1.8f, 3.0f, 5.0f), new Vector3(2.6f, 6.0f, 2.6f),
                building, new Vector3(0f, 12f, 5f));
            CreateBlock(parent, "Elevated_Skybridge", new Vector3(4.5f, 1.3f, 4.5f), new Vector3(5.4f, 0.45f, 1.1f),
                building, new Vector3(0f, -6f, 0f));
            CreateBlock(parent, "Red_Wind_Vane", new Vector3(6.6f, 2.2f, 5.2f), new Vector3(0.18f, 4.4f, 0.18f),
                RequireMaterial("S4_TECH_GRAYBOX_POI_Landmark"), Vector3.zero);
        }

        private static PointLayout GetPointLayout(string regionId)
        {
            switch (regionId)
            {
                case S4RegionIds.Shallows:
                    return new PointLayout(new Vector2(-8f, -5.4f), new Vector2(-3.5f, -3.0f),
                        new Vector2(0.2f, 0.7f), new Vector2(5.0f, 3.7f), new Vector2(6.4f, 5.4f), new Vector2(8f, -5.4f));
                case S4RegionIds.Mangrove:
                    return new PointLayout(new Vector2(-8f, -5.4f), new Vector2(-3.4f, -3.0f),
                        new Vector2(0.0f, 0.7f), new Vector2(4.3f, 3.6f), new Vector2(5.7f, 5.1f), new Vector2(8f, -5.4f));
                case S4RegionIds.GarbageCurrent:
                    return new PointLayout(new Vector2(-8f, -5.4f), new Vector2(-4.2f, -2.8f),
                        new Vector2(0.0f, 0.7f), new Vector2(4.3f, 3.6f), new Vector2(5.8f, 5.1f), new Vector2(8f, -5.4f));
                case S4RegionIds.SkylineRuins:
                    return new PointLayout(new Vector2(-8f, -5.4f), new Vector2(-4.0f, -2.8f),
                        new Vector2(0.0f, 0.7f), new Vector2(4.3f, 3.6f), new Vector2(5.8f, 5.1f), new Vector2(8f, -5.4f));
                default: throw new ArgumentOutOfRangeException(nameof(regionId), regionId, null);
            }
        }

        private static void BuildPoiVisual(Transform parent, S4GrayboxPoiKind kind, Material material)
        {
            switch (kind)
            {
                case S4GrayboxPoiKind.Entry:
                case S4GrayboxPoiKind.Exit:
                    CreateBlock(parent, "Marker_Pad", new Vector3(0f, -0.12f, 0f), new Vector3(1.1f, 0.16f, 1.1f), material, Vector3.zero);
                    CreateBlock(parent, "Marker_Pole", new Vector3(0f, 0.8f, 0f), new Vector3(0.16f, 1.6f, 0.16f), material, Vector3.zero);
                    break;
                case S4GrayboxPoiKind.OrdinaryResource:
                    CreateBlock(parent, "Resource_Crate", new Vector3(0f, 0.35f, 0f), new Vector3(0.8f, 0.7f, 0.8f), material, Vector3.zero);
                    break;
                case S4GrayboxPoiKind.Danger:
                    CreateBlock(parent, "Danger_Pylon", new Vector3(0f, 0.65f, 0f), new Vector3(0.35f, 1.3f, 0.35f), material, Vector3.zero);
                    break;
                case S4GrayboxPoiKind.HighValue:
                    CreateBlock(parent, "HighValue_Crate", new Vector3(0f, 0.45f, 0f), new Vector3(1.0f, 0.9f, 1.0f), material, Vector3.zero);
                    CreateBlock(parent, "HighValue_Top", new Vector3(0f, 0.98f, 0f), new Vector3(1.12f, 0.10f, 1.12f), material, Vector3.zero);
                    break;
                case S4GrayboxPoiKind.Landmark:
                    CreateBlock(parent, "Landmark_Pillar", new Vector3(0f, 1.1f, 0f), new Vector3(0.4f, 2.2f, 0.4f), material, Vector3.zero);
                    CreateBlock(parent, "Landmark_Cap", new Vector3(0f, 2.25f, 0f), new Vector3(0.9f, 0.18f, 0.9f), material, Vector3.zero);
                    break;
            }
        }

        private static GameObject CreateBlock(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Material material, Vector3 rotationEuler)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetParent(parent, false);
            block.transform.localPosition = localPosition;
            block.transform.localRotation = Quaternion.Euler(rotationEuler);
            block.transform.localScale = localScale;
            var renderer = block.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            return block;
        }

        private static void CreateDirectionalLight(Transform parent)
        {
            var lightObject = new GameObject("S4_GRAYBOX_Sun");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1f, 0.94f, 0.82f);
        }

        private static Camera CreateCamera(Transform parent)
        {
            var cameraObject = new GameObject("S4_GRAYBOX_Camera");
            cameraObject.transform.SetParent(parent, false);
            cameraObject.transform.position = new Vector3(14f, 48f, -45f);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 25f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.07f, 0.10f);
            camera.transform.LookAt(new Vector3(14f, 0f, 12f));
            return camera;
        }

        private static void CreateSceneTitle(Transform parent, Camera camera)
        {
            var title = new GameObject("S4_GRAYBOX_Title");
            title.transform.SetParent(parent, false);
            title.transform.position = new Vector3(14f, 0.4f, 38f);
            var text = title.AddComponent<TextMesh>();
            text.text = "S4-002  四区域技术灰盒  |  TECHNICAL GRAYBOX - NOT FINAL ART";
            text.characterSize = 0.45f;
            text.fontSize = 48;
            text.anchor = TextAnchor.MiddleCenter;
            text.color = RequireMaterial("S4_TECH_GRAYBOX_Label").color;
            title.transform.rotation = Quaternion.LookRotation(camera.transform.position - title.transform.position);
        }

        private static void CreateLabel(Transform parent, string label, Camera camera)
        {
            var labelObject = new GameObject("Graybox_Label");
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            var text = labelObject.AddComponent<TextMesh>();
            text.text = label;
            text.characterSize = 0.22f;
            text.fontSize = 28;
            text.anchor = TextAnchor.MiddleCenter;
            text.color = RequireMaterial("S4_TECH_GRAYBOX_Label").color;
            labelObject.transform.rotation = Quaternion.LookRotation(camera.transform.position - labelObject.transform.position);
        }

        private static Material CreateOrUpdateMaterial(string name, Color color)
        {
            var path = ArtFolder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) throw new InvalidOperationException("No compatible material shader found.");
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
            }
            material.color = color;
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material RequireMaterial(string name)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(ArtFolder + "/" + name + ".mat");
            if (material == null) throw new InvalidOperationException("Missing S4 graybox material: " + name);
            return material;
        }

        private static string RegionMaterialName(string regionId)
        {
            switch (regionId)
            {
                case S4RegionIds.Shallows: return "S4_TECH_GRAYBOX_Shallows";
                case S4RegionIds.Mangrove: return "S4_TECH_GRAYBOX_Mangrove";
                case S4RegionIds.GarbageCurrent: return "S4_TECH_GRAYBOX_GarbageCurrent";
                case S4RegionIds.SkylineRuins: return "S4_TECH_GRAYBOX_SkylineRuins";
                default: throw new ArgumentOutOfRangeException(nameof(regionId), regionId, null);
            }
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var name = Path.GetFileName(path);
            if (!string.IsNullOrWhiteSpace(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }

        private readonly struct PointLayout
        {
            public readonly Vector2 entry;
            public readonly Vector2 ordinary;
            public readonly Vector2 danger;
            public readonly Vector2 highValue;
            public readonly Vector2 landmark;
            public readonly Vector2 exit;

            public PointLayout(Vector2 entry, Vector2 ordinary, Vector2 danger, Vector2 highValue,
                Vector2 landmark, Vector2 exit)
            {
                this.entry = entry;
                this.ordinary = ordinary;
                this.danger = danger;
                this.highValue = highValue;
                this.landmark = landmark;
                this.exit = exit;
            }
        }
    }
}
