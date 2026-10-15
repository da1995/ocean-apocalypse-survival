using Aqua.Core;
using Aqua.Player;
using Aqua.S1;
using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>World-space visibility sampled into one reusable mask, drawn behind the HUD.</summary>
    public sealed class S2VisionController : MonoBehaviour
    {
        private const int Size = 96;
        private S1GameManager manager;
        private S0PlayerController player;
        private Camera cameraView;
        private S2WeatherController weather;
        private S2VisionConfig cfg;
        private Texture2D overlay;
        private readonly Color32[] pixels = new Color32[Size * Size];
        private readonly List<S1BaseVisionLight> baseLights = new List<S1BaseVisionLight>();
        private Color originalAmbient, originalFogColor;
        private bool originalFog;
        private FogMode originalFogMode;
        private float originalFogDensity;
        public float Darkness { get; private set; }
        /// <summary>Set true by the presentation vision canvas so the legacy IMGUI mask stops drawing
        /// over the UGUI HUD; the mask texture and darkness maths below stay fully gameplay-driven.</summary>
        public bool ImguiSuppressed { get; set; }
        /// <summary>The live darkness mask, exposed read-only for the presentation canvas to display.</summary>
        public Texture2D OverlayTexture => overlay;
        public void Configure(S1GameManager owner, S0PlayerController actor, Camera camera, S2WeatherController conditions, S2VisionConfig config)
        {
            manager = owner; player = actor; cameraView = camera; weather = conditions; cfg = config;
            originalAmbient = RenderSettings.ambientLight; originalFog = RenderSettings.fog; originalFogMode = RenderSettings.fogMode;
            originalFogDensity = RenderSettings.fogDensity; originalFogColor = RenderSettings.fogColor;
            overlay = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        }
        private void LateUpdate()
        {
            if (overlay == null || cameraView == null || S0WorldState.Current != GameStateId.Gameplay || manager.IsPaused) return;
            var target = manager.IsNight ? cfg.maxDarkness : weather.IsRaining ? 0.65f : weather.IsWarning ? 0.2f : 0f;
            Darkness = Mathf.MoveTowards(Darkness, target, Time.deltaTime * 0.25f);
            RenderSettings.ambientLight = Color.Lerp(originalAmbient, new Color(0.36f, 0.39f, 0.46f), Darkness);
            RenderSettings.fog = weather.IsRaining; RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogColor = new Color(0.35f, 0.4f, 0.47f); RenderSettings.fogDensity = weather.IsRaining ? 0.025f : 0f;
            if (Darkness <= 0f) return;
            var radius = manager.IsNight ? cfg.nightRadius : weather.IsRaining ? cfg.rainRadius : cfg.dayRadius;
            var origin = Ground(0f, 0f); var right = Ground(1f, 0f) - origin; var up = Ground(0f, 1f) - origin;
            var position = player.Position;
            baseLights.Clear();
            manager.BaseExtension?.CollectVisionLights(baseLights);
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    var world = origin + right * ((x + 0.5f) / Size) + up * ((y + 0.5f) / Size);
                    var shade = Edge(Vector2.Distance(new Vector2(world.x, world.z), new Vector2(position.x, position.z)), radius);
                    foreach (var fire in S2Campfire.All)
                        if (fire != null) shade = Mathf.Min(shade, Edge(Vector2.Distance(new Vector2(world.x, world.z), new Vector2(fire.transform.position.x, fire.transform.position.z)), cfg.fireRadius));
                    foreach (var light in baseLights)
                        shade = Mathf.Min(shade, Edge(Vector2.Distance(new Vector2(world.x, world.z), new Vector2(light.Position.x, light.Position.z)), light.Radius));
                    pixels[y * Size + x] = new Color32(4, 9, 20, (byte)(255f * Darkness * shade));
                }
            overlay.SetPixels32(pixels); overlay.Apply(false);
        }
        private static float Edge(float distance, float radius) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius * 0.65f, radius, distance));
        private Vector3 Ground(float x, float y)
        {
            var ray = cameraView.ViewportPointToRay(new Vector3(x, y, 0f));
            var plane = new Plane(Vector3.up, new Vector3(0f, player.Position.y, 0f));
            return plane.Raycast(ray, out var d) ? ray.GetPoint(d) : player.Position;
        }
        private void OnGUI()
        {
            if (ImguiSuppressed) return;
            if (overlay == null || Darkness <= 0f || Event.current.type != EventType.Repaint) return;
            GUI.depth = 100; GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), overlay);
        }
        private void OnDestroy()
        {
            if (overlay == null) return;
            Destroy(overlay); RenderSettings.ambientLight = originalAmbient; RenderSettings.fog = originalFog;
            RenderSettings.fogColor = originalFogColor; RenderSettings.fogMode = originalFogMode; RenderSettings.fogDensity = originalFogDensity;
        }
    }
}
