using System;
using System.Linq;
using Aqua.S4;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Aqua.EditorTools
{
    public static class S4ShallowsHazardGrayboxBuilder
    {
        private const string SourceScene = "Assets/Scenes/S4/S4RegionGraybox.unity";
        private const string OutputScene = "Assets/Scenes/S4/S4ShallowsHazardGraybox.unity";
        [MenuItem("Aqua Apocalypse/S4/Build Shallows Hazard Technical Graybox")]
        public static void Build()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var data = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S4/S4ShallowsHazard.json");
            var contentData = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S4/S4RegionContent.json");
            var controls = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions");
            if (data == null || contentData == null || controls == null) throw new InvalidOperationException("Missing hazard data/input asset.");
            var definition = JsonUtility.FromJson<S4TideHazardDefinition>(data.text);
            var content = JsonUtility.FromJson<S4RegionContentDatabase>(contentData.text);
            if (definition == null || content == null || S4RegionContentValidator.Validate(content).Count != 0 || definition.Validate(content).Count != 0) throw new InvalidOperationException("Invalid S4-003 data.");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
            var sourceRegion = source.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<S4GrayboxRegion>(true))
                .Single(region => region.RegionId == S4RegionIds.Shallows);
            var regionObject = Object.Instantiate(sourceRegion.gameObject);
            SceneManager.MoveGameObjectToScene(regionObject, scene);
            regionObject.transform.position = Vector3.zero;
            var regionCopy = regionObject.GetComponent<S4GrayboxRegion>();
            EditorSceneManager.CloseScene(source, true); // Never save/rebuild the S4-002 scene.
            SceneManager.SetActiveScene(scene);
            var root = new GameObject("S4-003_TECHNICAL_GRAYBOX_not_final_art");
            root.AddComponent<S4GrayboxSceneMarker>().Configure("S4-003-SHALLOWS-HAZARD-TECHNICAL-GRAYBOX",
                S4ContractVersion.InterfaceVersion, "Assets/Data/S4/S4RegionContent.json");
            regionObject.transform.SetParent(root.transform, true);
            var camera = new GameObject("S4_TECH_OrthographicCamera").AddComponent<Camera>();
            camera.tag = "MainCamera"; camera.orthographic = true; camera.orthographicSize = 14.5f;
            camera.transform.position = new Vector3(18f, 24f, -22f);
            camera.transform.LookAt(new Vector3(0f, 0f, 0f));
            camera.backgroundColor = new Color(0.04f, 0.18f, 0.22f);
            camera.gameObject.AddComponent<AudioListener>();
            var light = new GameObject("S4_TECH_Light").AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.3f; light.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            // POI/route markers are not physical walls. Preserve actual reef/barge collision in the copied scene.
            foreach (var collider in regionCopy.GetComponentsInChildren<Collider>(true))
                if (collider.GetComponentInParent<S4GrayboxPoi>() != null ||
                    collider.GetComponentInParent<S4GrayboxRouteMarker>() != null || collider.name.StartsWith("Border_"))
                    collider.enabled = false;
            foreach (var text in regionCopy.GetComponentsInChildren<TextMesh>(true))
                text.transform.rotation = Quaternion.LookRotation(camera.transform.position - text.transform.position);
            var actorObject = new GameObject("S4_TECH_TestHull_not_production_boat");
            actorObject.transform.SetParent(root.transform, false);
            var motor = actorObject.AddComponent<CharacterController>();
            motor.height = 0.7f; motor.radius = 0.28f; motor.center = new Vector3(0f, 0.35f, 0f);
            motor.stepOffset = 0.12f; motor.minMoveDistance = 0f;
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "S4_TECH_TestHull_Visual_not_final_art";
            visual.transform.SetParent(actorObject.transform, false);
            visual.transform.localPosition = new Vector3(0f, 0.36f, 0f);
            visual.transform.localScale = new Vector3(0.55f, 0.28f, 0.9f);
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/S4/S4_TECH_GRAYBOX_POI_Entry.mat");
            foreach (var poi in regionCopy.GetComponentsInChildren<S4GrayboxPoi>(true))
                if (poi.NodeId == definition.dangerNodeId || poi.NodeId == definition.highValueNodeId)
                    CreateDangerRing(root.transform, poi.transform.position, definition.dangerRadius);
            var controller = root.AddComponent<S4ShallowsHazardGrayboxController>();
            if (controller == null) throw new InvalidOperationException("Hazard controller script is not serializable.");
            controller.Configure(data, contentData, controls, regionCopy, motor, camera);
            if (!EditorSceneManager.SaveScene(scene, OutputScene)) throw new InvalidOperationException("Failed to save technical scene.");
            AssetDatabase.SaveAssets();
            Debug.Log("S4-003 technical tide hazard scene built: " + OutputScene + " (Technical Graybox - not final art)");
        }
        private static void CreateDangerRing(Transform parent, Vector3 center, float radius)
        {
            var ring = new GameObject("S4_TECH_DangerRing_not_final_art").AddComponent<LineRenderer>();
            ring.transform.SetParent(parent, false); ring.loop = true; ring.useWorldSpace = true;
            ring.positionCount = 48; ring.startWidth = ring.endWidth = 0.07f;
            ring.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/S4/S4_TECH_GRAYBOX_POI_Danger.mat");
            for (var index = 0; index < ring.positionCount; index++)
            {
                var angle = 2f * Mathf.PI * index / ring.positionCount;
                ring.SetPosition(index, new Vector3(center.x + Mathf.Cos(angle) * radius, 0.16f, center.z + Mathf.Sin(angle) * radius));
            }
        }
    }
}
