using System;
using Aqua.Core;
using Aqua.Input;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.UI
{
    public sealed class S0HudController : MonoBehaviour
    {
        private const int PauseOptionCount = 4;
        private string status = "Initializing";
        private bool paused;
        private bool navigationReady = true;
        private int selectedPauseOption;
        private int pausePointerFrame = -1;
        private S0InputService input;
        private Action resumeAction;
        private Action saveAction;
        private Action returnToTitleAction;
        private Action quitAction;

        /// <summary>Set by the UGUI presentation layer so the legacy IMGUI pass stops drawing. All input
        /// polling and the public rect contracts below stay identical; only the draw backend changes.</summary>
        public bool ImguiSuppressed { get; set; }
        public string Status => status;
        public bool IsPaused => paused;
        public int PauseOptions => PauseOptionCount;
        public int SelectedPauseOption => selectedPauseOption;
        public string DeviceLabel => input != null ? input.Device.ToString() : null;
        public string WorldStateLabel => (paused ? GameStateId.PauseMenu : S0WorldState.Current).ToString();
        public bool PauseOptionEnabled(int option) => PauseActionFor(option) != null;
        public static string PauseLabel(int option) => option switch
        {
            0 => "继续", 1 => "保存", 2 => "保存并返回标题", 3 => "保存并退出", _ => string.Empty
        };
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
        private Action PauseActionFor(int option) => option switch
        {
            0 => resumeAction, 1 => saveAction, 2 => returnToTitleAction, 3 => quitAction, _ => null
        };

        private void Start() => input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();

        public void SetStatus(string value) => status = value;

        public void SetPaused(bool value)
        {
            paused = value;
            if (!value)
            {
                selectedPauseOption = 0;
                navigationReady = true;
            }
        }

        public void ConfigurePauseActions(Action resume, Action save, Action returnToTitle, Action quit)
        {
            resumeAction = resume;
            saveAction = save;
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

            // When the UGUI layer owns drawing there is no GUI.Button to catch pause clicks, so mirror the
            // legacy mouse behaviour here against the same rects. Default IMGUI path is untouched.
            if (ImguiSuppressed && input.PrimaryActionFromPointer && pausePointerFrame != Time.frameCount)
            {
                var position = input.Aim.ScreenPosition;
                var point = new Vector2(position.x, Screen.height - position.y);
                for (var option = 0; option < PauseOptionCount; option++)
                    if (PauseButtonRect(option).Contains(point) && PauseOptionEnabled(option))
                    {
                        pausePointerFrame = Time.frameCount;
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
                case 2: returnToTitleAction?.Invoke(); break;
                case 3: quitAction?.Invoke(); break;
            }
        }

        private void OnGUI()
        {
            if (ImguiSuppressed) return;
            var header = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                normal = { textColor = new Color(0.93f, 0.96f, 0.94f) }
            };
            var small = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                normal = { textColor = new Color(0.80f, 0.90f, 0.87f) }
            };
            GUI.Label(new Rect(18, 16, 420, 28), "AQUA APOCALYPSE · S0", header);
            GUI.Label(new Rect(18, 44, 650, 24),
                "状态: " + (paused ? GameStateId.PauseMenu : S0WorldState.Current) + " · 场景: " + SceneManager.GetActiveScene().name,
                small);
            GUI.Label(new Rect(18, 70, 600, 24), "移动 WASD · 指向 鼠标 · E 交互 · Esc 暂停", small);
            GUI.Label(new Rect(18, Screen.height - 54, Mathf.Max(320, Screen.width - 36), 24), "最近状态: " + status, small);
            if (input != null)
                GUI.Label(new Rect(Screen.width - 250, 18, 232, 24), "设备: " + input.Device, small);

            if (!paused)
                return;

            var panelWidth = Mathf.Min(380f, Screen.width - 32f);
            var panelLeft = (Screen.width - panelWidth) * 0.5f;
            var buttonHeight = 42f;
            var gap = 8f;
            var totalHeight = buttonHeight * PauseOptionCount + gap * (PauseOptionCount - 1) + 70f;
            var panelTop = (Screen.height - totalHeight) * 0.5f;
            GUI.Box(new Rect(panelLeft - 16f, panelTop - 14f, panelWidth + 32f, totalHeight + 28f), string.Empty);
            GUI.Label(new Rect(panelLeft, panelTop, panelWidth, 34f), "暂停", new GUIStyle(header) { alignment = TextAnchor.MiddleCenter, fontSize = 22 });

            var oldEnabled = GUI.enabled;
            GUI.enabled = true;
            DrawPauseButton(panelLeft, panelTop + 40f, panelWidth, buttonHeight, 0, "继续", resumeAction);
            DrawPauseButton(panelLeft, panelTop + 40f + buttonHeight + gap, panelWidth, buttonHeight, 1, "保存", saveAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 2f, panelWidth, buttonHeight, 2, "保存并返回标题", returnToTitleAction);
            DrawPauseButton(panelLeft, panelTop + 40f + (buttonHeight + gap) * 3f, panelWidth, buttonHeight, 3, "保存并退出", quitAction);
            GUI.enabled = oldEnabled;
            GUI.Label(new Rect(panelLeft, panelTop + totalHeight - 24f, panelWidth, 22f), "方向键选择 · Enter / E 确认 · Esc 恢复", small);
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
