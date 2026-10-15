using UnityEngine;

namespace Aqua.Presentation
{
    public sealed class AquaRegionWarningSkin : MonoBehaviour
    {
        private Renderer source;
        private SpriteRenderer ring;
        private Aqua.S4.S4RegionExpeditionController region;
        private string spriteKey;
        private bool matchingHazardRegion;
        private string hazardRegionId;
        public void Configure(string spriteKey)
        {
            this.spriteKey = spriteKey;
            source = GetComponent<Renderer>(); source.forceRenderingOff = true;
            region = Aqua.S4.S4RegionExpeditionController.Current;
            matchingHazardRegion =
                (spriteKey == "hazard_tide" && name.Contains("tidal_grounding")) ||
                (spriteKey == "hazard_toxic_mud" && name.Contains("toxic_mud")) ||
                (spriteKey == "hazard_cross_current" && name.Contains("cross_current")) ||
                (spriteKey == "hazard_collapse" && name.Contains("collaps"));
            hazardRegionId = spriteKey == "hazard_tide" ? "shallows" :
                spriteKey == "hazard_toxic_mud" ? "mangrove" :
                spriteKey == "hazard_cross_current" ? "garbage_current" :
                spriteKey == "hazard_collapse" ? "skyline_ruins" : null;
            var scale = transform.lossyScale;
            var root = new GameObject("AquaWarningRoot"); root.transform.SetParent(transform,false);
            root.transform.localScale = new Vector3(1f/scale.x,1f/scale.y,1f/scale.z);
            var go = new GameObject("AquaHazardBoundary"); go.transform.SetParent(root.transform,false);
            go.transform.localScale = Vector3.one * (scale.x / 4f);
            ring = go.AddComponent<SpriteRenderer>(); ring.sprite = AquaSpriteFactory.GetOptional(spriteKey + "_dormant") ?? AquaSpriteFactory.Get("region_reef");
            go.AddComponent<AquaBillboardSprite>().SetFlat(true);
        }
        private void LateUpdate()
        {
            if (ring == null || source == null) return;
            var inRegion = matchingHazardRegion && region != null && region.InExpedition &&
                region.ActiveRegionId == hazardRegionId;
            var level = inRegion ? region.HazardWarningLevel : Aqua.S4.S4HazardWarningLevel.None;
            var state = level == Aqua.S4.S4HazardWarningLevel.Penalty ? "active" :
                level == Aqua.S4.S4HazardWarningLevel.Warning ? "warning" : "dormant";
            var replacement = AquaSpriteFactory.GetOptional(spriteKey + "_" + state);
            if (replacement != null) ring.sprite = replacement;
            ring.color = source.sharedMaterial.color; ring.enabled = source.enabled;
        }
    }
}
