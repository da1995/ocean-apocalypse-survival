using UnityEngine;

namespace Aqua.S4
{
    [DisallowMultipleComponent]
    public sealed class S4GrayboxRouteMarker : MonoBehaviour
    {
        [SerializeField] private string regionId;
        [SerializeField] private string routeId;
        [SerializeField] private string routeType;
        [SerializeField] private string status = "Technical Graybox - not final art";

        public string RegionId => regionId;
        public string RouteId => routeId;
        public string RouteType => routeType;
        public string Status => status;

        public void Configure(string configuredRegionId, string configuredRouteId, string configuredRouteType)
        {
            regionId = configuredRegionId;
            routeId = configuredRouteId;
            routeType = configuredRouteType;
            status = "Technical Graybox - not final art";
        }
    }
}