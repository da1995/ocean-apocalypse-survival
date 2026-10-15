using UnityEngine;

namespace Aqua.S4
{
    public enum S4GrayboxPoiKind
    {
        Entry = 0,
        OrdinaryResource = 1,
        Danger = 2,
        HighValue = 3,
        Exit = 4,
        Landmark = 5
    }

    [DisallowMultipleComponent]
    public sealed class S4GrayboxPoi : MonoBehaviour
    {
        [SerializeField] private string regionId;
        [SerializeField] private string nodeId;
        [SerializeField] private S4GrayboxPoiKind kind;
        [SerializeField] private string stablePoiId;
        [SerializeField] private string status = "Technical Graybox - not final art";

        public string RegionId => regionId;
        public string NodeId => nodeId;
        public S4GrayboxPoiKind Kind => kind;
        public string StablePoiId => stablePoiId;
        public string Status => status;

        public void Configure(string configuredRegionId, string configuredNodeId,
            S4GrayboxPoiKind configuredKind, string configuredStablePoiId = null)
        {
            regionId = configuredRegionId;
            nodeId = configuredNodeId;
            kind = configuredKind;
            stablePoiId = configuredStablePoiId ?? string.Empty;
            status = "Technical Graybox - not final art";
        }
    }
}