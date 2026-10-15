using System;
using UnityEngine;

namespace Aqua.S4
{
    [DisallowMultipleComponent]
    public sealed class S4GrayboxRegion : MonoBehaviour
    {
        [SerializeField] private string regionId;
        [SerializeField] private string displayName;
        [SerializeField] private string theme;
        [SerializeField] private string entryNodeId;
        [SerializeField] private string ordinaryNodeId;
        [SerializeField] private string dangerNodeId;
        [SerializeField] private string highValueNodeId;
        [SerializeField] private string exitNodeId;
        [SerializeField] private string stablePoiId;
        [SerializeField] private string safeRouteId;
        [SerializeField] private string highValueRouteId;
        [SerializeField] private int explorationSecondsMin;
        [SerializeField] private int explorationSecondsMax;
        [SerializeField] private int explorationMinutesMin;
        [SerializeField] private int explorationMinutesMax;
        [SerializeField] private string status = "Technical Graybox - not final art";

        public string RegionId => regionId;
        public string DisplayName => displayName;
        public string Theme => theme;
        public string EntryNodeId => entryNodeId;
        public string OrdinaryNodeId => ordinaryNodeId;
        public string DangerNodeId => dangerNodeId;
        public string HighValueNodeId => highValueNodeId;
        public string ExitNodeId => exitNodeId;
        public string StablePoiId => stablePoiId;
        public string SafeRouteId => safeRouteId;
        public string HighValueRouteId => highValueRouteId;
        public int ExplorationSecondsMin => explorationSecondsMin;
        public int ExplorationSecondsMax => explorationSecondsMax;
        public int ExplorationMinutesMin => explorationMinutesMin;
        public int ExplorationMinutesMax => explorationMinutesMax;
        public string Status => status;

        public void Configure(S4RegionContentDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            regionId = definition.id;
            displayName = definition.displayName;
            theme = definition.theme;
            entryNodeId = definition.entryNodeId;
            ordinaryNodeId = definition.ordinaryNodeId;
            dangerNodeId = definition.dangerNodeId;
            highValueNodeId = definition.highValueNodeId;
            exitNodeId = definition.exitNodeId;
            stablePoiId = definition.stablePoiId;
            safeRouteId = definition.safeRouteId;
            highValueRouteId = definition.highValueRouteId;
            explorationSecondsMin = definition.ExplorationSecondsMin;
            explorationSecondsMax = definition.ExplorationSecondsMax;
            explorationMinutesMin = definition.explorationMinutesMin;
            explorationMinutesMax = definition.explorationMinutesMax;
            status = "Technical Graybox - not final art";
        }
    }
}
