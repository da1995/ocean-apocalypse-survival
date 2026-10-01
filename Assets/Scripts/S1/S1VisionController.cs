using Aqua.Core;
using Aqua.Player;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>S1 world-distance night visibility. S2 owns its own weather/vision presentation.</summary>
    public sealed class S1VisionController : MonoBehaviour
    {
        private const int TextureSize = 96;
        private readonly Color32[] pixels = new Color32[TextureSize * TextureSize];
        private S1GameManager manager;
        private S0PlayerController player;
        private Camera cameraView;
        private Transform raft;
        private S1ConfigData config;
        private Texture2D overlay;
        private Light baseLamp;
        public float NightDarkness { get; private set; }
        public bool BaseLightActive => manager != null && manager.IsNight && manager.HasFacility("workbench_basic");
        public float EffectivePlayerRadius => config == null || manager == null ? 0f : manager.IsNight ? config.nightVisionRadius : config.dayVisionRadius;

        public void Configure(S1GameManager owner, S0PlayerController actor, Camera camera,
            Transform baseAnchor, S1ConfigData data)
        {
            manager = owner; player = actor; cameraView = camera; raft = baseAnchor; config = data;
            enabled = S1StageOptions.OnlyS1;
            if (!enabled || overlay != null) return;
            overlay = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
            { name = "S1_NightVisibility", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var lamp = new GameObject("S1_WorkbenchBaseLamp");
            lamp.transform.SetParent(transform, false);
            baseLamp = lamp.AddComponent<Light>();
            baseLamp.type = LightType.Point; baseLamp.color = new Color(1f, 0.78f, 0.42f);
            baseLamp.range = config.lightVisionRadius; baseLamp.intensity = 3f;
            baseLamp.shadows = LightShadows.None; baseLamp.enabled = false;
        }

        private void LateUpdate()
        {
            if (manager == null || player == null || cameraView == null || raft == null || overlay == null ||
                manager.IsPaused || S0WorldState.Current != GameStateId.Gameplay) return;
            NightDarkness = Mathf.MoveTowards(NightDarkness, manager.IsNight ? 0.96f : 0f, Time.deltaTime * 0.4f);
            baseLamp.enabled = BaseLightActive;
            baseLamp.transform.position = raft.position + Vector3.up * 2.3f;
            if (NightDarkness <= 0f) return;
            var origin = Ground(0f, 0f);
            var horizontal = Ground(1f, 0f) - origin;
            var vertical = Ground(0f, 1f) - origin;
            var playerPosition = player.Position;
            var basePosition = raft.position;
            var night = manager.IsNight;
            var illuminated = BaseLightActive;
            for (var y = 0; y < TextureSize; y++)
                for (var x = 0; x < TextureSize; x++)
                {
                    var world = origin + horizontal * ((x + 0.5f) / TextureSize) + vertical * ((y + 0.5f) / TextureSize);
                    var shade = SampleOcclusion(world, playerPosition, basePosition, night, illuminated, config);
                    pixels[y * TextureSize + x] = new Color32(3, 7, 15, (byte)(255f * NightDarkness * shade));
                }
            overlay.SetPixels32(pixels);
            overlay.Apply(false);
        }

        public static float SampleOcclusion(Vector3 world, Vector3 playerPosition, Vector3 basePosition,
            bool night, bool baseLightActive, S1ConfigData data)
        {
            var radius = night ? data.nightVisionRadius : data.dayVisionRadius;
            var shade = Edge(FlatDistance(world, playerPosition), radius);
            if (night && baseLightActive)
                shade = Mathf.Min(shade, Edge(FlatDistance(world, basePosition), data.lightVisionRadius));
            return shade;
        }

        private static float FlatDistance(Vector3 a, Vector3 b) =>
            Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        private static float Edge(float distance, float radius) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius * 0.75f, radius, distance));
        private Vector3 Ground(float x, float y)
        {
            var ray = cameraView.ViewportPointToRay(new Vector3(x, y, 0f));
            var plane = new Plane(Vector3.up, player.Position);
            return plane.Raycast(ray, out var distance) ? ray.GetPoint(distance) : player.Position;
        }

        private void OnGUI()
        {
            if (!enabled || overlay == null || NightDarkness <= 0f || Event.current.type != EventType.Repaint) return;
            var depth = GUI.depth;
            var color = GUI.color;
            GUI.depth = 100; GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), overlay);
            GUI.color = color; GUI.depth = depth;
        }

        private void OnDisable()
        {
            if (baseLamp != null) baseLamp.enabled = false;
        }

        private void OnDestroy()
        {
            if (overlay != null) Destroy(overlay);
            if (baseLamp != null) Destroy(baseLamp.gameObject);
        }
    }
}
