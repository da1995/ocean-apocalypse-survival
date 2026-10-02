using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// UGUI renderer for the S1 HUD. Replaces the legacy IMGUI draw pass with a Screen-Space-Overlay
    /// Canvas while every input path, pause-navigation and inventory action stays in S1HudController.
    /// Geometry is taken from the controller's public rect contracts so layout and the acceptance
    /// probe's click targets remain pixel-identical. Pure presentation: no gameplay/state writes.
    /// </summary>
    [RequireComponent(typeof(S1HudController))]
    public sealed class AquaHudCanvas : AquaCanvasHud
    {
        private S1HudController hud;

        protected override string PrewarmGlyphs =>
            "夜晚白天第日饥饿口渴耐力负重打捞次数敌人目标设施回收左键抓钩攻击建造食物饮水药品仓储暂停状态注意到背包关闭存取丢继续游戏保档读并返题退出方向选择确认鲨鱼前摇命中剩余初始化满时先库放资新指漂浮需要制作基础工具完成生产靠近箱才能航脱离追可以变异现或拉开距害受伤败废料台为金属木筏复位置请旁雨衣持暴降温火堆照明弹材和（）×";

        protected override void OnReady()
        {
            hud = GetComponent<S1HudController>();
            hud.ImguiSuppressed = true;
        }

        protected override void OnTeardown()
        {
            if (hud != null) hud.ImguiSuppressed = false;
        }

        protected override bool TryDraw()
        {
            if (hud == null) return false;
            var manager = hud.Manager;
            if (manager == null || manager.Vitals == null) return false;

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
            return true;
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
    }
}
