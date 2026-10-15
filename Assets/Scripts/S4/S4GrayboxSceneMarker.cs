using UnityEngine;

namespace Aqua.S4
{
    /// <summary>
    /// Runtime-visible metadata for the independent S4-002 technical graybox scene.
    /// It is intentionally data-only: it does not claim final art or implement S4 gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class S4GrayboxSceneMarker : MonoBehaviour
    {
        [SerializeField] private string sceneId = "S4-002-TECHNICAL-GRAYBOX";
        [SerializeField] private string contractVersion = S4ContractVersion.InterfaceVersion;
        [SerializeField] private string contentAssetPath = "Assets/Data/S4/S4RegionContent.json";
        [SerializeField] private string status = "Technical Graybox - not final art";

        public string SceneId => sceneId;
        public string ContractVersion => contractVersion;
        public string ContentAssetPath => contentAssetPath;
        public string Status => status;

        public void Configure(string configuredSceneId, string configuredContractVersion,
            string configuredContentAssetPath)
        {
            sceneId = configuredSceneId;
            contractVersion = configuredContractVersion;
            contentAssetPath = configuredContentAssetPath;
            status = "Technical Graybox - not final art";
        }
    }
}