using System.Collections.Generic;
using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// Presentation adapter: hides an entity's 3D mesh (without disabling the renderer, so
    /// gameplay visibility toggles still work, and without touching colliders) and shows a
    /// billboarded 2D sprite anchored at its foot. Reads gameplay state through probes only.
    /// </summary>
    public sealed class AquaEntitySkin : MonoBehaviour
    {
        private readonly List<Renderer> hiddenMeshes = new();
        private SpriteRenderer sprite;
        private SpriteRenderer flash;
        private System.Func<float> healthProbe;
        private System.Func<bool> highlightProbe;
        private Color highlightColor = AquaArt.Interact;
        private float lastHealth = float.NaN;
        private float flashRemaining;

        public void Configure(string spriteKey, float worldHeight, float footOffset, bool flat,
            System.Func<float> health = null, System.Func<bool> highlight = null, Color? highlightTint = null)
        {
            healthProbe = health;
            highlightProbe = highlight;
            if (highlightTint.HasValue) highlightColor = highlightTint.Value;

            HideMeshes();

            var holder = new GameObject("AquaSprite");
            holder.transform.SetParent(transform, false);
            holder.transform.localPosition = new Vector3(0f, footOffset, 0f);
            sprite = holder.AddComponent<SpriteRenderer>();
            sprite.sprite = AquaSpriteFactory.Get(spriteKey);
            holder.AddComponent<AquaBillboardSprite>().SetFlat(flat);
            ScaleTo(holder.transform, worldHeight);

            if (healthProbe != null)
            {
                var flashHolder = new GameObject("AquaFlash");
                flashHolder.transform.SetParent(holder.transform, false);
                flash = flashHolder.AddComponent<SpriteRenderer>();
                flash.sprite = sprite.sprite;
                flash.color = Color.white;
                flash.sortingOrder = 1;
                flash.enabled = false;
            }
        }

        private void HideMeshes()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is SpriteRenderer) continue;
                r.forceRenderingOff = true;
                hiddenMeshes.Add(r);
            }
        }

        private void ScaleTo(Transform holder, float worldHeight)
        {
            var h = sprite.sprite.bounds.size.y;
            if (h <= 0.0001f) return;
            // Compensate for the parent's own scale so sprite world size is predictable.
            var parentY = transform.lossyScale.y;
            var scale = worldHeight / h / Mathf.Max(0.0001f, parentY);
            holder.localScale = new Vector3(scale, scale, scale);
        }

        private void LateUpdate()
        {
            if (sprite == null) return;

            if (healthProbe != null)
            {
                var hp = healthProbe();
                if (!float.IsNaN(lastHealth) && hp < lastHealth) flashRemaining = 0.14f;
                lastHealth = hp;
                flashRemaining = Mathf.Max(0f, flashRemaining - Time.deltaTime);
                if (flash != null)
                {
                    flash.enabled = flashRemaining > 0f && sprite.enabled;
                    flash.sprite = sprite.sprite;
                    flash.transform.localScale = Vector3.one;
                    // The parent sprite's order is re-sorted every frame by the billboard; keep the
                    // flash one step in front of its own sprite so it never bleeds through neighbours.
                    flash.sortingOrder = sprite.sortingOrder + 1;
                }
            }

            if (highlightProbe != null)
                sprite.color = highlightProbe() ? highlightColor : Color.white;
        }

        private void OnDestroy()
        {
            foreach (var r in hiddenMeshes)
                if (r != null) r.forceRenderingOff = false;
        }
    }
}
