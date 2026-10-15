using Aqua.SceneFlow;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>Title-scene flow source: routes the primary menu into S1Gameplay with S1 save semantics.</summary>
    public sealed class S1TitleGameSource : MonoBehaviour, ITitleGameSource, ITitleSaveManagement
    {
        [SerializeField] private string savePathOverride;
        [SerializeField] private TextAsset configAsset;
        private S1SaveService saveService;

        public string GameplaySceneId => "S1Gameplay";

        public bool HasValidSave => saveService.Load().Succeeded;
        public bool HasStoredSave => saveService != null && saveService.HasFiles;
        public bool TryDeleteSave(out string message)
        {
            var result = saveService.Delete();
            message = result.Succeeded ? "存档已删除" : "删除失败 · " + result.Message;
            if (result.Succeeded) S1Session.PrepareNewGame();
            return result.Succeeded;
        }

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
            if (!result.Succeeded)
            {
                // The title silently falls back to a new game when this fails, which is
                // indistinguishable to the player from "存档丢失". Record why (e.g. a
                // config-not-ready reject of an otherwise valid file) for Player.log.
                Debug.LogWarning("[S1Continue] Load rejected at title: code=" + result.Code + " msg=" + result.Message +
                    " configReady=" + S1ConfigRuntime.IsReady);
                return false;
            }
            S1Session.PrepareContinue(result.Data);
            return true;
        }

        public void PrepareNewGame() => S1Session.PrepareNewGame();
    }
}
