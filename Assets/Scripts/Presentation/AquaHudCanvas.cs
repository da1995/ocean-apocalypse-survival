using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;
using UnityEngine.UI;

namespace Aqua.Presentation
{
    /// <summary>
    /// UGUI renderer for the S1 HUD. Replaces the legacy IMGUI draw pass with a Screen-Space-Overlay
    /// Canvas while every input path, pause-navigation and inventory action stays in S1HudController.
    /// Geometry is taken from the controller's public rect contracts so layout and the acceptance
    /// probe's click targets remain pixel-identical. Pure presentation: no gameplay/state writes.
    /// </summary>
    [RequireComponent(typeof(S1HudController))]
    public sealed class AquaHudCanvas : MonoBehaviour
    {
        private static readonly Color TextColor = new Color(0.93f, 0.97f, 0.95f);
        private static readonly Color AccentColor = new Color(0.55f, 0.90f, 0.82f);
        private static readonly Color NightColor = new Color(1f, 0.76f, 0.42f);
        private static readonly Color PanelColor = new Color(0.03f, 0.09f, 0.13f, 0.82f);
        private static readonly Color ButtonColor = new Color(0.11f, 0.18f, 0.21f, 0.92f);
        private static readonly Color ButtonSelected = new Color(0.17f, 0.30f, 0.33f, 0.96f);

        private S1HudController hud;
        private Font font;
        private Canvas canvas;
        private RectTransform root;
        private RectTransform panelLayer;
        private RectTransform textLayer;
        private readonly List<Text> textPool = new List<Text>();
        private readonly List<Image> imagePool = new List<Image>();
        private int textCursor;
        private int imageCursor;

        // Every size the HUD draws at, and every glyph it can ever show (static labels plus the S1 status
        // and objective vocabulary). Requested once at scene load so a status change mid-combat never forces
        // a dynamic-font atlas rebuild — those rebuild spikes shifted frame timing and desynced the
        // frame-quantized combat enough to flip the acceptance fight.
        private static readonly int[] PrewarmSizes = { 14, 15, 16, 17, 21, 22 };
        private const string PrewarmGlyphs =
            "夜晚白天第日饥饿口渴耐力负重打捞次数敌人目标设施回收左键抓钩攻击建造食物饮水药品仓储暂停状态注意到背包关闭存取丢继续游戏保档读并返题退出方向选择确认鲨鱼前摇命中剩余初始化满时先库放资新指漂浮需要制作基础工具完成生产靠近箱才能航脱离追可以变异现或拉开距害受伤败废料台为金属木筏复位置";

        private void Awake()
        {
            hud = GetComponent<S1HudController>();
            font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Arial Unicode MS", "Noto Sans CJK SC", "Arial" }, 16)
                ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Prewarm();
            BuildCanvas();
            hud.ImguiSuppressed = true;
        }

        private void Prewarm()
        {
            if (font == null) return;
            var ascii = new char[95];
            for (var i = 0; i < ascii.Length; i++) ascii[i] = (char)(32 + i);
            var basic = new string(ascii);
            foreach (var size in PrewarmSizes)
            {
                font.RequestCharactersInTexture(basic, size);
                font.RequestCharactersInTexture(PrewarmGlyphs, size);
            }
        }

        private void OnDestroy()
        {
            if (hud != null) hud.ImguiSuppressed = false;
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private void BuildCanvas()
        {
            var go = new GameObject("AquaHudCanvas") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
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
            if (hud == null) return;
            var manager = hud.Manager;
            textCursor = 0;
            imageCursor = 0;

            if (manager != null && manager.Vitals != null)
            {
                var cfg = S1ConfigRuntime.Current;
                var w = Screen.width;
                var h = Screen.height;
                var phase = manager.IsNight ? "夜晚" : "白天";
                var day = Mathf.FloorToInt((float)(manager.GameSeconds / cfg.gameDaySeconds)) + 1;
                var clock = manager.GameSeconds % cfg.gameDaySeconds;
                var timeText = "第 " + day + " 日 · " + phase + " · " + ((int)clock / 60).ToString("00") + ":" + ((int)clock % 60).ToString("00");

                Label(new Rect(18, 14, 540, 28), hud.StageTitle, 17, AccentColor);
                Label(new Rect(18, 44, 700, 24),
                    "HP " + manager.Vitals.hp.ToString("0") + "/" + cfg.hpMax.ToString("0") +
                    "  饥饿 " + manager.Vitals.hunger.ToString("0") +
                    "  口渴 " + manager.Vitals.thirst.ToString("0") +
                    "  耐力 " + manager.Vitals.stamina.ToString("0") +
                    "  负重 " + manager.Inventory.CurrentWeight.ToString("0.0") + "/" + manager.Inventory.Capacity.ToString("0.0"), 15, TextColor);
                Label(new Rect(18, 70, 700, 24), timeText + " · 打捞次数 " + manager.SalvageCount + " · 敌人 " + manager.ActiveEnemyCount, 15, TextColor);
                Label(new Rect(18, 96, Mathf.Max(500, w - 36), 24), "目标：" + manager.CurrentObjective, 15, TextColor);
                Label(new Rect(18, h - 80, Mathf.Max(600, w - 36), 24), "E设施/回收 · 左键抓钩/攻击 · B建造 · F食物 G饮水 H药品 · Tab仓储 · Esc暂停", 15, TextColor);
                Label(new Rect(18, h - 52, Mathf.Max(500, w - 36), 24), "状态：" + manager.Status, 15, TextColor);
                if (manager.IsNight && hud.ShowNightNotice)
                    Label(new Rect(w - 250, 18, 220, 30), "夜晚 · 注意敌人", 17, NightColor);
                if (manager.IsDead)
                    Label(new Rect(w * 0.5f - 160f, h * 0.5f - 20f, 320f, 40f), "回到回收标记按 E", 21, AccentColor, TextAnchor.MiddleCenter);

                if (!hud.IsPaused && manager.InventoryPanelOpen) DrawInventory(manager);
                if (hud.IsPaused) DrawPause();
            }

            for (var i = textCursor; i < textPool.Count; i++) textPool[i].gameObject.SetActive(false);
            for (var i = imageCursor; i < imagePool.Count; i++) imagePool[i].gameObject.SetActive(false);
        }

        private void DrawInventory(S1GameManager manager)
        {
            var left = Mathf.Max(10, Screen.width - 510);
            var rows = S1ConfigRuntime.Current.items;
            Panel(new Rect(left, 135, 495, 40 + rows.Length * 25), PanelColor);
            Label(new Rect(left + 8, 138, 479, 24), "背包 / 仓储 · Tab关闭 · F食物 G饮水 H药品", 15, AccentColor);
            for (var i = 0; i < rows.Length; i++)
            {
                var id = rows[i].id;
                var stored = manager.StorageEntries.FirstOrDefault(x => x.itemId == id)?.quantity ?? 0;
                Label(new Rect(left + 8, 170 + i * 25, 275, 24), id + "  " + manager.Inventory.Count(id) + " / " + stored, 15, TextColor);
                Button(hud.ItemButtonRect(id, "deposit"), "存1");
                Button(hud.ItemButtonRect(id, "withdraw"), "取1");
                Button(hud.ItemButtonRect(id, "discard"), "丢1");
            }
        }

        private void DrawPause()
        {
            Panel(hud.PausePanelRect(), PanelColor);
            var panel = hud.PausePanelRect();
            Label(new Rect(panel.x + 16f, panel.y + 14f, panel.width - 32f, 34f), "暂停", 22, AccentColor, TextAnchor.MiddleCenter);
            for (var option = 0; option < hud.PauseOptions; option++)
            {
                var rect = hud.PauseButtonRect(option);
                var selected = hud.SelectedPauseOption == option;
                Panel(rect, selected ? ButtonSelected : ButtonColor);
                Label(rect, (selected ? "> " : "") + S1HudController.PauseLabel(option), 16, TextColor, TextAnchor.MiddleCenter);
            }
            var hint = hud.PauseButtonRect(hud.PauseOptions - 1);
            Label(new Rect(hint.x, hint.yMax + 6f, hint.width, 22f), "方向键选择 · Enter / E 确认 · Esc 继续游戏", 15, TextColor, TextAnchor.MiddleCenter);
        }

        private void Button(Rect rect, string label)
        {
            if (rect.width <= 0f) return;
            Panel(rect, ButtonColor);
            Label(rect, label, 14, TextColor, TextAnchor.MiddleCenter);
        }

        private void Label(Rect rect, string text, int size, Color color, TextAnchor anchor = TextAnchor.UpperLeft)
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

        private void Panel(Rect rect, Color color)
        {
            var image = NextImage();
            Place(image.rectTransform, rect);
            if (image.color != color) image.color = color;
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

