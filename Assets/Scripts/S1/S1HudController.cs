using System;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.S1
{
    public sealed class S1HudController : MonoBehaviour
    {
        private const int PauseOptionCount = 5;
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
        public string StageTitle { get; set; } = "AQUA APOCALYPSE · S1 最小生存闭环";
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
            if (!paused && manager != null && manager.InventoryPanelOpen && input != null && input.PrimaryActionFromPointer)
            {
                var position = input.Aim.ScreenPosition;
                var point = new Vector2(position.x, Screen.height - position.y);
                foreach (var item in S1ConfigRuntime.Current.items)
                foreach (var action in new[] { "deposit", "withdraw", "discard" })
                    if (ItemButtonRect(item.id, action).Contains(point)) DispatchItem(item.id, action);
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
                var position = input.Aim.ScreenPosition;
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
            GUI.Label(new Rect(18, 14, 540, 28), StageTitle, accent);
            GUI.Label(new Rect(18, 44, 700, 24),
                "HP " + manager.Vitals.hp.ToString("0") + "/" + cfg.hpMax.ToString("0") +
                "  饥饿 " + manager.Vitals.hunger.ToString("0") +
                "  口渴 " + manager.Vitals.thirst.ToString("0") +
                "  耐力 " + manager.Vitals.stamina.ToString("0") +
                "  负重 " + manager.Inventory.CurrentWeight.ToString("0.0") + "/" + manager.Inventory.Capacity.ToString("0.0"), small);
            GUI.Label(new Rect(18, 70, 700, 24), timeText + " · 打捞次数 " + manager.SalvageCount + " · 敌人 " + manager.ActiveEnemyCount, small);
            GUI.Label(new Rect(18, 96, Mathf.Max(500, Screen.width - 36), 24), "目标：" + manager.CurrentObjective, small);
            GUI.Label(new Rect(18, Screen.height - 80, Mathf.Max(600, Screen.width - 36), 24), "E设施/回收 · 左键抓钩/攻击 · B建造 · F食物 G饮水 H药品 · Tab仓储 · Esc暂停", small);
            GUI.Label(new Rect(18, Screen.height - 52, Mathf.Max(500, Screen.width - 36), 24), "状态：" + manager.Status, small);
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
            var items = S1ConfigRuntime.Current.items;
            var index = Array.FindIndex(items, x => x.id == itemId);
            if (index < 0) return new Rect();
            var left = Mathf.Max(10, Screen.width - 510);
            var column = action == "deposit" ? 0 : action == "withdraw" ? 1 : 2;
            return new Rect(left + 285 + column * 65, 170 + index * 25, 60, 23);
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
            0 => "继续游戏", 1 => "保存存档", 2 => "读取存档", 3 => "保存并返回标题", 4 => "保存并退出游戏", _ => string.Empty
        };
        private void DrawInventory(GUIStyle style)
        {
            var left = Mathf.Max(10, Screen.width - 510);
            GUI.Box(new Rect(left, 135, 495, 40 + S1ConfigRuntime.Current.items.Length * 25), "背包 / 仓储 · Tab关闭 · F食物 G饮水 H药品");
            var rows = S1ConfigRuntime.Current.items;
            for (var i = 0; i < rows.Length; i++)
            {
                var id = rows[i].id;
                var stored = manager.StorageEntries.FirstOrDefault(x => x.itemId == id)?.quantity ?? 0;
                GUI.Label(new Rect(left + 8, 170 + i * 25, 275, 24), id + "  " + manager.Inventory.Count(id) + " / " + stored, style);
                if (GUI.Button(ItemButtonRect(id, "deposit"), "存1")) DispatchItem(id, "deposit");
                if (GUI.Button(ItemButtonRect(id, "withdraw"), "取1")) DispatchItem(id, "withdraw");
                if (GUI.Button(ItemButtonRect(id, "discard"), "丢1")) DispatchItem(id, "discard");
            }
        }
        private void DispatchItem(string id, string action)
        {
            if (itemClickFrame == Time.frameCount) return;
            itemClickFrame = Time.frameCount;
            if (action == "discard") manager.TryDiscard(id);
            else manager.TryTransferStorage(id, 1, action == "deposit");
        }
    }
}
