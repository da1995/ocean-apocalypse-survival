using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Aqua.Presentation
{
    /// <summary>
    /// Shared Screen-Space-Overlay UGUI renderer for the legacy IMGUI HUDs. Owns a pooled set of
    /// Text/Image widgets, a CJK dynamic font and — critically — a one-time font-atlas prewarm so a
    /// status string that introduces new glyphs mid-combat never triggers an atlas rebuild spike that
    /// would shift the frame-quantised, deterministic acceptance combat. Subclasses only describe which
    /// controller they mirror, the glyphs they can show and how to draw a frame. Pure presentation:
    /// every input path and gameplay write stays in the gameplay controller.
    /// </summary>
    public abstract class AquaCanvasHud : MonoBehaviour
    {
        protected static readonly Color TextColor = new Color(0.93f, 0.97f, 0.95f);
        protected static readonly Color AccentColor = new Color(0.55f, 0.90f, 0.82f);
        protected static readonly Color NightColor = new Color(1f, 0.76f, 0.42f);
        protected static readonly Color PanelColor = new Color(0.03f, 0.09f, 0.13f, 0.82f);
        protected static readonly Color ButtonColor = new Color(0.11f, 0.18f, 0.21f, 0.92f);
        protected static readonly Color ButtonSelected = new Color(0.17f, 0.30f, 0.33f, 0.96f);
        protected static readonly Color DisabledText = new Color(0.55f, 0.60f, 0.58f);

        private static readonly int[] PrewarmSizes = { 14, 15, 16, 17, 21, 22 };

        protected Font font;
        private Canvas canvas;
        private RectTransform root;
        private RectTransform panelLayer;
        private RectTransform textLayer;
        private readonly List<Text> textPool = new List<Text>();
        private readonly List<Image> imagePool = new List<Image>();
        private int textCursor;
        private int imageCursor;

        /// <summary>Every CJK glyph this HUD can ever display, requested up front at every draw size.</summary>
        protected abstract string PrewarmGlyphs { get; }

        /// <summary>Draw order: higher is nearer the viewer. The S1 base HUD sits above the S2 overlay.</summary>
        protected virtual int CanvasSortingOrder => 50;

        protected virtual void Awake()
        {
            font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Arial Unicode MS", "Noto Sans CJK SC", "Arial" }, 16)
                ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Prewarm();
            BuildCanvas();
            OnReady();
        }

        protected virtual void OnDestroy()
        {
            OnTeardown();
            if (canvas != null) Destroy(canvas.gameObject);
        }

        /// <summary>Grab the mirrored controller and set its ImguiSuppressed flag true.</summary>
        protected abstract void OnReady();

        /// <summary>Restore the controller's IMGUI pass when this renderer is torn down.</summary>
        protected abstract void OnTeardown();

        /// <summary>Return false in a frame where nothing should be drawn (e.g. manager not ready yet).</summary>
        protected abstract bool TryDraw();

        private void Prewarm()
        {
            if (font == null) return;
            var ascii = new char[95];
            for (var i = 0; i < ascii.Length; i++) ascii[i] = (char)(32 + i);
            var basic = new string(ascii);
            var glyphs = PrewarmGlyphs ?? string.Empty;
            foreach (var size in PrewarmSizes)
            {
                font.RequestCharactersInTexture(basic, size);
                if (glyphs.Length > 0) font.RequestCharactersInTexture(glyphs, size);
            }
        }

        private void BuildCanvas()
        {
            var go = new GameObject(GetType().Name, typeof(RectTransform)) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; // 1:1 with screen pixels, matching IMGUI
            scaler.scaleFactor = 1f;
            root = canvas.GetComponent<RectTransform>();
            panelLayer = NewLayer("Panels");
            textLayer = NewLayer("Texts"); // created last so all text draws above all panels
        }

        private RectTransform NewLayer(string layerName)
        {
            var go = new GameObject(layerName, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(root, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        private void LateUpdate()
        {
            textCursor = 0;
            imageCursor = 0;
            TryDraw();
            for (var i = textCursor; i < textPool.Count; i++) textPool[i].gameObject.SetActive(false);
            for (var i = imageCursor; i < imagePool.Count; i++) imagePool[i].gameObject.SetActive(false);
        }

        protected void Label(Rect rect, string text, int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            var label = NextText();
            Place(label.rectTransform, rect);
            // Only assign changed properties: each setter dirties the Text mesh, and re-dirtying unchanged
            // labels every frame is steady per-frame cost the combat timing can do without.
            if (label.text != text) label.text = text;
            if (label.fontSize != size) label.fontSize = size;
            if (label.color != color) label.color = color;
            if (label.alignment != anchor) label.alignment = anchor;
        }

        protected void Panel(Rect rect, Color color)
        {
            var image = NextImage();
            Place(image.rectTransform, rect);
            if (image.color != color) image.color = color;
        }

        protected void Button(Rect rect, string label, bool enabled = true, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            if (rect.width <= 0f) return;
            Panel(rect, ButtonColor);
            Label(rect, label, 14, enabled ? TextColor : DisabledText, anchor);
        }

        private static void Place(RectTransform rt, Rect rect)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(rect.width, rect.height);
            rt.anchoredPosition = new Vector2(rect.x, -rect.y);
            rt.gameObject.SetActive(true);
        }

        private Text NextText()
        {
            if (textCursor < textPool.Count) return textPool[textCursor++];
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(textLayer, false);
            var text = go.AddComponent<Text>();
            text.raycastTarget = false;
            // Invariant across the label's life, so they are set once here instead of every frame.
            text.font = font;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            textPool.Add(text);
            textCursor++;
            return text;
        }

        private Image NextImage()
        {
            if (imageCursor < imagePool.Count) return imagePool[imageCursor++];
            var go = new GameObject("Panel", typeof(RectTransform));
            go.transform.SetParent(panelLayer, false);
            var image = go.AddComponent<Image>();
            image.raycastTarget = false;
            imagePool.Add(image);
            imageCursor++;
            return image;
        }
    }
}
