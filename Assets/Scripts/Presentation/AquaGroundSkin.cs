using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// Retextures a flat gameplay mesh (sea surface, raft deck) with a stylized tiled 2D
    /// texture. Operates on a per-renderer material instance; the shared .mat asset and the
    /// collider are left untouched.
    /// </summary>
    public sealed class AquaGroundSkin : MonoBehaviour
    {
        public void Configure(string textureKey, float tiling, Color tint)
        {
            var renderer = GetComponent<Renderer>();
            if (renderer == null) return;
            var tex = AquaSpriteFactory.GroundTexture(textureKey);
            var mat = renderer.material; // instance, not the shared asset
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", tex);
                mat.SetTextureScale("_MainTex", new Vector2(tiling, tiling));
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.1f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.1f);
        }
    }
}
