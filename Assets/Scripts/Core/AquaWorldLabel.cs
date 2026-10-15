using UnityEngine;
using UnityEngine.InputSystem;
using System.Linq;

namespace Aqua.Presentation
{
    public sealed class AquaWorldLabel : MonoBehaviour
    {
        private TextMesh text;
        private GameObject hoverTarget;
        private Transform scaleAnchor;
        private bool hoverOnly;
        private static bool worldFontPrewarmed;
        public bool HoverOnly => hoverOnly;

        // The World labels all paint through one shared dynamic font. Any repack of that
        // native atlas (a new glyph requested by any label) fires Font.textureRebuilt and
        // evicts glyphs that no live mesh is currently referencing — and the deck/module
        // labels are hover-only, so their renderer is usually disabled and their CJK glyphs
        // are the first to be dropped, which is the "甲板 · HP 100 → tofu after ~1s" bug.
        // Track atlas repacks with a single static counter; each label re-requests its own
        // glyphs and rebuilds its mesh in LateUpdate (where the font is in a stable state),
        // never inside the textureRebuilt callback where a re-entrant request is unreliable.
        private static int atlasGeneration;
        private static bool textureRebuildHooked;
        private int renderedGeneration = -1;

        private static void EnsureTextureRebuildHook()
        {
            if (textureRebuildHooked) return;
            textureRebuildHooked = true;
            Font.textureRebuilt += _ => atlasGeneration++;
        }

        // World labels render through a shared dynamic font at a fixed size. Request the
        // full glyph set once up front so the first paint of a deck/crate/plot name is
        // never a frame of tofu while the native atlas is still being packed.
        private static void PrewarmWorldFont()
        {
            if (worldFontPrewarmed) return;
            var font = AquaCjkFont.World;
            if (font == null) return;
            const string worldGlyphs = "甲板船体回收宝箱半沉废船危险打捞点救援修复此不可种植箱升级照料施工游戏日 ·／\n0123456789HP";
            font.RequestCharactersInTexture(Aqua.Core.AquaPlayerText.PrewarmGlyphs + worldGlyphs, 64, FontStyle.Normal);
            worldFontPrewarmed = true;
        }

        public static AquaWorldLabel Attach(GameObject target, string value, Color color, float height)
        {
            if (target == null) return null;
            PrewarmWorldFont();
            var label = target.GetComponentInChildren<AquaWorldLabel>(true);
            if (label == null)
            {
                // Cancel the deck/building scale before rotating the text toward the camera.
                // Applying inverse scale to the rotated text itself stretches and shears it.
                var anchor = new GameObject("AquaWorldLabelScaleAnchor").transform;
                anchor.SetParent(target.transform, false);
                anchor.localPosition = Vector3.up * height;
                var go = new GameObject("AquaWorldLabel", typeof(TextMesh));
                go.transform.SetParent(anchor, false);
                label = go.AddComponent<AquaWorldLabel>();
                label.scaleAnchor = anchor;
            }
            label.Set(value, color);
            label.hoverTarget = target;
            label.SynchronizeScale();
            return label;
        }

        public AquaWorldLabel SetHoverOnly(bool value)
        {
            hoverOnly = value;
            return this;
        }

        private void Awake()
        {
            text = gameObject.GetComponent<TextMesh>();
            if (text == null) return;
            text.font = AquaCjkFont.World;
            EnsureTextureRebuildHook();
            text.fontSize = 64;
            text.characterSize = 0.05f;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.richText = false;
            text.fontStyle = FontStyle.Normal;
            var renderer = GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = text.font.material;
                renderer.sortingOrder = 50;
            }
        }

        private void Set(string value, Color color)
        {
            if (text == null) text = gameObject.GetComponent<TextMesh>();
            if (text == null) return;
            text.font.RequestCharactersInTexture(value, text.fontSize, text.fontStyle);
            text.text = value;
            text.color = color;
            renderedGeneration = atlasGeneration;
        }

        // Keep this label's glyphs resident (so a shared-atlas repack cannot evict them) and
        // rebuild the mesh whenever the atlas changed since this label last painted. Running
        // outside the textureRebuilt callback means RequestCharactersInTexture reliably adds
        // the glyphs synchronously before the mesh is regenerated, so the next paint is never
        // tofu. Cheap for the handful of world labels (a hashmap hit when glyphs are present).
        private void KeepGlyphsFresh()
        {
            if (text == null || text.font == null || string.IsNullOrEmpty(text.text)) return;
            text.font.RequestCharactersInTexture(text.text, text.fontSize, text.fontStyle);
            if (renderedGeneration == atlasGeneration) return;
            var value = text.text;
            text.text = string.Empty;
            text.text = value;
            var meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer != null) meshRenderer.sharedMaterial = text.font.material;
            renderedGeneration = atlasGeneration;
        }

        private void LateUpdate()
        {
            var camera = Camera.main;
            if (camera == null) return;
            KeepGlyphsFresh();
            SynchronizeScale();
            transform.rotation = camera.transform.rotation;
            if (!hoverOnly) return;
            var renderer = GetComponent<MeshRenderer>();
            if (Mouse.current == null) { if (renderer != null) renderer.enabled = false; return; }
            var ray = camera.ScreenPointToRay(Mouse.current.position.ReadValue());
            var source = hoverTarget != null ? hoverTarget.GetComponent<MeshRenderer>() : null;
            var visible = source == null || source.enabled;
            var pointer = Mouse.current.position.ReadValue();
            var colliders = hoverTarget != null ? hoverTarget.GetComponentsInChildren<Collider>() : System.Array.Empty<Collider>();
            var hit = colliders.Length > 0 ? colliders.Any(collider => collider.enabled && collider.bounds.IntersectRay(ray)) :
                hoverTarget != null && hoverTarget.GetComponentsInChildren<Renderer>()
                    .Any(view => view.enabled && view.GetComponent<TextMesh>() == null && view.bounds.IntersectRay(ray));
            var hovered = visible && hit && Aqua.Core.S0WorldState.AcceptsWorldInput &&
                !Aqua.Core.AquaHudLayout.IsHudPoint(new Vector2(pointer.x, Screen.height - pointer.y));
            if (renderer != null) renderer.enabled = hovered;
        }
        private void SynchronizeScale()
        {
            if (scaleAnchor == null || hoverTarget == null) return;
            var scale = hoverTarget.transform.lossyScale;
            scaleAnchor.localScale = new Vector3(1f / Mathf.Max(0.001f, Mathf.Abs(scale.x)),
                1f / Mathf.Max(0.001f, Mathf.Abs(scale.y)), 1f / Mathf.Max(0.001f, Mathf.Abs(scale.z)));
        }
        private void OnDestroy()
        {
            if (text != null) AquaCjkFont.Release(text.font);
        }
    }
}
