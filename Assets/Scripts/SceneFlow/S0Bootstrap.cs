using System.Collections;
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
                StartCoroutine(LoadSceneRoutine(sceneId));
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

        private IEnumerator LoadSceneRoutine(string sceneId)
        {
            loading = true;
            S0WorldState.Current = GameStateId.Loading;
            var operation = SceneManager.LoadSceneAsync(sceneId, LoadSceneMode.Single);
            if (operation == null)
            {
                Debug.LogError("S0 scene load failed: " + sceneId, this);
                loading = false;
                S0WorldState.Current = GameStateId.Error;
                yield break;
            }
            while (!operation.isDone)
                yield return null;
            loading = false;
            if (SceneManager.GetActiveScene().name != sceneId)
            {
                Debug.LogError("S0 scene load did not activate expected scene: " + sceneId, this);
                S0WorldState.Current = GameStateId.Error;
                yield break;
            }
            S0WorldState.Current = ResolveStateAfterLoad(sceneId);
            if (S0WorldState.Current == GameStateId.Error)
                Debug.LogError("S0 scene load reached unmapped scene: " + sceneId, this);
        }

        private void OnApplicationQuit()
        {
            S0WorldState.Current = GameStateId.Error;
        }
    }
}
