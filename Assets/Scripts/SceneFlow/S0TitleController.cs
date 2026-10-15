using System;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using UnityEngine;

namespace Aqua.SceneFlow
{
    public static class S0TitleFlowRules
    {
        public const string FallbackGameplayScene = "S1Gameplay";

        public static string ResolveGameplayScene(ITitleGameSource source)
        {
            return source != null && !string.IsNullOrWhiteSpace(source.GameplaySceneId)
                ? source.GameplaySceneId
                : FallbackGameplayScene;
        }

        public static bool CanContinue(ITitleGameSource source)
        {
            return source != null && source.HasValidSave;
        }
    }

    public sealed class S0TitleController : MonoBehaviour
    {
        private const int OptionCount = 4;
        private bool deleteConfirmation;
        private S0InputService input;
        private ITitleGameSource gameSource;
        private string status;
        private int selectedOption;
        private bool navigationReady = true;
        private bool requestSent;
        private Font chineseFont;

        private void Awake()
        {
            chineseFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Noto Sans CJK SC", "Arial Unicode MS" }, 16);
            if (chineseFont == null) return;
            const string glyphs = "海上末日孤单浮城水世界生存最小闭环初始化失败尚未完成发现有效档可继续没有无的新游戏开始退出方向键选择确认构建加载暂不请重启：·S0-LOCALWASDEnterE/>";
            foreach (var size in new[] { 13, 16, 30 }) chineseFont.RequestCharactersInTexture(glyphs, size);
        }

        private void OnDestroy()
        {
            if (chineseFont != null) Destroy(chineseFont);
        }

        private bool CanStart => S0RuntimeConfig.IsReady && S0Bootstrap.Instance != null && !S0Bootstrap.Instance.IsLoading;
        private bool CanContinue => CanStart && S0TitleFlowRules.CanContinue(gameSource);

        private void Start()
        {
            Time.timeScale = 1f;
            S0WorldState.Current = GameStateId.Title;
            input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            gameSource = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                .OfType<ITitleGameSource>()
                .FirstOrDefault();
            RefreshContinueState();
        }

        private void Update()
        {
            if (requestSent || S0WorldState.Current != GameStateId.Title)
                return;
            if (deleteConfirmation)
            {
                if (UnityEngine.InputSystem.Keyboard.current?.escapeKey.wasPressedThisFrame == true) deleteConfirmation = false;
                return;
            }

            var move = input != null ? input.Move : Vector2.zero;
            if (Mathf.Abs(move.y) < 0.5f)
                navigationReady = true;
            else if (navigationReady)
            {
                selectedOption = (selectedOption + (move.y < 0f ? 1 : OptionCount - 1)) % OptionCount;
                navigationReady = false;
            }

            if (input != null && ((input.WasPressed(InputActionId.PrimaryAction) && !input.PrimaryActionFromPointer) ||
                                  input.WasPressed(InputActionId.Interact)))
                ActivateSelectedOption();
        }

        private void RefreshContinueState()
        {
            status = CanContinue ? "发现有效存档 · 可继续" : "没有可继续的存档";
        }

        private void ActivateSelectedOption()
        {
            switch (selectedOption)
            {
                case 0: StartNewGame(); break;
                case 1: ContinueGame(); break;
                case 2: deleteConfirmation = gameSource is ITitleSaveManagement saves && saves.HasStoredSave; break;
                case 3: QuitGame(); break;
            }
        }

        private void StartNewGame()
        {
            if (!CanStart || requestSent)
            {
                status = "初始化尚未完成";
                return;
            }
            var sceneId = S0TitleFlowRules.ResolveGameplayScene(gameSource);
            if (gameSource != null) gameSource.PrepareNewGame();
            LoadGameplay(sceneId);
        }

        private void ContinueGame()
        {
            if (!CanStart || requestSent)
            {
                status = "初始化尚未完成";
                return;
            }
            if (!S0TitleFlowRules.CanContinue(gameSource))
            {
                status = "没有可继续的存档";
                return;
            }
            if (!gameSource.TryPrepareContinue())
            {
                status = "没有可继续的存档";
                return;
            }
            LoadGameplay(gameSource.GameplaySceneId);
        }

        private void LoadGameplay(string sceneId)
        {
            var bootstrap = S0Bootstrap.Instance;
            if (bootstrap == null || bootstrap.IsLoading)
            {
                status = "场景暂不可用";
                return;
            }

            requestSent = true;
            bootstrap.LoadScene(sceneId);
        }

        private void QuitGame() => Application.Quit();

        private void OnGUI()
        {
            var previousFont = GUI.skin.font;
            if (chineseFont != null) GUI.skin.font = chineseFont;
            var title = new GUIStyle(GUI.skin.label) { font = chineseFont, fontSize = 30, alignment = TextAnchor.MiddleCenter };
            var body = new GUIStyle(GUI.skin.label) { font = chineseFont, fontSize = 16, alignment = TextAnchor.MiddleCenter };
            var small = new GUIStyle(GUI.skin.label) { font = chineseFont, fontSize = 13, alignment = TextAnchor.MiddleLeft };
            var width = Mathf.Min(360f, Screen.width - 32f);
            var left = (Screen.width - width) * 0.5f;
            var startY = Screen.height * 0.40f;
            var buttonHeight = 44f;
            var gap = 9f;
            var configReady = S0RuntimeConfig.IsReady;

            GUI.Label(new Rect(0f, Screen.height * 0.20f, Screen.width, 50f), "海上末日：孤单浮城", title);
            GUI.Label(new Rect(left, startY - 38f, width, 28f), configReady ? "探索海域 · 建造你的浮城" : "初始化失败", body);

            var oldEnabled = GUI.enabled;
            if (!deleteConfirmation)
            {
                GUI.enabled = configReady && !requestSent;
                if (GUI.Button(new Rect(left, startY, width, buttonHeight), selectedOption == 0 ? "> 开始新游戏" : "开始新游戏"))
                    StartNewGame();

                var continueText = CanContinue ? "继续游戏" : "继续游戏 · 无存档";
                GUI.enabled = CanContinue && !requestSent;
                if (GUI.Button(new Rect(left, startY + buttonHeight + gap, width, buttonHeight), selectedOption == 1 ? "> " + continueText : continueText))
                    ContinueGame();

                GUI.enabled = !requestSent && gameSource is ITitleSaveManagement saves && saves.HasStoredSave;
                if (GUI.Button(new Rect(left, startY + (buttonHeight + gap) * 2f, width, buttonHeight), selectedOption == 2 ? "> 删除存档" : "删除存档"))
                    deleteConfirmation = true;
                GUI.enabled = !requestSent;
                if (GUI.Button(new Rect(left, startY + (buttonHeight + gap) * 3f, width, buttonHeight), selectedOption == 3 ? "> 退出游戏" : "退出游戏")) QuitGame();
                GUI.enabled = oldEnabled;

                GUI.Label(new Rect(left, startY + (buttonHeight + gap) * 3f + buttonHeight + 6f, width, 34f), status ?? string.Empty, body);
                GUI.Label(new Rect(left, startY + (buttonHeight + gap) * 3f + buttonHeight + 34f, width, 30f),
                    "WASD / 方向键选择 · Enter / E 确认", body);
            }

            if (configReady)
                GUI.Label(new Rect(Screen.width - 230f, Screen.height - 30f, 218f, 24f),
                    "构建 " + S0RuntimeConfig.Current.buildId, small);
            if (deleteConfirmation)
            {
                // Dim the whole screen so the confirmation reads cleanly instead of
                // sitting on top of the still-visible main menu buttons.
                var dimColor = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.72f);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = dimColor;
                var dialogHeight = 180f;
                GUI.ModalWindow(812, new Rect(left, (Screen.height - dialogHeight) * 0.5f, width, dialogHeight), _ =>
                {
                    GUI.Label(new Rect(20, 30, width - 40, 48), "删除当前存档及备份？\n删除后将无法继续这次进度。", body);
                    if (GUI.Button(new Rect(20, 104, (width - 50) / 2, 40), "确认删除"))
                    {
                        (gameSource as ITitleSaveManagement)?.TryDeleteSave(out status);
                        deleteConfirmation = false;
                    }
                    if (GUI.Button(new Rect(width / 2 + 5, 104, (width - 50) / 2, 40), "取消")) deleteConfirmation = false;
                }, "删除存档");
            }
            GUI.skin.font = previousFont;
        }
    }
}
