using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>火堆设施标记：位置供体温恢复与视野光圈查询。</summary>
    public sealed class S2Campfire : MonoBehaviour
    {
        public static readonly List<S2Campfire> All = new List<S2Campfire>();
        private Material ownedMaterial;
        private bool prepared;

        private void Awake() => PrepareVisuals();

        public void PrepareVisuals()
        {
            if (prepared) return;
            if (S2ConfigRuntime.Current?.vision == null)
                throw new System.InvalidOperationException("S2_CAMPFIRE_CONFIG_MISSING");
            var body = GetComponent<Renderer>();
            if (body != null)
            {
                ownedMaterial = body.material;
                ownedMaterial.color = new Color(1f, 0.45f, 0.1f);
                ownedMaterial.EnableKeyword("_EMISSION");
                ownedMaterial.SetColor("_EmissionColor", new Color(1f, 0.35f, 0.05f));
            }
            var glow = gameObject.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.6f, 0.25f);
            glow.range = S2ConfigRuntime.Current.vision.fireRadius;
            glow.intensity = 2f;
            glow.shadows = LightShadows.None;
            prepared = true;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);
        private void OnDestroy() { if (ownedMaterial != null) Destroy(ownedMaterial); }
    }
}
