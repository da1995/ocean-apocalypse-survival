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

        private void Start() => input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();

        public void Configure(S1GameManager owner) => manager = owner;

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
            if (manager == null || manager.Vitals == null) return;
            var small = new GUIStyle(GUI.skin.label) { fontSize = 15, normal = { textColor = new Color(0.93f, 0.97f, 0.95f) } };
            var accent = new GUIStyle(small) { fontSize = 17, normal = { textColor = new Color(0.55f, 0.90f, 0.82f) } };
            var cfg = S1ConfigRuntime.Current;
            var phase = manager.IsNight ? "夜晚" : "白天";
            var day = Mathf.FloorToInt((float)(manager.GameSeconds / cfg.gameDaySeconds)) + 1;
            var clock = manager.GameSeconds % cfg.gameDaySeconds;
            var timeText = "第 " + day + " 日 · " + phase + " · " + (clock / 60f).ToString("00") + ":" + (clock % 60f).ToString("00");
            GUI.Label(new Rect(18, 14, 540, 28), "AQUA APOCALYPSE · S1 最小生存闭环", accent);
            GUI.Label(new Rect(18, 44, 700, 24),
                "HP " + manager.Vitals.hp.ToString("0") + "/" + cfg.hpMax.ToString("0") +
                "  饥饿 " + manager.Vitals.hunger.ToString("0") +
                "  口渴 " + manager.Vitals.thirst.ToString("0") +
                "  耐力 " + manager.Vitals.stamina.ToString("0") +
                "  负重 " + manager.Inventory.CurrentWeight.ToString("0.0") + "/" + manager.Inventory.Capacity.ToString("0.0"), small);
            GUI.Label(new Rect(18, 70, 700, 24), timeText + " · 打捞 " + manager.SalvageCount + "/3 · 敌人 " + manager.ActiveEnemyCount, small);
            GUI.Label(new Rect(18, 96, Mathf.Max(500, Screen.width - 36), 24), "目标：打捞 3 次 → 污染水 → 建净水器(B) → 净水/制作 → 遭遇敌人 → 返航过夜", small);
            GUI.Label(new Rect(18, Screen.height - 80, Mathf.Max(600, Screen.width - 36), 24), "E 交互/拾取/饮水 · 鼠标左键 抓钩/攻击 · B 建造 · Tab 库存 · Esc 暂停", small);
            GUI.Label(new Rect(18, Screen.height - 52, Mathf.Max(500, Screen.width - 36), 24), "状态：" + manager.Status, small);
            if (manager.IsNight)
                GUI.Label(new Rect(Screen.width - 250, 18, 220, 30), "夜晚 · 视野缩小", new GUIStyle(accent) { normal = { textColor = new Color(1f, 0.76f, 0.42f) } });
            if (manager.IsDead)
                GUI.Label(new Rect(Screen.width * 0.5f - 160f, Screen.height * 0.5f - 20f, 320f, 40f), "死亡回收：回到木筏按 E", new GUIStyle(accent) { alignment = TextAnchor.MiddleCenter, fontSize = 21 });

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
    }
}
