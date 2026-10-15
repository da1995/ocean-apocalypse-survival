using UnityEngine;

namespace Aqua.S3
{
    [DisallowMultipleComponent]
    public sealed class S3PlacementPreview : MonoBehaviour
    {
        private static readonly Color LegalColor = new Color(0.12f, 0.92f, 0.36f, 1f);
        private static readonly Color IllegalColor = new Color(0.96f, 0.18f, 0.12f, 1f);
        private MaterialPropertyBlock propertyBlock;
        private S3ModuleMarker source;
        private GameObject previewInstance;

        public bool IsVisible => previewInstance != null && previewInstance.activeSelf;
        public bool IsLegal { get; private set; }

        public bool Show(S3ModuleMarker module, Transform raftRoot, Vector2Int anchorCell, int quarterTurns, bool isLegal)
        {
            return Show(module, raftRoot, anchorCell, quarterTurns, module != null ? module.WallEdge : S3WallEdge.North, isLegal);
        }

        public bool Show(S3ModuleMarker module, Transform raftRoot, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, bool isLegal)
        {
            if (module == null || raftRoot == null || !S3GridCoordinates.IsQuarterTurn(quarterTurns))
            {
                Hide();
                return false;
            }
            if (!TryGetLocalPosition(module, anchorCell, quarterTurns, wallEdge, out var localPosition))
            {
                Hide();
                return false;
            }

            EnsureInstance(module);
            transform.SetPositionAndRotation(
                raftRoot.TransformPoint(localPosition),
                raftRoot.rotation * Quaternion.Euler(0f, quarterTurns * 90f, 0f));
            previewInstance.transform.localPosition = Vector3.zero;
            previewInstance.transform.localRotation = Quaternion.identity;
            previewInstance.SetActive(true);
            SetLegality(isLegal);
            return true;
        }

        public void SetLegality(bool isLegal)
        {
            IsLegal = isLegal;
            if (previewInstance == null) return;
            if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();

            var tint = isLegal ? LegalColor : IllegalColor;
            var renderers = previewInstance.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                if (renderer is SpriteRenderer sprite)
                {
                    sprite.color = new Color(tint.r, tint.g, tint.b, 0.72f);
                    continue;
                }
                var materials = renderer.sharedMaterials;
                for (var materialIndex = 0; materialIndex < materials.Length; materialIndex++)
                {
                    var material = materials[materialIndex];
                    var sourceColor = material != null && material.HasProperty("_BaseColor")
                        ? material.GetColor("_BaseColor")
                        : material != null && material.HasProperty("_Color")
                            ? material.GetColor("_Color")
                            : Color.gray;
                    var previewColor = Color.Lerp(sourceColor, tint, 0.62f);
                    propertyBlock.Clear();
                    renderer.GetPropertyBlock(propertyBlock, materialIndex);
                    propertyBlock.SetColor("_BaseColor", previewColor);
                    propertyBlock.SetColor("_Color", previewColor);
                    renderer.SetPropertyBlock(propertyBlock, materialIndex);
                }
            }
        }

        public void Hide()
        {
            if (previewInstance == null) return;
            if (Application.isPlaying) Destroy(previewInstance);
            else DestroyImmediate(previewInstance);
            previewInstance = null;
            source = null;
        }

        private void EnsureInstance(S3ModuleMarker module)
        {
            if (previewInstance != null && source == module) return;
            Hide();
            source = module;
            previewInstance = Instantiate(module.gameObject, transform, false);
            previewInstance.name = module.gameObject.name + "_TECH_GRAYBOX_PREVIEW";
            previewInstance.transform.localPosition = Vector3.zero;
            previewInstance.transform.localRotation = Quaternion.identity;

            foreach (var collider in previewInstance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var behaviour in previewInstance.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
        }

        private static bool TryGetLocalPosition(S3ModuleMarker module, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, out Vector3 localPosition)
        {
            var specification = module.Specification;
            if (specification.Layer == S3ModuleLayer.Edge)
            {
                return S3GridCoordinates.TryGetWallEdgeCenterLocal(anchorCell, wallEdge, quarterTurns,
                    out localPosition, out _);
            }

            return S3GridCoordinates.TryGetFootprintCenterLocal(anchorCell, specification.Footprint,
                quarterTurns, out localPosition);
        }

        private void OnDestroy()
        {
            if (previewInstance == null) return;
            if (Application.isPlaying) Destroy(previewInstance);
            else DestroyImmediate(previewInstance);
        }
    }
}
