using Aqua.S3;
using Aqua.S1;
using Aqua.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Presentation
{
    [RequireComponent(typeof(S3BuildController))]
    public sealed class AquaS3BuildHudCanvas : AquaCanvasHud
    {
        private S3BuildController controller;

        protected override int CanvasSortingOrder => 55;
        protected override string PrewarmGlyphs => "建造预览耗时秒施工剩余材料朝向前置未完成请先火堆并等待甲板墙段储物箱净水器工作台照明维修点吃喝用罐头净水药物退出切换建筑旋转确认拆除返还目标模块无需可不指网格当前模式状态";
        private S1GameManager manager;

        protected override void OnReady()
        {
            controller = GetComponent<S3BuildController>();
            manager = FindFirstObjectByType<S1GameManager>();
            controller.BuildInfoImguiSuppressed = true;
        }

        protected override void OnTeardown()
        {
            if (controller != null) controller.BuildInfoImguiSuppressed = false;
        }

        protected override bool TryDraw()
        {
            if (controller == null || !controller.BuildInfoVisible) return false;
            DrawCommandBar();
            if (controller.IsSelectionMenuOpen) DrawSelectionMenu();
            if (controller.IsMoveAwaitingConfirmation)
            {
                Button(controller.ConfirmMoveRect, "√ 保存", controller.IsPreviewLegal);
                Button(controller.CancelMoveRect, "× 取消");
            }
            if (controller.IsBasePanelOpen) DrawFacilityPanel();
            if (!controller.BuildInfoVisible || (!controller.IsBuildMode && string.IsNullOrEmpty(controller.ConstructionTimingHint))) return true;
            var scale = AquaHudLayout.Scale;
            var width = Mathf.Min(370f * scale, AquaHudLayout.CommandPanel.x - 24f);
            var top = AquaHudLayout.StatusPanel.yMax + 12f * scale;
            var timing = controller.ConstructionTimingHint;
            if (!controller.IsBuildMode)
            {
                var info = AquaHudLayout.InformationPanel;
                Frame(new Rect(info.x, info.y - 80 * scale, info.width, 70 * scale));
                Label(new Rect(info.x + 10 * scale, info.y - 76 * scale, info.width - 20 * scale, 28 * scale), timing, HudFontSize(13), AccentColor);
                DrawConstructionProgress(new Rect(info.x + 10 * scale, info.y - 42 * scale, info.width - 20 * scale, 26 * scale));
                return true;
            }
            var panel = new Rect(12f * scale, top, width, 250f * scale);
            Frame(panel);
            Label(new Rect(panel.x + 10f, top + 8f, width - 20f, 28f), controller.IsDemolitionMode
                ? "拆除模块 · 返还 80% 材料"
                : controller.CurrentBuildingName + " · 朝向 " + controller.RotationQuarterTurns * 90 + "°", 15, AccentColor);
            Label(new Rect(panel.x + 10f, top + 40f, width - 20f, 60f), controller.IsDemolitionMode
                ? "指向目标模块，按 E 确认"
                : "材料：\n" + controller.BuildMaterialsHint, 13, TextColor);
            Label(new Rect(panel.x + 10f, top + 102f, width - 20f, 24f), controller.IsDemolitionMode
                ? "拆除无需等待" : controller.BuildTimingHint, 14, NightColor);
            Label(new Rect(panel.x + 10f, top + 130f, width - 20f, 42f), controller.BuildPreviewHint, 13, TextColor);
            Label(new Rect(panel.x + 10f, top + 178f, width - 20f, 34f), string.IsNullOrEmpty(timing)
                ? "Q 切换 · R 旋转 · E 确认\nB 退出 · X 拆除" : timing, 12, TextColor);
            if (controller.ConstructionJob != null)
                DrawConstructionProgress(new Rect(panel.x + 10f, top + 214f * scale, width - 20f, 26f * scale));
            return true;
        }
        private void DrawConstructionProgress(Rect rect)
        {
            var job = controller.ConstructionJob;
            if (job == null) return;
            ProgressBar(rect, 1f - job.remaining / Mathf.Max(.01f, job.duration), AccentColor,
                job.type == "Repair" ? "维修进度" : "施工进度", job.remaining.ToString("0.0") + " 秒");
            Hover(rect, controller.ConstructionTimingHint + " · " + controller.Queue.Status);
        }
        private void DrawCommandBar()
        {
            var panel = AquaHudLayout.CommandPanel;
            Frame(panel);
            var labels = new[] { "建造", "驾驶", "维修", "工作台", "净水器", "背包", "吃罐头", "喝净水", "用药物" };
            var keys = new[] { "B", "WASD", "E", "E", "E", "Tab", "F", "G", "H" };
            var icons = new[] { "build", "helm", "repair", "workbench", "purifier", "backpack", "food", "water", "medicine" };
            var details = new[] {
                "进入网格建造 · Q 切换设施 · R 旋转 · E 确认",
                "切换驾驶 · WASD 控制整船 · Esc 停止驾驶 · 需完成扩展甲板",
                "维修船体和设施 · 需要已完成的维修点、木板与金属",
                "打开工作台 · 弹药、雨衣、医疗包与材料回收 · 靠近设施制作",
                "打开净水器 · 污染水与木板生产净水",
                "打开随身背包 · 每页 25 格 · 滚轮翻页",
                "消耗罐头 · 恢复饥饿 · 持有 " + manager.Inventory.Count("canned_food"),
                "消耗净水 · 恢复口渴 · 持有 " + manager.Inventory.Count("clean_water"),
                "消耗医疗包 · 恢复生命 · 持有 " + manager.Inventory.Count("medkit_basic") };
            var scale = AquaHudLayout.Scale;
            for (var i = 0; i < labels.Length; i++)
            {
                var rect = AquaHudLayout.CommandButton(i);
                var active = i == 0 && controller.IsBuildMode || i == 1 && controller.IsSteering ||
                    i == 3 && controller.FacilityPanelKind == S3FacilityPanelKind.Workbench ||
                    i == 4 && controller.FacilityPanelKind == S3FacilityPanelKind.Purifier;
                Frame(rect, active ? ButtonSelected : ButtonColor);
                var stock = i < 6 ? -1 : manager.Inventory.Count(i == 6 ? "canned_food" : i == 7 ? "clean_water" : "medkit_basic");
                // Keep shortcuts above the artwork; long keys such as WASD need a full single line.
                SpriteIcon(new Rect(rect.x + 29 * scale, rect.y + 14 * scale, 30 * scale, 30 * scale), AquaCommandIcons.Get(icons[i]), stock != 0);
                Label(new Rect(rect.x + 4 * scale, rect.y + 2 * scale, 48 * scale, 16 * scale), keys[i], HudFontSize(11), AccentColor);
                Label(new Rect(rect.x, rect.yMax - 19 * scale, rect.width, 17 * scale), labels[i], HudFontSize(11), TextColor, TextAnchor.MiddleCenter);
                if (stock >= 0) Label(new Rect(rect.xMax - 25 * scale, rect.y + 2 * scale, 21 * scale, 16 * scale), stock.ToString(), HudFontSize(11), stock > 0 ? TextColor : DisabledText, TextAnchor.MiddleRight);
                Hover(rect, details[i] + "（" + keys[i] + "）");
            }
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && !S1GameManager.PointerActionConsumed)
            {
                var p = Mouse.current.position.ReadValue();
                var point = new Vector2(p.x, Screen.height - p.y);
                for (var i = 0; i < labels.Length; i++)
                    if (AquaHudLayout.CommandButton(i).Contains(point)) { S1GameManager.ConsumePointerAction(); ActivateCommand(i); break; }
            }
        }

        private void ActivateCommand(int index)
        {
            if (manager == null || !manager.CanAct) return;
            switch (index)
            {
                case 0: controller.EnterBuildMode(); break;
                case 1: controller.SetSteering(!controller.IsSteering); break;
                case 2: controller.RequestRepair(); break;
                case 3: controller.OpenFacilityPanel(S3FacilityPanelKind.Workbench); break;
                case 4: controller.OpenFacilityPanel(S3FacilityPanelKind.Purifier); break;
                case 5: manager.OpenInventoryPanel(); break;
                case 6: manager.TryUseItem("canned_food"); break;
                case 7: manager.TryUseItem("clean_water"); break;
                case 8: manager.TryUseItem("medkit_basic"); break;
            }
        }

        private void DrawFacilityPanel()
        {
            var panel = AquaHudLayout.FacilityPanel;
            var s = AquaHudLayout.Scale;
            Rect R(float x, float y, float w, float h) => new Rect(panel.x + x * s, panel.y + y * s, w * s, h * s);
            Frame(panel);
            var workbench = controller.FacilityPanelKind == S3FacilityPanelKind.Workbench;
            Label(R(14, 12, 300, 26), workbench ? "工作台 · 制作" : "净水器", HudFontSize(19), AccentColor);
            if (workbench)
            {
                var ids = new[] { "ammo_pack", "raincoat", "medkit_herbal", "ammo_pack_electrical", "alloy_reclaim", "basic_tool", "scrap_metal" };
                var names = new[] { "制作弹药包", "制作雨衣", "草药医疗包", "强化弹药包", "回收合金板", "基础工具", "回收敌人废料" };
                for (var i = 0; i < ids.Length; i++)
                {
                    var id = ids[i];
                    var recipe = controller.LookupRecipe(id);
                    if (recipe == null) continue;
                    var detail = string.Join(" + ", System.Array.ConvertAll(recipe.inputs,
                        amount => AquaPlayerText.ItemName(amount.itemId) + "×" + amount.quantity)) + " · " + recipe.productionSeconds.ToString("0.#") + " 秒";
                    FacilityButton(panel, i, names[i], detail, () =>
                    {
                        var success = controller.TryProduce(id, out var error);
                        manager.SetCombatStatus(success ? "已加入制作队列 · " + names[i] : error);
                        return success;
                    });
                }
            }
            else
            {
                Label(R(16, 48, 358, 40), controller.Purifier?.Status ?? "净水器未就绪", HudFontSize(14), TextColor);
                FacilityButton(panel, 0, "开始净水", "污染水×1 + 木板×1 → 净水×1", () =>
                {
                    var success = controller.TryStartPurifier(1, out var error);
                    manager.SetCombatStatus(success ? "已开始净水" : error); return success;
                }, 92f);
                FacilityButton(panel, 1, "停止净水", "停止当前批次", () =>
                {
                    var success = controller.StopPurifier(out var error);
                    manager.SetCombatStatus(success ? "已停止净水" : error); return success;
                }, 92f);
            }
            var job = controller.Queue?.Jobs.Count > 0 ? controller.Queue.Jobs[0] : null;
            if (workbench && job != null)
            {
                ProgressBar(R(14, 306, 266, 24), 1f - job.remaining / Mathf.Max(.01f, job.duration), AccentColor, "制作进度", job.remaining.ToString("0.0") + " 秒");
                Label(R(14, 334, 362, 22), job.remaining.ToString("0.0") + " 秒 · " + controller.Queue.Status, HudFontSize(11), TextColor);
                var cancel = R(288, 306, 88, 26);
                Button(cancel, "取消任务", fontSize: HudFontSize(14));
                if (Clicked(cancel)) { S1GameManager.ConsumePointerAction(); controller.CancelJob(job.id); }
            }
            if (!workbench && controller.Purifier != null)
            {
                var purifier = controller.Purifier;
                var progress = purifier.RemainingSeconds > 0 ? 1f - purifier.RemainingSeconds / purifier.BatchDuration : 0f;
                var value = purifier.RemainingSeconds > 0 ? purifier.RemainingSeconds.ToString("0.0") + " 秒" : purifier.IsActive ? "等待材料" : "空闲";
                ProgressBar(R(14, 260, 362, 26), progress, new Color(.28f, .68f, .81f), "净水进度", value);
                Label(R(14, 294, 362, 40), "剩余 " + purifier.RemainingBatches + " 份 · " + value + " · " + (purifier.IsActive ? "正在运行" : "已停止"), HudFontSize(13), TextColor);
            }
            Label(R(14, 358, 266, 32), AquaPlayerText.Localize(manager.Status), HudFontSize(11), NightColor);
            var close = R(286, 362, 90, 24);
            Button(close, "关闭", fontSize: HudFontSize(14));
            if (Clicked(close))
            {
                S1GameManager.ConsumePointerAction();
                controller.OpenFacilityPanel(S3FacilityPanelKind.None);
            }
        }

        private static bool Clicked(Rect rect) => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame &&
            !S1GameManager.PointerActionConsumed && rect.Contains(new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y));
        private void DrawSelectionMenu()
        {
            var menu = controller.SelectionMenuRect;
            Frame(menu);
            Label(new Rect(menu.x + 10f, menu.y + 7f, menu.width - 20f, 24f),
                "已选建筑 · 右键操作", 14, AccentColor);
            var labels = new[] { "旋转 90°", "移动", "回收 / 拆除", "取消" };
            for (var i = 0; i < labels.Length; i++)
            {
                var rect = controller.SelectionMenuActionRect(i);
                Button(rect, labels[i]);
                Hover(rect, labels[i]);
            }
        }

        private void FacilityButton(Rect panel, int index, string title, string detail, System.Func<bool> action, float top = 48f)
        {
            var s = AquaHudLayout.Scale;
            var rect = new Rect(panel.x + 14f * s, panel.y + (top + index * 36f) * s, panel.width - 28f * s, 34f * s);
            Frame(rect, ButtonColor);
            Label(new Rect(rect.x + 10f * s, rect.y + 2f * s, rect.width - 20f * s, 18f * s), title, HudFontSize(14), TextColor);
            Label(new Rect(rect.x + 10f * s, rect.y + 18f * s, rect.width - 20f * s, 16f * s), detail, HudFontSize(11), DisabledText);
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && !S1GameManager.PointerActionConsumed && rect.Contains(new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y)))
            { S1GameManager.ConsumePointerAction(); action?.Invoke(); }
        }
    }
}


