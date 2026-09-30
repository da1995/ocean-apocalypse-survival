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
        public const string FallbackGameplayScene = "TestScene";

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
        private const int OptionCount = 3;
        private S0InputService input;
        private ITitleGameSource gameSource;
        private string status;
        private int selectedOption;
        private bool navigationReady = true;
        private bool requestSent;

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
                case 2: QuitGame(); break;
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
            else S0GameplayController.PrepareNewGame();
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

        private void OpenDevTestScene()
        {
            if (!CanStart || requestSent)
            {
                status = "初始化尚未完成";
                return;
            }
            S0GameplayController.PrepareNewGame();
            LoadGameplay(S0TitleFlowRules.FallbackGameplayScene);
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
            var title = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleCenter };
            var body = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            var small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
            var width = Mathf.Min(360f, Screen.width - 32f);
            var left = (Screen.width - width) * 0.5f;
            var startY = Screen.height * 0.40f;
            var buttonHeight = 44f;
            var gap = 9f;
            var configReady = S0RuntimeConfig.IsReady;

            GUI.Label(new Rect(0f, Screen.height * 0.20f, Screen.width, 50f), "Aqua Apocalypse", title);
            GUI.Label(new Rect(left, startY - 38f, width, 28f), configReady ? "水世界末日生存 · 最小生存闭环" : "初始化失败", body);

            var oldEnabled = GUI.enabled;
            GUI.enabled = configReady && !requestSent;
            if (GUI.Button(new Rect(left, startY, width, buttonHeight), selectedOption == 0 ? "> 开始新游戏" : "开始新游戏"))
                StartNewGame();

            var continueText = CanContinue ? "继续游戏" : "继续游戏 · 无存档";
            GUI.enabled = CanContinue && !requestSent;
            if (GUI.Button(new Rect(left, startY + buttonHeight + gap, width, buttonHeight), selectedOption == 1 ? "> " + continueText : continueText))
                ContinueGame();

            GUI.enabled = !requestSent;
            if (GUI.Button(new Rect(left, startY + (buttonHeight + gap) * 2f, width, buttonHeight), selectedOption == 2 ? "> 退出" : "退出"))
                QuitGame();
            GUI.enabled = oldEnabled;

            GUI.Label(new Rect(left, startY + (buttonHeight + gap) * 2f + buttonHeight + 6f, width, 34f), status ?? string.Empty, body);
            GUI.Label(new Rect(left, startY + (buttonHeight + gap) * 2f + buttonHeight + 34f, width, 30f),
                "WASD / 方向键选择 · Enter / E 确认", body);

            GUI.enabled = configReady && !requestSent;
            if (GUI.Button(new Rect(12f, Screen.height - 30f, 170f, 22f), "S0 测试场（开发回归）"))
                OpenDevTestScene();
            GUI.enabled = oldEnabled;

            if (configReady)
                GUI.Label(new Rect(Screen.width - 230f, Screen.height - 30f, 218f, 24f),
                    "构建 " + S0RuntimeConfig.Current.buildId, small);
        }
    }
}
