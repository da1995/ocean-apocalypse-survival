using Aqua.UI;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// UGUI renderer for the S0 HUD (status readout + 4-option pause menu). The draw backend moves to a
    /// Screen-Space-Overlay Canvas; all pause navigation, confirm and pointer-click handling stay in
    /// S0HudController and the pause-button geometry comes from its public rect contracts, so behaviour is
    /// pixel-identical to the legacy IMGUI pass. Pure presentation: no gameplay/state writes.
    /// </summary>
    [RequireComponent(typeof(S0HudController))]
    public sealed class AquaS0HudCanvas : AquaCanvasHud
    {
        private S0HudController hud;

        protected override string PrewarmGlyphs =>
            "状态场景移动指向交互暂停最近设备继续保存并返回标题退出方向选择确认恢复作副复戏效新无游用注意敌人";

        protected override void OnReady()
        {
            hud = GetComponent<S0HudController>();
            hud.ImguiSuppressed = true;
        }

        protected override void OnTeardown()
        {
            if (hud != null) hud.ImguiSuppressed = false;
        }

        protected override bool TryDraw()
        {
            if (hud == null) return false;
            var w = Screen.width;
            var h = Screen.height;

            Label(new Rect(18, 16, 420, 28), "AQUA APOCALYPSE · S0", 16, TextColor);
            Label(new Rect(18, 44, 650, 24), "状态: " + hud.WorldStateLabel + " · 场景: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, 14, TextColor);
            Label(new Rect(18, 70, 600, 24), "移动 WASD · 指向 鼠标 · E 交互 · Esc 暂停", 14, TextColor);
            Label(new Rect(18, h - 54, Mathf.Max(320, w - 36), 24), "最近状态: " + hud.Status, 14, TextColor);
            var device = hud.DeviceLabel;
            if (device != null)
                Label(new Rect(w - 250, 18, 232, 24), "设备: " + device, 14, TextColor);

            if (hud.IsPaused) DrawPause();
            return true;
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
                var enabled = hud.PauseOptionEnabled(option);
                Panel(rect, selected ? ButtonSelected : ButtonColor);
                Label(rect, (selected ? "> " : "") + S0HudController.PauseLabel(option), 16, enabled ? TextColor : DisabledText, TextAnchor.MiddleCenter);
            }
            var hint = hud.PauseButtonRect(hud.PauseOptions - 1);
            Label(new Rect(hint.x, hint.yMax + 6f, hint.width, 22f), "方向键选择 · Enter / E 确认 · Esc 恢复", 15, TextColor, TextAnchor.MiddleCenter);
        }
    }
}
