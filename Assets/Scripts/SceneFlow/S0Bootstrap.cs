using System.Collections;
using System;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.SceneFlow
{
    public sealed class S0Bootstrap : MonoBehaviour
    {
        public static S0Bootstrap Instance { get; private set; }
        [SerializeField] private string titleScene = "Title";
        [SerializeField] private string errorScene = "Error";
        [SerializeField] private TextAsset configAsset;
        private bool loading;

        public string BuildId => S0RuntimeConfig.Current == null ? string.Empty : S0RuntimeConfig.Current.buildId;
        public bool IsLoading => loading;
        public string LastLoadError { get; private set; }

        public TextAsset ConfigurationAsset => configAsset;

        public void ConfigureConfigAsset(TextAsset asset) => configAsset = asset;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            if (GetComponent<S0PerfSampler>() == null)
                gameObject.AddComponent<S0PerfSampler>();
        }

        private void Start()
        {
            Application.targetFrameRate = S0NumericConstants.TargetFrameRate;
            Application.runInBackground = true;

            if (!S0RuntimeConfig.Initialize(configAsset, out var configError))
            {
                S0WorldState.Current = GameStateId.Error;
                Debug.LogError("S0 startup stopped: " + configError, this);
                StartCoroutine(LoadSceneRoutine(errorScene));
                return;
            }

            var input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            if (input == null || !input.IsReady)
            {
                const string inputError = "input.actions.unavailable";
                S0WorldState.Current = GameStateId.Error;
                Debug.LogError("S0 startup stopped: " + inputError, this);
                StartCoroutine(LoadSceneRoutine(errorScene));
                return;
            }

            S0WorldState.Current = GameStateId.Boot;
            StartCoroutine(LoadAfterBoot());
        }

        private IEnumerator LoadAfterBoot()
        {
            yield return null;
            yield return LoadSceneRoutine(titleScene);
        }

        public void LoadScene(string sceneId)
        {
            if (!loading && !string.IsNullOrWhiteSpace(sceneId))
            {
                LastLoadError = null;
                StartCoroutine(LoadSceneRoutine(sceneId));
            }
        }

        public static GameStateId ResolveStateAfterLoad(string sceneId)
        {
            switch (sceneId)
            {
                case "TestScene":
                case "S1Gameplay":
                    return GameStateId.Gameplay;
                case "Title":
                    return GameStateId.Title;
                default:
                    return GameStateId.Error;
            }
        }

        private IEnumerator LoadSceneRoutine(string sceneId, bool allowErrorFallback = true)
        {
            loading = true;
            S0WorldState.Current = GameStateId.Loading;
            try
            {
                if (!TryBeginSceneLoad(sceneId, out var operation, out var reason))
                {
                    RecordLoadFailure(sceneId, reason);
                    if (allowErrorFallback && sceneId != errorScene)
                        yield return LoadSceneRoutine(errorScene, false);
                    yield break;
                }
                while (!operation.isDone)
                    yield return null;
                if (SceneManager.GetActiveScene().name != sceneId)
                {
                    RecordLoadFailure(sceneId, "activation.mismatch");
                    if (allowErrorFallback && sceneId != errorScene)
                        yield return LoadSceneRoutine(errorScene, false);
                    yield break;
                }
                S0WorldState.Current = ResolveStateAfterLoad(sceneId);
                if (S0WorldState.Current == GameStateId.Error && sceneId != errorScene)
                {
                    RecordLoadFailure(sceneId, "state.unmapped");
                    if (allowErrorFallback) yield return LoadSceneRoutine(errorScene, false);
                }
            }
            finally
            {
                // Also runs when a coroutine is cancelled or a loader throws.
                loading = false;
            }
        }

        private static bool TryBeginSceneLoad(string sceneId, out AsyncOperation operation, out string reason)
        {
            operation = null;
            reason = null;
            try
            {
                if (string.IsNullOrWhiteSpace(sceneId) || !Application.CanStreamedLevelBeLoaded(sceneId))
                { reason = "scene.unavailable"; return false; }
                operation = SceneManager.LoadSceneAsync(sceneId, LoadSceneMode.Single);
                if (operation == null) { reason = "operation.null"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                reason = "exception:" + ex.GetType().Name;
                return false;
            }
        }

        private void RecordLoadFailure(string sceneId, string reason)
        {
            LastLoadError = "SCENE_LOAD_FAILED · " + sceneId + " · " + reason;
            S0WorldState.Current = GameStateId.Error;
            Time.timeScale = 1f;
            Debug.LogError(LastLoadError, this);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            loading = false;
        }

        private void OnGUI()
        {
            if (S0WorldState.Current != GameStateId.Error || loading) return;
            if (GUI.Button(new Rect(Screen.width * 0.5f - 90f, Screen.height * 0.56f, 180f, 44f), "返回标题"))
                LoadScene(titleScene);
        }

        private void OnApplicationQuit()
        {
            S0WorldState.Current = GameStateId.Error;
        }
    }
}
