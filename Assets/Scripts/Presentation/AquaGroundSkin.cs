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
        [SerializeField] private string textureKey;
        [SerializeField] private float surfaceTiling = 1f;
        [SerializeField] private Color surfaceTint = Color.white;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private Renderer groundRenderer;
        private Material originalMaterial;
        private Material surfaceMaterial;
        private MeshFilter surfaceFilter;
        private Mesh originalMesh;
        private Mesh extendedSeaMesh;
        private bool flowingSea;
        private Vector2 flowOffset;

        private void Awake()
        {
            // Restored core decks are cloned from live views. Give the clone its own
            // material before the retired source releases its runtime material.
            if (!string.IsNullOrEmpty(textureKey)) Configure(textureKey, surfaceTiling, surfaceTint);
        }

        public void Configure(string textureKey, float tiling, Color tint)
        {
            this.textureKey = textureKey;
            surfaceTiling = tiling;
            surfaceTint = tint;
            ReleaseMaterial();
            ReleaseSeaMesh();
            groundRenderer = GetComponent<Renderer>();
            if (groundRenderer == null || groundRenderer.sharedMaterial == null) return;
            originalMaterial = groundRenderer.sharedMaterial;
            surfaceMaterial = new Material(originalMaterial) { name = originalMaterial.name + " (Aqua surface)" };
            groundRenderer.sharedMaterial = surfaceMaterial;
            flowingSea = textureKey == "sea";
            flowOffset = Vector2.zero;
            if (flowingSea) ExtendSeaCoverage();
            var tex = AquaSpriteFactory.GroundTexture(textureKey);
            var mat = surfaceMaterial;
            // Larger quiet patches keep repeated wave groups from reading as a grid.
            var scale = Vector2.one * (flowingSea ? tiling * 0.5f : tiling);
            if (mat.HasProperty(BaseMap))
            {
                mat.SetTexture(BaseMap, tex);
                mat.SetTextureScale(BaseMap, scale);
                mat.SetTextureOffset(BaseMap, Vector2.zero);
            }
            if (mat.HasProperty(MainTex))
            {
                mat.SetTexture(MainTex, tex);
                mat.SetTextureScale(MainTex, scale);
                mat.SetTextureOffset(MainTex, Vector2.zero);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.1f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.1f);
        }

        private void Update()
        {
            if (!flowingSea || surfaceMaterial == null || Time.deltaTime <= 0f) return;
            // Scaled time deliberately freezes water together with the pause menu.
            flowOffset.x = Mathf.Repeat(flowOffset.x + Time.deltaTime * 0.0012f, 1f);
            flowOffset.y = Mathf.Repeat(flowOffset.y + Time.deltaTime * 0.0018f, 1f);
            if (surfaceMaterial.HasProperty(BaseMap)) surfaceMaterial.SetTextureOffset(BaseMap, flowOffset);
            if (surfaceMaterial.HasProperty(MainTex)) surfaceMaterial.SetTextureOffset(MainTex, flowOffset);
        }

        private void ExtendSeaCoverage()
        {
            surfaceFilter = GetComponent<MeshFilter>();
            if (surfaceFilter == null || surfaceFilter.sharedMesh == null) return;
            originalMesh = surfaceFilter.sharedMesh;
            extendedSeaMesh = Instantiate(originalMesh);
            extendedSeaMesh.name = originalMesh.name + " (Aqua sea horizon)";
            var vertices = extendedSeaMesh.vertices;
            var uv = extendedSeaMesh.uv;
            // Extend only the rendered plane. The source mesh, transforms, collision and
            // playable boundary stay unchanged. UVs retain the original world wave scale.
            var coverage = Aqua.Core.AquaOceanWorld.Enabled ? 10f : 4f;
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i].x *= coverage;
                vertices[i].z *= coverage;
            }
            for (var i = 0; i < uv.Length; i++)
                uv[i] = (uv[i] - Vector2.one * 0.5f) * coverage + Vector2.one * 0.5f;
            extendedSeaMesh.vertices = vertices;
            extendedSeaMesh.uv = uv;
            extendedSeaMesh.RecalculateBounds();
            surfaceFilter.sharedMesh = extendedSeaMesh;
        }

        private void OnDestroy()
        {
            ReleaseMaterial();
            ReleaseSeaMesh();
        }

        private void ReleaseSeaMesh()
        {
            if (extendedSeaMesh == null) return;
            if (surfaceFilter != null && surfaceFilter.sharedMesh == extendedSeaMesh)
                surfaceFilter.sharedMesh = originalMesh;
            if (Application.isPlaying) Destroy(extendedSeaMesh);
            else DestroyImmediate(extendedSeaMesh);
            extendedSeaMesh = null;
            originalMesh = null;
        }

        private void ReleaseMaterial()
        {
            if (surfaceMaterial == null) return;
            if (groundRenderer != null && groundRenderer.sharedMaterial == surfaceMaterial)
                groundRenderer.sharedMaterial = originalMaterial;
            if (Application.isPlaying) Destroy(surfaceMaterial);
            else DestroyImmediate(surfaceMaterial);
            surfaceMaterial = null;
            originalMaterial = null;
        }
    }
}
