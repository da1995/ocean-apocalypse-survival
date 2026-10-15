using Aqua.S2;
using Aqua.S1;
using Aqua.S3;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// UGUI renderer for the S2 session overlay (weather/temperature readout, control-button strip and the
    /// hurt-flash tint). The legacy pass drew at GUI.depth = -1, i.e. behind the shared S1 HUD, so this canvas
    /// sits one order below <see cref="AquaHudCanvas"/>. All input — including the control-button clicks and the
    /// WorldPointerBlocked gate — stays in S2GameplayController; this is pure presentation.
    /// </summary>
    [RequireComponent(typeof(S2GameplayController))]
    public sealed class AquaS2HudCanvas : AquaCanvasHud
    {
        private S2GameplayController controller;
        private S1GameManager manager;

        protected override int CanvasSortingOrder => 45;

        protected override string PrewarmGlyphs =>
            "夜晚白天暴雨将至晴天体温寒冷耐力恢复减半温暖抓钩工具手枪弹匣备换衣已生效选择武器空格闪避时返回木筏取暖建火堆基础三设施后制作药吃罐头喝净水用品（）×；·";

        protected override void OnReady()
        {
            controller = GetComponent<S2GameplayController>();
            manager = FindFirstObjectByType<S1GameManager>();
            controller.ImguiSuppressed = true;
        }

        protected override void OnTeardown()
        {
            if (controller != null) controller.ImguiSuppressed = false;
        }

        protected override bool TryDraw()
        {
            // S3 owns the consolidated HUD and action bar. Keeping the S2 strip alive here
            // duplicates crafting, survival actions, and weather text over the new layout.
            if (FindFirstObjectByType<S3BuildController>() != null) return false;
            if (controller == null || !controller.HudReady) return false;
            if (manager != null && (manager.IsPaused || manager.InventoryPanelOpen)) return false;
            var w = Screen.width;
            var h = Screen.height;

            Label(new Rect(w - 300f, 16f, 280f, 26f), controller.TopStatusLine, 15, TextColor);
            Label(new Rect(18, 124, Mathf.Max(300, w - 36), 24), controller.VitalsWeaponLine, 15, TextColor);
            Label(new Rect(18, 150, Mathf.Max(300, w - 36), 24), controller.ControlsHintLine, 15, TextColor);

            var flash = controller.HurtFlashAlpha;
            if (flash > 0f) Panel(new Rect(0, 0, w, h), new Color(1f, 0.12f, 0.1f, flash * 0.5f));

            if (controller.ControlsActive)
            {
                var enabled = controller.ControlsInteractable;
                for (var i = 0; i < controller.ControlButtonCount; i++)
                    Button(controller.ControlButtonRect(i), controller.ControlButtonLabel(i), enabled);
            }
            return true;
        }
    }
}
