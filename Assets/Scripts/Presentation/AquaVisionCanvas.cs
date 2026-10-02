using Aqua.S2;
using UnityEngine;
using UnityEngine.UI;

namespace Aqua.Presentation
{
    /// <summary>
    /// Presentation adapter for the S2 night/weather darkness mask. The gameplay-driven
    /// <see cref="S2VisionController"/> still samples visibility into its reusable texture and still
    /// owns the ambient/fog writes; this component only moves the DRAW of that texture off legacy
    /// IMGUI (which composited on top of the UGUI HUD, darkening the readouts) onto a Screen-Space
    /// overlay canvas layered below the HUD canvases (S2 HUD = 45, S1 HUD = 50) but above the world.
    /// Pure presentation: no gameplay, numbers, input, saves, collision or stage gates are touched.
    /// </summary>
    [RequireComponent(typeof(S2VisionController))]
    public sealed class AquaVisionCanvas : MonoBehaviour
    {
        private const int CanvasSortingOrder = 40;

        private S2VisionController vision;
        private Canvas canvas;
        private RawImage mask;

        private void Awake()
        {
            vision = GetComponent<S2VisionController>();
            BuildCanvas();
            if (vision != null) vision.ImguiSuppressed = true;
        }

        private void OnDestroy()
        {
            if (vision != null) vision.ImguiSuppressed = false;
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private void BuildCanvas()
        {
            var go = new GameObject(GetType().Name, typeof(RectTransform)) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;

            var maskGo = new GameObject("Mask", typeof(RectTransform));
            var rt = maskGo.GetComponent<RectTransform>();
            rt.SetParent(canvas.transform, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            mask = maskGo.AddComponent<RawImage>();
            mask.raycastTarget = false;
            mask.color = Color.white; // the darkness tint/alpha already lives in the texture
            mask.enabled = false;
        }

        private void LateUpdate()
        {
            if (mask == null || vision == null) return;
            var tex = vision.OverlayTexture;
            var show = tex != null && vision.Darkness > 0f;
            if (mask.enabled != show) mask.enabled = show;
            if (show && mask.texture != tex) mask.texture = tex;
        }
    }
}
