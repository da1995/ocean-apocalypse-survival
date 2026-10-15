using System.Linq;
using Aqua.Core;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;
using UnityEngine.InputSystem;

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
            "夜晚白天第日饥饿口渴耐力负重打捞次数敌人目标设施回收左键抓钩攻击建造食物饮水药品吃喝用罐头净水仓储暂停状态注意到背包关闭存取丢继续游戏保档读并返题退出方向选择确认鲨鱼前摇命中剩余初始化满时先库放资新指漂浮需要制作基础工具完成生产靠近箱才能航脱离追可以变异现或拉开距害受伤败废料台为金属木筏复位置请旁雨衣持暴降温火堆照明弹材和数量格输入存入取出丢弃Esc（）×";

        protected override void OnReady()
        {
            hud = GetComponent<S1HudController>();
            hud.ImguiSuppressed = true;
            S1GameManager.RegisterPointerBlocker(BlocksHudPointer);
        }

        protected override void OnTeardown()
        {
            if (hud != null) hud.ImguiSuppressed = false;
            S1GameManager.UnregisterPointerBlocker(BlocksHudPointer);
        }
        private bool BlocksHudPointer()
        {
            if (hud?.Manager?.CanAct != true || Mouse.current == null) return false;
            var p = Mouse.current.position.ReadValue();
            var point = new Vector2(p.x, Screen.height - p.y);
            return AquaHudLayout.StatusPanel.Contains(point) || AquaHudLayout.MapPanel.Contains(point) ||
                AquaHudLayout.CommandPanel.Contains(point) || AquaHudLayout.InformationPanel.Contains(point);
        }

        protected override bool TryDraw()
        {
            if (hud == null) return false;
            if (S0WorldState.Current != GameStateId.Gameplay && S0WorldState.Current != GameStateId.PauseMenu) return false;
            var manager = hud.Manager;
            if (manager == null || manager.Vitals == null) return false;
            if (hud.IsPaused) { DrawPause(); return true; }
            if (manager.InventoryPanelOpen) { DrawInventory(manager); return true; }

            var cfg = S1ConfigRuntime.Current;
            var w = Screen.width;
            var h = Screen.height;
            var phase = manager.IsNight ? "夜晚" : "白天";
            var day = Mathf.FloorToInt((float)(manager.GameSeconds / cfg.gameDaySeconds)) + 1;
            var clock = manager.GameSeconds % cfg.gameDaySeconds;
            var timeText = "第 " + day + " 日 · " + phase + " · " + ((int)clock / 60).ToString("00") + ":" + ((int)clock % 60).ToString("00");

            var cold = S2GameplayController.Current?.Cold?.IsCold == true;
            var scale = AquaHudLayout.Scale;
            var row = 26f * scale;
            var left = AquaHudLayout.StatusPanel.x + 6f * scale;
            var top = AquaHudLayout.StatusPanel.y + 6f * scale;
            var width = AquaHudLayout.StatusPanel.width - 12f * scale;
            Frame(AquaHudLayout.StatusPanel);
            ProgressBar(new Rect(left, top, width, 21f * scale), manager.Vitals.hp / cfg.hpMax, new Color(.65f, .25f, .22f), "生命", manager.Vitals.hp.ToString("0") + "/" + cfg.hpMax.ToString("0"), "status_health");
            ProgressBar(new Rect(left, top + row, width, 21f * scale), manager.Vitals.hunger / cfg.hungerMax, new Color(.64f, .49f, .23f), "饥饿", manager.Vitals.hunger.ToString("0") + "/" + cfg.hungerMax.ToString("0"), "status_hunger");
            ProgressBar(new Rect(left, top + row * 2, width, 21f * scale), manager.Vitals.thirst / cfg.thirstMax, new Color(.23f, .51f, .68f), "口渴", manager.Vitals.thirst.ToString("0") + "/" + cfg.thirstMax.ToString("0"), "status_thirst");
            ProgressBar(new Rect(left, top + row * 3, width, 21f * scale), manager.Vitals.stamina / cfg.staminaMax, new Color(.31f, .58f, .38f), "耐力", manager.Vitals.stamina.ToString("0") + "/" + cfg.staminaMax.ToString("0"), "status_stamina");
            ProgressBar(new Rect(left, top + row * 4, width, 21f * scale), manager.Inventory.CurrentWeight / manager.Inventory.Capacity, new Color(.49f, .45f, .61f), "负重", manager.Inventory.CurrentWeight.ToString("0.0") + "/" + manager.Inventory.Capacity.ToString("0.0") + " kg");
            ProgressBar(new Rect(left, top + row * 5, width, 21f * scale), manager.Vitals.temperature / 100f, cold ? new Color(.30f, .60f, .68f) : new Color(.67f, .45f, .29f), "体温 · " + (cold ? "寒冷" : "温暖"), manager.Vitals.temperature.ToString("0.0") + "/100", "status_temperature");
            if (FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>() == null)
                DrawMap(manager, timeText);
            if (FindFirstObjectByType<Aqua.S3.S3BuildController>() == null && !manager.InventoryPanelOpen)
                DrawSurvivalBar(manager);
            var info = AquaHudLayout.InformationPanel;
            Frame(info);
            var weapon = S2GameplayController.Current;
            if (weapon != null)
                Label(new Rect(info.x + 10f * scale, info.y + 6f * scale, info.width - 20f * scale, 24f * scale),
                    weapon.Weapons.Slot == 1 ? "1 抓钩 / 工具   ·   2 手枪   ·   空格 闪避" :
                    "2 手枪   " + weapon.Weapons.MagRemaining + "/" + S2ConfigRuntime.Current.weapons.magSize +
                    "  备弹 " + weapon.Weapons.AmmoInInventory + (weapon.Weapons.IsReloading ? " · 换弹中" : ""), HudFontSize(13), TextColor);
            Label(new Rect(info.x + 10f * scale, info.yMax - 29f * scale, info.width - 20f * scale, 24f * scale), manager.Status, HudFontSize(13), TextColor);
            if (manager.IsDead)
                Label(new Rect(w * 0.5f - 160f, h * 0.5f - 20f, 320f, 40f), "回到回收标记按 E", 21, AccentColor, TextAnchor.MiddleCenter);

            return true;
        }

        private void DrawMap(S1GameManager manager, string timeText)
        {
            var map = AquaHudLayout.MapPanel;
            Frame(map);
            Label(new Rect(map.x + 10f, map.y + 8f, map.width - 20f, 22f), "海图 · 木筏海域", 15, AccentColor);
            var chart = new Rect(map.x + 10f, map.y + 36f, map.width - 20f, 142f);
            Panel(chart, new Color(.08f, .22f, .27f, .95f));
            for (var i = 0; i < 5; i++)
                Panel(new Rect(chart.x + i * chart.width / 5f, chart.y, 1f, chart.height), new Color(.35f, .65f, .66f, .22f));
            for (var i = 0; i < 4; i++)
                Panel(new Rect(chart.x, chart.y + i * chart.height / 4f, chart.width, 1f), new Color(.35f, .65f, .66f, .22f));
            var nx = Mathf.InverseLerp(AquaOceanWorld.MinX, AquaOceanWorld.MaxX, manager.Player.Position.x);
            var ny = Mathf.InverseLerp(AquaOceanWorld.MinZ, AquaOceanWorld.MaxZ, manager.Player.Position.z);
            Panel(new Rect(Mathf.Lerp(chart.x, chart.xMax, nx) - 4f, Mathf.Lerp(chart.yMax, chart.y, ny) - 4f, 8f, 8f), AquaArt.Player);
            Label(new Rect(map.x + 10f, map.y + 183f, map.width - 20f, 20f),
                "X " + manager.Player.Position.x.ToString("0.0") + "  Y " + manager.Player.Position.z.ToString("0.0") + " · 木筏基地", 12, TextColor);
            Label(new Rect(map.x + 10f, map.y + 207f, map.width - 20f, 20f), "第 " +
                ((int)(manager.GameSeconds / S1ConfigRuntime.Current.gameDaySeconds) + 1) + " 日 · " +
                ((int)(manager.GameSeconds % S1ConfigRuntime.Current.gameDaySeconds) / 60).ToString("00") + ":" +
                ((int)(manager.GameSeconds % S1ConfigRuntime.Current.gameDaySeconds) % 60).ToString("00") + " · " +
                (S2GameplayController.Current?.TopStatusLine ?? (manager.IsNight ? "夜晚 / 晴天" : "白天 / 晴天")), 12, TextColor);
            Hover(map, "海图  X/Y 坐标与当前区域");
        }

        private void DrawInventory(S1GameManager manager)
        {
            var panel = hud.InventoryPanelRect;
            Panel(new Rect(0, 0, Screen.width, Screen.height), new Color(.02f, .05f, .07f, .58f));
            Frame(panel);
            Label(new Rect(panel.x + 12, panel.y + 7, panel.width - 24, 24), hud.InventoryTitle, 17, AccentColor);
            Label(new Rect(panel.x + 12, panel.y + 32, panel.width - 24, 22), hud.InventorySummary, 13, TextColor);
            if (manager.StoragePanelOpen)
            {
                for (var tab = 0; tab < 2; tab++)
                {
                    var rect = hud.StorageTabRect(tab);
                    Frame(rect, hud.StorageShowingBackpack == (tab == 1) ? ButtonSelected : ButtonColor);
                    Label(rect, tab == 0 ? "箱内 · 取出" : "背包 · 存入", 14, TextColor, TextAnchor.MiddleCenter);
                }
            }
            var slots = hud.GridSlots;
            for (var cell = 0; cell < hud.BackpackVisibleSlots; cell++)
            {
                var rect = hud.BackpackSlotRect(cell);
                var slot = hud.BackpackPageStart + cell;
                var locked = slot >= hud.GridCapacity;
                var entry = slot < slots.Count ? slots[slot] : null;
                Frame(rect, locked ? new Color(.08f, .11f, .14f, .96f) : entry != null && entry.itemId == hud.SelectedBackpackItem ? ButtonSelected : ButtonColor);
                if (entry != null && !locked)
                {
                    SpriteIcon(new Rect(rect.x + 12, rect.y + 3, rect.width - 24, rect.height - 21),
                        AquaSpriteFactory.Get(entry.itemId));
                    Label(new Rect(rect.x + 3, rect.y + rect.height - 20, rect.width - 6, 18),
                        "×" + entry.quantity, 12, TextColor, TextAnchor.MiddleCenter);
                    Hover(rect, AquaPlayerText.ItemName(entry.itemId) + " · " + entry.quantity + " 个");
                }
                else if (locked) Label(rect, "锁定", 11, DisabledText, TextAnchor.MiddleCenter);
            }
            Label(new Rect(panel.xMax - 270, panel.y + (manager.StoragePanelOpen ? 96 : 65), 250, 110), hud.BackpackItemDetail, 14, TextColor);
            if (!string.IsNullOrEmpty(hud.SelectedBackpackItem))
            {
                Label(new Rect(panel.xMax - 270, panel.y + (manager.StoragePanelOpen ? 190 : 158), 250, 20), "操作数量（点击输入）", 12, AccentColor);
                Button(hud.ItemQuantityRect(hud.SelectedBackpackItem), hud.QuantityLabel(hud.SelectedBackpackItem));
                foreach (var action in hud.InventoryActions)
                    Button(hud.ItemButtonRect(hud.SelectedBackpackItem, action), S1HudController.ItemActionLabel(action));
            }
            Label(hud.InventoryFeedbackRect, AquaPlayerText.Localize(manager.Status), 13, NightColor);
            Label(new Rect(panel.x + 12, panel.yMax - 66, panel.width - 24, 22), "滚轮翻页 · 每页 25 格 · 每格最多 99 个", 13, AccentColor);
            Button(hud.BackpackUpgradeRect, manager.StoragePanelOpen ? manager.StorageUpgradeLabel : manager.BackpackUpgradeLabel, fontSize: 13);
        }

        private void DrawSurvivalBar(S1GameManager manager)
        {
            var panel = AquaHudLayout.SurvivalPanel;
            Panel(panel, new Color(.03f, .09f, .13f, .94f));
            var ids = new[] { "canned_food", "clean_water", "medkit_basic" };
            var labels = new[] { "F 吃罐头", "G 喝净水", "H 用药物" };
            var names = new[] { "吃罐头", "喝净水", "使用药物" };
            for (var i = 0; i < ids.Length; i++)
            {
                var rect = AquaHudLayout.SurvivalButton(i);
                SpriteIcon(new Rect(rect.x + 12f, rect.y + 4f, rect.width - 24f, rect.height - 24f), AquaSpriteFactory.Get(ids[i]), manager.Inventory.Count(ids[i]) > 0);
                Label(new Rect(rect.x, rect.y + rect.height - 20f, rect.width, 18f), labels[i], 11, TextColor, TextAnchor.MiddleCenter);
                Hover(rect, names[i] + " · 按 " + labels[i].Substring(0, 1) + " · 持有 " + manager.Inventory.Count(ids[i]));
                if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && rect.Contains(new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y)))
                {
                    S1GameManager.ConsumePointerAction();
                    manager.TryUseItem(ids[i]);
                }
            }
        }

        private void DrawPause()
        {
            Panel(new Rect(0, 0, Screen.width, Screen.height), new Color(.02f, .05f, .07f, .64f));
            Frame(hud.PausePanelRect());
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
            // 保存/读取等操作的结果回显在暂停面板内，否则玩家点"保存游戏"后看不到任何确认。
            var status = hud.Manager != null ? hud.Manager.Status : null;
            if (!string.IsNullOrEmpty(status))
                Label(new Rect(panel.x + 16f, hint.yMax + 30f, panel.width - 32f, 24f), status, 15, AccentColor, TextAnchor.MiddleCenter);
        }
    }
}
