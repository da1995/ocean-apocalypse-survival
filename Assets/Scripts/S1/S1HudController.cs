using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Aqua.S1
{
    public sealed class S1HudController : MonoBehaviour
    {
        private const int PauseOptionCount = 7;
        private S1GameManager manager;
        private bool paused;
        private bool navigationReady = true;
        private int selectedPauseOption;
        private S0InputService input;
        private Action resumeAction;
        private Action saveAction;
        private Action loadAction;
        private Action returnToTitleAction;
        private Action quitAction;
        private int itemClickFrame = -1;
        private string quantityItemId;
        private string quantityBuffer = string.Empty;
        private bool replaceQuantityOnType;
        private string selectedBackpackItem;
        private int backpackPage;
        private bool storageShowingBackpack;
        private bool wasStorageOpen;
        private const int BackpackVisibleCount = 25;
        private const int BackpackColumns = 5;
        public string SelectedBackpackItem => selectedBackpackItem;
        private readonly Dictionary<string, string> quantities = new Dictionary<string, string>();
        public string[] InventoryActions => manager != null && manager.StoragePanelOpen
            ? new[] { "deposit", "withdraw", "discard" } : CanUseSelectedItem ? new[] { "use", "discard" } : new[] { "discard" };
        private bool CanUseSelectedItem => S1ConfigRuntime.Current.items.Any(item => item.id == selectedBackpackItem &&
            !item.polluted && (item.hpRestore > 0 || item.hungerRestore > 0 || item.thirstRestore > 0));
        public bool StorageShowingBackpack => storageShowingBackpack;
        public string InventoryTitle => manager.StoragePanelOpen ? "储物箱 · 等级 " + manager.StorageLevel + " · Esc 关闭" : "随身背包 · Tab / Esc 关闭";
        public string InventorySummary => manager.StoragePanelOpen
            ? "箱内 " + manager.StorageUsedSlots + "/" + manager.StorageSlotCapacity + " 格 · 背包 " + manager.InventoryUsedSlots + "/" + manager.InventorySlotCapacity + " 格 · 第 " + (backpackPage + 1) + "/" + BackpackPageCount + " 页"
            : "负重 " + manager.Inventory.CurrentWeight.ToString("0.0") + "/" + manager.Inventory.Capacity.ToString("0.0") +
                " kg · 格子 " + manager.InventoryUsedSlots + "/" + manager.InventorySlotCapacity + "/100 · 第 " + (backpackPage + 1) + "/" + BackpackPageCount + " 页 · 移速 " + (manager.Inventory.MovementMultiplier * 100f).ToString("0") + "%";
        public int GridCapacity => manager.StoragePanelOpen && !storageShowingBackpack ? manager.StorageSlotCapacity : manager.InventorySlotCapacity;
        public List<S1InventoryEntry> GridSlots => manager.StoragePanelOpen && !storageShowingBackpack ? manager.StorageGridSlots : manager.Inventory.ToBackpackSlots();
        public int BackpackPageCount => manager == null ? 1 : Mathf.Max(1, Mathf.CeilToInt(GridCapacity / (float)BackpackVisibleCount));
        public int BackpackPageStart => backpackPage * BackpackVisibleCount;
        public int BackpackVisibleSlots => BackpackVisibleCount;
        public string ItemInventoryLabel(string id) => AquaPlayerText.ItemName(id) + "  " + manager.Inventory.Count(id) +
            (manager.StoragePanelOpen ? " / " + (manager.StorageEntries.FirstOrDefault(entry => entry.itemId == id)?.quantity ?? 0) : string.Empty);
        public static string ItemActionLabel(string action) => action == "deposit" ? "存入" : action == "withdraw" ? "取出" : action == "use" ? "使用 ×1" : "丢弃";
        public string StageTitle { get; set; } = "海上末日：孤单浮城 · S1 最小生存闭环";
        public bool ShowNightNotice { get; set; } = true;
        /// <summary>Set by the UGUI presentation layer so the legacy IMGUI pass stops drawing. All input
        /// polling and the public rect contracts below stay identical; only the draw backend changes.</summary>
        public bool ImguiSuppressed { get; set; }

        private void Start() => input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();

        public void Configure(S1GameManager owner) => manager = owner;
        public S1GameManager Manager => manager;
        public bool IsPaused => paused;

        public void SetPaused(bool value)
        {
            paused = value;
            if (!value)
            {
                selectedPauseOption = 0;
                navigationReady = true;
            }
        }

        public void ConfigurePauseActions(Action resume, Action save, Action load, Action returnToTitle, Action quit)
        {
            resumeAction = resume;
            saveAction = save;
            loadAction = load;
            returnToTitleAction = returnToTitle;
            quitAction = quit;
        }

        private void Update()
        {
            if (manager != null && manager.StoragePanelOpen != wasStorageOpen)
            {
                wasStorageOpen = manager.StoragePanelOpen;
                storageShowingBackpack = false;
                selectedBackpackItem = null;
                quantityItemId = null;
                backpackPage = 0;
            }
            if (!paused && manager != null && manager.InventoryPanelOpen && input != null)
            {
                backpackPage = Mathf.Clamp(backpackPage, 0, BackpackPageCount - 1);
                if (Mouse.current != null)
                {
                    var pointer = Mouse.current.position.ReadValue();
                    var point = new Vector2(pointer.x, Screen.height - pointer.y);
                    if (InventoryPanelRect.Contains(point))
                    {
                        var scroll = Mouse.current.scroll.ReadValue().y;
                        if (Mathf.Abs(scroll) > 0.01f)
                            backpackPage = Mathf.Clamp(backpackPage - (scroll > 0f ? 1 : -1), 0, BackpackPageCount - 1);
                    }
                }
                if (ImguiSuppressed) ReadQuantityInput();
                if (input.PrimaryActionFromPointer && !S1GameManager.PointerActionConsumed)
                {
                    var position = input.Aim.ScreenPosition;
                    var point = new Vector2(position.x, Screen.height - position.y);
                    if (manager.StoragePanelOpen)
                    {
                        for (var tab = 0; tab < 2; tab++)
                            if (StorageTabRect(tab).Contains(point))
                            { SelectStorageTab(tab == 1); S1GameManager.ConsumePointerAction(); return; }
                    }
                    if (!manager.StoragePanelOpen && BackpackUpgradeRect.Contains(point))
                    { S1GameManager.ConsumePointerAction(); manager.TryExpandBackpackWithMaterials(); return; }
                    var slots = GridSlots;
                    for (var cell = 0; cell < BackpackVisibleCount; cell++)
                    {
                        if (!BackpackSlotRect(cell).Contains(point)) continue;
                        var slot = BackpackPageStart + cell;
                        selectedBackpackItem = slot < GridCapacity && slot < slots.Count ? slots[slot].itemId : null;
                        quantityItemId = null;
                        S1GameManager.ConsumePointerAction(); return;
                    }
                    if (ImguiSuppressed && manager.StoragePanelOpen && StorageUpgradeRect.Contains(point))
                    {
                        DispatchStorageUpgrade();
                        return;
                    }
                    foreach (var item in S1ConfigRuntime.Current.items)
                    {
                        if (item.id != selectedBackpackItem) continue;
                        if (ItemQuantityRect(item.id).Contains(point))
                        {
                            quantityItemId = item.id;
                            quantityBuffer = quantities.TryGetValue(item.id, out var value) ? value : "1";
                            replaceQuantityOnType = true;
                            itemClickFrame = Time.frameCount;
                            S1GameManager.ConsumePointerAction();
                            return;
                        }
                        foreach (var action in InventoryActions)
                            if (ImguiSuppressed && ItemButtonRect(item.id, action).Contains(point))
                            {
                                DispatchItem(item.id, action);
                                return;
                            }
                    }
                }
            }
            if (!paused || S0WorldState.Current != GameStateId.PauseMenu || input == null)
                return;

            var move = input.Move;
            if (Mathf.Abs(move.y) < 0.5f)
                navigationReady = true;
            else if (navigationReady)
            {
                selectedPauseOption = (selectedPauseOption + (move.y < 0f ? 1 : PauseOptionCount - 1)) % PauseOptionCount;
                navigationReady = false;
            }

            var keyboardOrGamepadConfirm =
                (input.WasPressed(InputActionId.PrimaryAction) && !input.PrimaryActionFromPointer) ||
                input.WasPressed(InputActionId.Interact);
            if (keyboardOrGamepadConfirm)
                ActivateSelectedPauseOption();

            // When the UGUI layer owns drawing there is no GUI.Button to catch pause clicks, so mirror the
            // legacy mouse behaviour here against the same rects. Default IMGUI path is untouched.
            if (ImguiSuppressed && input.PrimaryActionFromPointer && itemClickFrame != Time.frameCount)
            {
                var position = input.PointerPosition;
                var point = new Vector2(position.x, Screen.height - position.y);
                for (var option = 0; option < PauseOptionCount; option++)
                    if (PauseButtonRect(option).Contains(point))
                    {
                        itemClickFrame = Time.frameCount;
                        selectedPauseOption = option;
                        ActivateSelectedPauseOption();
                        break;
                    }
            }
        }

        private void ActivateSelectedPauseOption()
        {
            switch (selectedPauseOption)
            {
                case 0: resumeAction?.Invoke(); break;
                case 1: saveAction?.Invoke(); break;
                case 2: loadAction?.Invoke(); break;
                case 3: returnToTitleAction?.Invoke(); break;
                case 4: quitAction?.Invoke(); break;
                case 5: manager?.ReturnToTitleWithoutSaving(); break;
                case 6: manager?.QuitWithoutSaving(); break;
            }
        }

        private void OnGUI()
        {
            if (ImguiSuppressed) return;
            GUI.depth = 0;
            if (manager == null || manager.Vitals == null) return;
            var small = new GUIStyle(GUI.skin.label) { fontSize = 15, normal = { textColor = new Color(0.93f, 0.97f, 0.95f) } };
            var accent = new GUIStyle(small) { fontSize = 17, normal = { textColor = new Color(0.55f, 0.90f, 0.82f) } };
            var cfg = S1ConfigRuntime.Current;
            var phase = manager.IsNight ? "夜晚" : "白天";
            var day = Mathf.FloorToInt((float)(manager.GameSeconds / cfg.gameDaySeconds)) + 1;
            var clock = manager.GameSeconds % cfg.gameDaySeconds;
            var timeText = "第 " + day + " 日 · " + phase + " · " + ((int)clock / 60).ToString("00") + ":" + ((int)clock % 60).ToString("00");
            GUI.Label(new Rect(18, 44, 700, 24),
                "生命 " + manager.Vitals.hp.ToString("0") + "/" + cfg.hpMax.ToString("0") +
                "  饥饿 " + manager.Vitals.hunger.ToString("0") +
                "  口渴 " + manager.Vitals.thirst.ToString("0") +
                "  耐力 " + manager.Vitals.stamina.ToString("0") +
                "  背包 " + manager.InventoryUsedSlots + "/" + manager.InventorySlotCapacity + " 种", small);
            GUI.Label(new Rect(18, 70, 700, 24), timeText + " · 打捞次数 " + manager.SalvageCount + " · 敌人 " + manager.ActiveEnemyCount, small);
            GUI.Label(new Rect(18, 96, Mathf.Max(500, Screen.width - 36), 24), "目标：" + manager.CurrentObjective, small);
            GUI.Label(new Rect(18, Screen.height - 80, Mathf.Max(600, Screen.width - 36), 24), "E设施/储物箱/NPC · 左键抓钩/攻击 · B建造 · F食物 G饮水 H药品 · Tab背包 · Esc关闭/暂停", small);
            GUI.Label(new Rect(18, Screen.height - 52, Mathf.Max(500, Screen.width - 36), 24), "状态：" + AquaPlayerText.Localize(manager.Status), small);
            if (manager.IsNight && ShowNightNotice)
                GUI.Label(new Rect(Screen.width - 250, 18, 220, 30), "夜晚 · 注意敌人", new GUIStyle(accent) { normal = { textColor = new Color(1f, 0.76f, 0.42f) } });
            if (manager.IsDead)
                GUI.Label(new Rect(Screen.width * 0.5f - 160f, Screen.height * 0.5f - 20f, 320f, 40f), "回到回收标记按 E", new GUIStyle(accent) { alignment = TextAnchor.MiddleCenter, fontSize = 21 });

            if (!paused && manager.InventoryPanelOpen) DrawInventory(small);
            if (!paused)
                return;

            var panelWidth = Mathf.Min(380f, Screen.width - 32f);
            var panelLeft = (Screen.width - panelWidth) * 0.5f;
            var buttonHeight = 42f;
            var gap = 8f;
            var totalHeight = buttonHeight * PauseOptionCount + gap * (PauseOptionCount - 1) + 70f;
            var panelTop = (Screen.height - totalHeight) * 0.5f;
            GUI.Box(new Rect(panelLeft - 16f, panelTop - 14f, panelWidth + 32f, totalHeight + 28f), string.Empty);
            GUI.Label(new Rect(panelLeft, panelTop, panelWidth, 34f), "暂停", new GUIStyle(accent) { alignment = TextAnchor.MiddleCenter, fontSize = 22 });

            var oldEnabled = GUI.enabled;
            GUI.enabled = true;
            DrawPauseButton(panelLeft, panelTop + 40f, panelWidth, buttonHeight, 0, "继续游戏", resumeAction);
            DrawPauseButton(panelLeft, panelTop + 40f + buttonHeight + gap, panelWidth, buttonHeight, 1, "保存存档", saveAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 2f, panelWidth, buttonHeight, 2, "读取存档", loadAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 3f, panelWidth, buttonHeight, 3, "保存并返回标题", returnToTitleAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 4f, panelWidth, buttonHeight, 4, "保存并退出游戏", quitAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 5f, panelWidth, buttonHeight, 5, "不保存返回标题", manager.ReturnToTitleWithoutSaving);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 6f, panelWidth, buttonHeight, 6, "不保存退出游戏", manager.QuitWithoutSaving);
            GUI.enabled = oldEnabled;
            GUI.Label(new Rect(panelLeft, panelTop + totalHeight - 24f, panelWidth, 22f), "方向键选择 · Enter / E 确认 · Esc 继续游戏", small);
        }

        private void DrawPauseButton(float x, float y, float width, float height, int option, string label, Action action)
        {
            var previousEnabled = GUI.enabled;
            GUI.enabled = action != null;
            var text = selectedPauseOption == option ? "> " + label : label;
            if (GUI.Button(new Rect(x, y, width, height), text))
                action?.Invoke();
            GUI.enabled = previousEnabled;
        }

        public Rect ItemButtonRect(string itemId, string action)
        {
            if (!manager.StoragePanelOpen) return new Rect(InventoryPanelRect.xMax - 270,
                InventoryPanelRect.y + 220 + (action == "discard" && CanUseSelectedItem ? 36 : 0), 250, 28);
            var panel = InventoryPanelRect;
            var column = action == "deposit" ? 0 : action == "withdraw" ? 1 : 2;
            return new Rect(panel.xMax - 270 + column * 84, panel.y + 252, 78, 30);
        }
        public Rect ItemQuantityRect(string itemId)
        {
            return new Rect(InventoryPanelRect.xMax - 270, InventoryPanelRect.y + (manager.StoragePanelOpen ? 212 : 180), 100, 28);
        }
        public const float InventoryRowsTop = 58f;
        public float InventoryRowHeight => Mathf.Clamp((Screen.height - 174f) / Mathf.Max(1, S1ConfigRuntime.Current.items.Length), 17f, 25f);
        public int InventoryRowFontSize => InventoryRowHeight < 21f ? 12 : 15;
        public string QuantityLabel(string itemId)
        {
            var value = quantityItemId == itemId ? quantityBuffer : quantities.TryGetValue(itemId, out var stored) ? stored : "1";
            return quantityItemId == itemId ? (string.IsNullOrEmpty(value) ? "输入" : value) + " |" : value;
        }
        public Rect InventoryPanelRect
        {
            get
            {
                var gridHeight = Mathf.Min(manager.StoragePanelOpen ? 490f : 460f, Screen.height - 120f);
                var width = Mathf.Min(620f, Screen.width - 32f);
                return new Rect((Screen.width - width) * 0.5f, Mathf.Max(60f, (Screen.height - gridHeight) * 0.5f), width, gridHeight);
            }
        }
        public Rect StorageUpgradeRect => BackpackUpgradeRect;
        public Rect StorageTabRect(int index) => new Rect(InventoryPanelRect.x + 12 + index * 146, InventoryPanelRect.y + 58, 138, 28);
        public Rect InventoryFeedbackRect => new Rect(InventoryPanelRect.x + 12, InventoryPanelRect.yMax - 111, InventoryPanelRect.width - 24, 40);
        public void SelectStorageTab(bool backpack)
        { storageShowingBackpack = backpack; backpackPage = 0; selectedBackpackItem = null; quantityItemId = null; }
        public Rect BackpackUpgradeRect => new Rect(InventoryPanelRect.x + 12, InventoryPanelRect.yMax - 38, InventoryPanelRect.width - 24, 28);
        public Rect BackpackSlotRect(int index)
        {
            var panel = InventoryPanelRect;
            var top = manager.StoragePanelOpen ? 94 : 58;
            var side = Mathf.Min((panel.height - top - 122) / 5f, (panel.width - 290) / BackpackColumns);
            return new Rect(panel.x + 12 + index % BackpackColumns * side, panel.y + top + index / BackpackColumns * side, side - 5, side - 5);
        }

        // Pause-panel geometry shared by the IMGUI pass, the pointer handler and the UGUI renderer so all
        // three stay pixel-identical. Mirrors the layout literals used in OnGUI.
        public int PauseOptions => PauseOptionCount;
        public int SelectedPauseOption => selectedPauseOption;
        public Rect PausePanelRect()
        {
            var panelWidth = Mathf.Min(380f, Screen.width - 32f);
            var panelLeft = (Screen.width - panelWidth) * 0.5f;
            var totalHeight = 42f * PauseOptionCount + 8f * (PauseOptionCount - 1) + 70f;
            var panelTop = (Screen.height - totalHeight) * 0.5f;
            return new Rect(panelLeft - 16f, panelTop - 14f, panelWidth + 32f, totalHeight + 28f);
        }
        public Rect PauseButtonRect(int option)
        {
            var panelWidth = Mathf.Min(380f, Screen.width - 32f);
            var panelLeft = (Screen.width - panelWidth) * 0.5f;
            var totalHeight = 42f * PauseOptionCount + 8f * (PauseOptionCount - 1) + 70f;
            var panelTop = (Screen.height - totalHeight) * 0.5f;
            return new Rect(panelLeft, panelTop + 40f + (42f + 8f) * option, panelWidth, 42f);
        }
        public static string PauseLabel(int option) => option switch
        {
            0 => "继续游戏", 1 => "保存存档", 2 => "读取存档", 3 => "保存并返回标题", 4 => "保存并退出游戏",
            5 => "不保存返回标题", 6 => "不保存退出游戏", _ => string.Empty
        };
        private void DrawInventory(GUIStyle style)
        {
            var panel = InventoryPanelRect;
            GUI.Box(panel, InventoryTitle);
            GUI.Label(new Rect(panel.x + 12, panel.y + 30, panel.width - 24, 24), InventorySummary, style);
            if (manager.StoragePanelOpen)
            {
                if (GUI.Button(StorageTabRect(0), "箱内 · 取出")) SelectStorageTab(false);
                if (GUI.Button(StorageTabRect(1), "背包 · 存入")) SelectStorageTab(true);
            }
            var slots = GridSlots;
            for (var cell = 0; cell < BackpackVisibleCount; cell++)
            {
                var slot = BackpackPageStart + cell;
                var label = slot >= GridCapacity ? "锁定" : slot < slots.Count ? AquaPlayerText.ItemName(slots[slot].itemId) + "\n×" + slots[slot].quantity : "";
                if (GUI.Button(BackpackSlotRect(cell), label)) selectedBackpackItem = slot < GridCapacity && slot < slots.Count ? slots[slot].itemId : null;
            }
            GUI.Label(new Rect(panel.xMax - 270, panel.y + 96, 250, 110), BackpackItemDetail, style);
            if (!string.IsNullOrEmpty(selectedBackpackItem))
            {
                if (quantityItemId != selectedBackpackItem)
                {
                    quantityItemId = selectedBackpackItem;
                    quantityBuffer = quantities.TryGetValue(quantityItemId, out var saved) ? saved : "1";
                }
                quantityBuffer = GUI.TextField(ItemQuantityRect(selectedBackpackItem), quantityBuffer, 10);
                quantities[quantityItemId] = quantityBuffer;
                foreach (var action in InventoryActions)
                    if (GUI.Button(ItemButtonRect(selectedBackpackItem, action), ItemActionLabel(action))) DispatchItem(selectedBackpackItem, action);
            }
            GUI.Label(InventoryFeedbackRect, AquaPlayerText.Localize(manager.Status), new GUIStyle(style) { wordWrap = true });
            GUI.Label(new Rect(panel.x + 12, panel.yMax - 66, panel.width - 24, 22), "滚轮翻页 · 每页 25 格 · 每格最多 99 个", style);
            if (GUI.Button(BackpackUpgradeRect, manager.StoragePanelOpen ? manager.StorageUpgradeLabel : manager.BackpackUpgradeLabel))
            {
                if (manager.StoragePanelOpen) DispatchStorageUpgrade(); else manager.TryExpandBackpackWithMaterials();
            }
        }
        public string BackpackItemDetail => string.IsNullOrEmpty(selectedBackpackItem)
            ? (manager.StoragePanelOpen ? "选择箱内物品取出\n切到背包物品存入\n丢弃仅移除箱内物品" : "点击物品格查看详情\n每格同类物品最多99个\n超重仍可拾取，移速最低20%")
            : AquaPlayerText.ItemName(selectedBackpackItem) + "\n背包：" + manager.Inventory.Count(selectedBackpackItem) +
                (manager.StoragePanelOpen ? " · 箱内：" + (manager.StorageEntries.FirstOrDefault(x => x.itemId == selectedBackpackItem)?.quantity ?? 0) : "") +
                "\n单件：" + manager.Inventory.Weight(selectedBackpackItem).ToString("0.00") + " kg\n总重：" +
                (manager.Inventory.Weight(selectedBackpackItem) * manager.Inventory.Count(selectedBackpackItem)).ToString("0.00") + " kg";
        private void DispatchStorageUpgrade()
        {
            if (!manager.StoragePanelOpen) return;
            if (itemClickFrame == Time.frameCount) return;
            itemClickFrame = Time.frameCount;
            S1GameManager.ConsumePointerAction();
            manager.TryExpandStorageWithMaterials();
        }
        private void DispatchItem(string id, string action)
        {
            if (itemClickFrame == Time.frameCount) return;
            itemClickFrame = Time.frameCount;
            S1GameManager.ConsumePointerAction();
            if (action == "use") { manager.TryUseItem(id); return; }
            if (!TryReadQuantity(id, out var quantity)) return;
            if (action == "discard")
            {
                if (manager.StoragePanelOpen) manager.TryDiscardStored(id, quantity);
                else manager.TryDiscard(id, quantity);
            }
            else manager.TryTransferStorage(id, quantity, action == "deposit");
        }
        private bool TryReadQuantity(string id, out int quantity)
        {
            quantity = 1;
            var value = quantityItemId == id ? quantityBuffer : quantities.TryGetValue(id, out var stored) ? stored : "1";
            if (string.IsNullOrWhiteSpace(value)) value = "1";
            if (!int.TryParse(value, out quantity) || quantity <= 0)
            {
                manager.SetCombatStatus("数量必须是大于0的整数");
                return false;
            }
            quantities[id] = value;
            return true;
        }
        private void ReadQuantityInput()
        {
            if (string.IsNullOrEmpty(quantityItemId) || Keyboard.current == null) return;
            var keyboard = Keyboard.current;
            if (keyboard.backspaceKey.wasPressedThisFrame)
            {
                replaceQuantityOnType = false;
                quantityBuffer = quantityBuffer.Length == 0 ? string.Empty : quantityBuffer.Substring(0, quantityBuffer.Length - 1);
            }
            if (keyboard.deleteKey.wasPressedThisFrame) { quantityBuffer = string.Empty; replaceQuantityOnType = false; }
            var keys = new[] { keyboard.digit0Key, keyboard.digit1Key, keyboard.digit2Key, keyboard.digit3Key,
                keyboard.digit4Key, keyboard.digit5Key, keyboard.digit6Key, keyboard.digit7Key, keyboard.digit8Key, keyboard.digit9Key };
            for (var digit = 0; digit < keys.Length; digit++)
                if (keys[digit].wasPressedThisFrame) AppendQuantityDigit(digit);
            var numpadKeys = new[] { keyboard.numpad0Key, keyboard.numpad1Key, keyboard.numpad2Key, keyboard.numpad3Key,
                keyboard.numpad4Key, keyboard.numpad5Key, keyboard.numpad6Key, keyboard.numpad7Key, keyboard.numpad8Key, keyboard.numpad9Key };
            for (var digit = 0; digit < numpadKeys.Length; digit++)
                if (numpadKeys[digit].wasPressedThisFrame) AppendQuantityDigit(digit);
            quantities[quantityItemId] = quantityBuffer;
        }
        private void AppendQuantityDigit(int digit)
        {
            if (replaceQuantityOnType) { quantityBuffer = string.Empty; replaceQuantityOnType = false; }
            if (quantityBuffer.Length < 10) quantityBuffer += digit.ToString();
        }
    }
}
