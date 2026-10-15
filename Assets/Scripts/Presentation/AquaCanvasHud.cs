using System.Collections.Generic;
using Aqua.Core;
using UnityEngine;
using UnityEngine.InputSystem;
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
        protected static readonly Color TextColor = AquaArt.Hex(0xE3E4D9);
        protected static readonly Color AccentColor = AquaArt.Hex(0xD6A84B);
        protected static readonly Color NightColor = new Color(1f, 0.76f, 0.42f);
        protected static readonly Color PanelColor = AquaArt.Hex(0x15212A);
        protected static readonly Color ButtonColor = AquaArt.Hex(0x202C34);
        protected static readonly Color ButtonSelected = AquaArt.Hex(0x354747);
        protected static readonly Color DisabledText = AquaArt.Hex(0xABB7B4);

        private static readonly int[] PrewarmSizes = { 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24 };

        protected Font font;
        private Canvas canvas;
        private RectTransform root;
        private RectTransform panelLayer;
        private RectTransform textLayer;
        private readonly List<Text> textPool = new List<Text>();
        private readonly List<Image> imagePool = new List<Image>();
        private int textCursor;
        private int imageCursor;
        private Rect tooltipSource;
        private string tooltipText;

        /// <summary>Every CJK glyph this HUD can ever display, requested up front at every draw size.</summary>
        protected abstract string PrewarmGlyphs { get; }

        /// <summary>Draw order: higher is nearer the viewer. The S1 base HUD sits above the S2 overlay.</summary>
        protected virtual int CanvasSortingOrder => 50;

        protected virtual void Awake()
        {
            font = AquaCjkFont.Create(16)
                ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Prewarm();
            BuildCanvas();
            OnReady();
        }

        protected virtual void OnDestroy()
        {
            OnTeardown();
            if (canvas != null) Destroy(canvas.gameObject);
            AquaCjkFont.Release(font);
        }

        protected virtual void OnDisable()
        {
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        protected virtual void OnEnable()
        {
            if (canvas != null) canvas.gameObject.SetActive(true);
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
            var glyphs = (PrewarmGlyphs ?? string.Empty) + AquaPlayerText.PrewarmGlyphs;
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
            tooltipSource = default;
            tooltipText = null;
            TryDraw();
            if (!string.IsNullOrEmpty(tooltipText) && Mouse.current != null)
            {
                var pointer = Mouse.current.position.ReadValue();
                var guiPoint = new Vector2(pointer.x, Screen.height - pointer.y);
                if (tooltipSource.Contains(guiPoint))
                {
                    var width = Mathf.Clamp(tooltipText.Length * 14f + 28f, 150f, 310f);
                    var height = tooltipText.Length > 20 ? 60f : 34f;
                    var x = Mathf.Clamp(guiPoint.x + 14f, 8f, Screen.width - width - 8f);
                    var y = Mathf.Clamp(guiPoint.y - height - 10f, 8f, Screen.height - height - 8f);
                    Panel(new Rect(x, y, width, height), new Color(0.04f, 0.10f, 0.13f, 0.98f));
                    Label(new Rect(x + 10f, y + 5f, width - 20f, height - 10f), tooltipText, 14, TextColor);
                }
            }
            for (var i = textCursor; i < textPool.Count; i++) textPool[i].gameObject.SetActive(false);
            for (var i = imageCursor; i < imagePool.Count; i++) imagePool[i].gameObject.SetActive(false);
        }

        protected void Label(Rect rect, string text, int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
        {
            text = AquaPlayerText.Localize(text);
            var label = NextText();
            Place(label.rectTransform, rect);
            // Only assign changed properties: each setter dirties the Text mesh, and re-dirtying unchanged
            // labels every frame is steady per-frame cost the combat timing can do without.
            if (label.text != text) label.text = text;
            if (label.fontSize != size) label.fontSize = size;
            if (label.color != color) label.color = color;
            if (label.alignment != anchor) label.alignment = anchor;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        protected void Panel(Rect rect, Color color)
        {
            var image = NextImage();
            Place(image.rectTransform, rect);
            image.type = Image.Type.Simple;
            image.fillAmount = 1f;
            image.sprite = null;
            image.preserveAspect = false;
            if (image.color != color) image.color = color;
        }

        protected void Frame(Rect rect, Color? fill = null)
        {
            Panel(rect, AquaArt.Hex(0x53636A));
            Panel(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2), fill ?? PanelColor);
            Panel(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, 1), new Color(.75f, .80f, .74f, .12f));
        }

        /// <summary>Draw a compact status bar and register its hover text for the current frame.</summary>
        protected void ProgressBar(Rect rect, float normalized, Color fill, string name, string value,
            string iconKey = null)
        {
            var background = NextImage();
            Place(background.rectTransform, rect);
            background.type = Image.Type.Simple;
            background.fillAmount = 1f;
            background.color = AquaArt.Hex(0x0E181F);
            background.sprite = null;
            background.preserveAspect = false;
            var caption = Mathf.Min(83f * AquaHudLayout.Scale, rect.width * .44f);
            var inner = new Rect(rect.x + caption, rect.y + 6f * AquaHudLayout.Scale,
                Mathf.Max(0f, rect.width - caption - 4f), Mathf.Max(0f, rect.height - 12f * AquaHudLayout.Scale));
            Panel(inner, AquaArt.Hex(0x2B3940));
            var bar = NextImage();
            inner.width *= Mathf.Clamp01(normalized);
            Place(bar.rectTransform, inner);
            bar.type = Image.Type.Simple;
            bar.sprite = null;
            bar.preserveAspect = false;
            bar.color = fill;
            var labelX = rect.x + 5f;
            var labelWidth = caption - 5f;
            if (!string.IsNullOrWhiteSpace(iconKey))
            {
                var iconSize = Mathf.Min(16f * AquaHudLayout.Scale, rect.height - 4f);
                SpriteIcon(new Rect(rect.x + 3f, rect.y + (rect.height - iconSize) * 0.5f,
                    iconSize, iconSize), AquaSpriteFactory.Get(iconKey));
                labelX += iconSize + 3f;
                labelWidth -= iconSize + 3f;
            }
            Label(new Rect(labelX, rect.y + 1f, Mathf.Max(0f, labelWidth), rect.height - 2f), name,
                Mathf.Clamp(Mathf.RoundToInt(12 * AquaHudLayout.Scale), 10, 15), TextColor, TextAnchor.MiddleLeft);
            Hover(rect, name + "  " + value);
        }

        protected void Hover(Rect rect, string text)
        {
            if (Mouse.current == null) return;
            var pointer = Mouse.current.position.ReadValue();
            if (!rect.Contains(new Vector2(pointer.x, Screen.height - pointer.y))) return;
            tooltipSource = rect;
            tooltipText = text;
        }

        protected void SpriteIcon(Rect rect, Sprite sprite, bool enabled = true)
        {
            var widget = NextImage();
            Place(widget.rectTransform, rect);
            widget.type = Image.Type.Simple;
            widget.sprite = sprite;
            widget.preserveAspect = true;
            widget.color = enabled ? Color.white : new Color(.5f, .5f, .5f, .75f);
        }

        // Use only with HUD geometry that scales with AquaHudLayout, not fixed-pixel inventory rows.
        protected static int HudFontSize(int size) => Mathf.Max(9, Mathf.RoundToInt(size * AquaHudLayout.Scale));

        protected void Button(Rect rect, string label, bool enabled = true, TextAnchor anchor = TextAnchor.MiddleCenter, int fontSize = 14)
        {
            if (rect.width <= 0f) return;
            Panel(rect, ButtonColor);
            Label(rect, label, fontSize, enabled ? TextColor : DisabledText, anchor);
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
            text.lineSpacing = 1f;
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
