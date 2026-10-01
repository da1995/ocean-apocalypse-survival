using Aqua.SceneFlow;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>Title-scene flow source: routes the primary menu into S1Gameplay with S1 save semantics.</summary>
    public sealed class S1TitleGameSource : MonoBehaviour, ITitleGameSource
    {
        [SerializeField] private string savePathOverride;
        [SerializeField] private TextAsset configAsset;
        private S1SaveService saveService;

        public string GameplaySceneId => "S1Gameplay";

        public bool HasValidSave => saveService.Load().Succeeded;

        private void Awake()
        {
            if (!S1ConfigRuntime.IsReady && configAsset != null)
                S1ConfigRuntime.Initialize(configAsset, out _);
            saveService = string.IsNullOrWhiteSpace(savePathOverride)
                ? new S1SaveService()
                : new S1SaveService(savePathOverride);
        }

        public bool TryPrepareContinue()
        {
            var result = saveService.Load();
            if (!result.Succeeded) return false;
            S1Session.PrepareContinue(result.Data);
            return true;
        }

        public void PrepareNewGame() => S1Session.PrepareNewGame();
    }
}
