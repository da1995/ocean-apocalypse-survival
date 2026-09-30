using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.Save;
using Aqua.UI;
using UnityEngine;

namespace Aqua.SceneFlow
{
    public sealed class S0GameplayController : MonoBehaviour
    {
        [SerializeField] private S0PlayerController player;
        [SerializeField] private S0HudController hud;
        private static S0SaveData pendingRestore;
        private static bool hasPendingRestore;

        private S0InputService input;
        private S0SaveService saveService;
        private bool paused;
        private double gameplayRuntimeSeconds;

        public void Configure(S0PlayerController playerController, S0HudController hudController, S0SaveService saveServiceOverride = null)
        {
            player = playerController;
            hud = hudController;
            if (saveServiceOverride != null)
                saveService = saveServiceOverride;
        }

        public static void PrepareNewGame()
        {
            pendingRestore = null;
            hasPendingRestore = false;
        }

        public static bool PrepareContinue(S0SaveData data)
        {
            if (data == null)
                return false;
            pendingRestore = data;
            hasPendingRestore = true;
            return true;
        }

        private void Start()
        {
            Time.timeScale = 1f;
            paused = false;
            S0WorldState.Current = GameStateId.Gameplay;
            input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            input?.SetWorldInputEnabled(true);
            if (saveService == null)
                saveService = new S0SaveService();
            hud?.ConfigurePauseActions(Resume, SaveFromPause, ReturnToTitle, QuitGame);

            if (hasPendingRestore)
            {
                var data = pendingRestore;
                pendingRestore = null;
                hasPendingRestore = false;
                if (data == null || data.sceneId != "TestScene" || data.position == null || data.facing == null ||
                    player == null || !player.SetSpawnState(data.position.ToVector3(), data.facing.ToVector3()))
                {
                    hud?.SetStatus("SAVE_REJECTED · 恢复状态无效");
                    S0WorldState.Current = GameStateId.Error;
                    S0Bootstrap.Instance?.LoadScene("Error");
                    return;
                }
                gameplayRuntimeSeconds = data.runtimeSeconds;
                hud?.SetStatus("LOAD OK · TestScene");
            }
            else
            {
                gameplayRuntimeSeconds = 0d;
                hud?.SetStatus("新游戏 · TestScene");
            }
        }

        private void Update()
        {
            if (S0WorldState.Current == GameStateId.Gameplay && !paused)
                gameplayRuntimeSeconds += Time.unscaledDeltaTime;

            if (input == null || S0WorldState.Current == GameStateId.Loading || S0WorldState.Current == GameStateId.Error)
                return;

            if (input.WasPressed(InputActionId.Pause))
            {
                if (paused) Resume(); else Pause();
                return;
            }

            if (!paused && S0WorldState.Current == GameStateId.Gameplay && input.WasPressed(InputActionId.Interact))
                TryInteract();
        }

        private void TryInteract()
        {
            var target = FindFirstObjectByType<S0TestInteractable>();
            if (target == null || !target.isActiveAndEnabled || player == null)
            {
                hud?.SetStatus("TARGET_NONE");
                return;
            }

            var offset = target.Anchor.position - player.Position;
            var horizontalDistance = new Vector2(offset.x, offset.z).magnitude;
            if (Mathf.Abs(offset.y) > 1f || horizontalDistance > target.InteractionRadius)
            {
                hud?.SetStatus("TARGET_OUT_OF_RANGE · 距离 " + horizontalDistance.ToString("0.0"));
                return;
            }

            hud?.SetStatus("OK · s0.test.interaction · 无副作用");
            Debug.Log("S0_INTERACT OK id=" + target.TargetId);
        }

        private void Pause()
        {
            if (paused || S0WorldState.Current != GameStateId.Gameplay)
                return;
            paused = true;
            var result = SaveCurrent();
            S0WorldState.Current = GameStateId.PauseMenu;
            input?.SetWorldInputEnabled(false);
            Time.timeScale = 0f;
            hud?.SetPaused(true);
            hud?.SetStatus(result.Succeeded ? "SAVE OK" : result.Code.ToString());
        }

        private void Resume()
        {
            if (!paused)
                return;
            paused = false;
            Time.timeScale = 1f;
            input?.SetWorldInputEnabled(true);
            S0WorldState.Current = GameStateId.Gameplay;
            hud?.SetPaused(false);
        }

        private void SaveFromPause()
        {
            if (!paused)
                return;
            var result = SaveCurrent();
            hud?.SetStatus(result.Succeeded ? "SAVE OK" : "SAVE_REJECTED · " + result.Code);
        }

        private void ReturnToTitle()
        {
            if (!paused)
                return;

            var result = SaveCurrent();
            if (!result.Succeeded)
            {
                hud?.SetStatus("返回标题失败 · " + result.Code);
                return;
            }

            var bootstrap = S0Bootstrap.Instance;
            if (bootstrap == null || bootstrap.IsLoading)
            {
                hud?.SetStatus("SCENE_LOAD_FAILED · Title");
                return;
            }

            paused = false;
            Time.timeScale = 1f;
            input?.SetWorldInputEnabled(true);
            hud?.SetPaused(false);
            bootstrap.LoadScene("Title");
        }

        private void QuitGame()
        {
            var result = SaveCurrent();
            if (!result.Succeeded)
            {
                hud?.SetStatus("退出失败 · 存档未写入 · " + result.Code);
                return;
            }

            Time.timeScale = 1f;
            Application.Quit();
        }

        private S0SaveResult SaveCurrent()
        {
            if (player == null || saveService == null || !S0RuntimeConfig.IsReady)
                return new S0SaveResult(ErrorCode.SAVE_REJECTED, "save.runtime.unavailable");

            var data = new S0SaveData
            {
                schemaVersion = S0SaveService.CurrentSchemaVersion,
                buildId = S0RuntimeConfig.Current.buildId,
                sceneId = "TestScene",
                position = new S0Vector3Data(player.Position),
                facing = new S0Vector2Data(player.Facing),
                runtimeSeconds = gameplayRuntimeSeconds
            };
            return saveService.Save(data);
        }

        private void OnApplicationQuit()
        {
            if (S0WorldState.Current == GameStateId.Gameplay || S0WorldState.Current == GameStateId.PauseMenu)
                SaveCurrent();
        }
    }
}
