using System.Collections.Generic;
using System.Collections;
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
        private float transientRemaining;
        private float configuredWorldHeight;
        private string currentSpriteKey;
        private Coroutine chestSequence;
        private Aqua.S4.S4RegionExpeditionController chestRegion;
        private string chestId;
        private string chestTier;
        private string sequenceFinalKey;
        public bool IsPlayingSequence => chestSequence != null;

        public void Configure(string spriteKey, float worldHeight, float footOffset, bool flat,
            System.Func<float> health = null, System.Func<bool> highlight = null, Color? highlightTint = null)
        {
            healthProbe = health;
            highlightProbe = highlight;
            if (highlightTint.HasValue) highlightColor = highlightTint.Value;

            currentSpriteKey = spriteKey;
            ConfigureSprite(spriteKey, worldHeight, footOffset, flat);
        }

        public void ConfigureSprite(string spriteKey, float worldHeight, float footOffset, bool flat)
        {
            if (sprite != null) return;

            configuredWorldHeight = worldHeight;

            HideMeshes();

            // Cancel the graybox scale BEFORE rotating the billboard. Dividing only by Y
            // stretches boxes, boats and sharks, and rotating below that scale shears them.
            var root = new GameObject("AquaVisualRoot");
            root.transform.SetParent(transform, false);
            var inherited = transform.lossyScale;
            root.transform.localScale = new Vector3(Reciprocal(inherited.x), Reciprocal(inherited.y), Reciprocal(inherited.z));
            root.transform.position = transform.position + Vector3.up * footOffset;
            var holder = new GameObject("AquaSprite");
            holder.transform.SetParent(root.transform, false);
            sprite = holder.AddComponent<SpriteRenderer>();
            sprite.sprite = AquaSpriteFactory.Get(spriteKey);
            ScaleTo(holder.transform, worldHeight);
            holder.AddComponent<AquaBillboardSprite>().SetFlat(flat);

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

        public void SetSpriteKey(string spriteKey)
        {
            if (sprite != null && !IsPlayingSequence && transientRemaining <= 0f && spriteKey != currentSpriteKey)
            {
                currentSpriteKey = spriteKey;
                sprite.sprite = AquaSpriteFactory.Get(spriteKey);
            }
        }

        public void PlayTransient(string spriteKey, float seconds)
        {
            if (sprite == null || string.IsNullOrWhiteSpace(spriteKey)) return;
            currentSpriteKey = spriteKey;
            sprite.sprite = AquaSpriteFactory.Get(spriteKey);
            transientRemaining = Mathf.Max(transientRemaining, Mathf.Max(0f, seconds));
            ScaleTo(sprite.transform.parent, configuredWorldHeight);
        }

        public void ConfigureChestAnimation(Aqua.S4.S4RegionExpeditionController region, string id, string tier)
        {
            if (region == null || string.IsNullOrWhiteSpace(id)) return;
            if (chestRegion == region && chestId == id && chestTier == tier) return;
            if (chestRegion != null) chestRegion.ChestInteractionStarted -= OnChestInteractionStarted;
            chestRegion = region; chestId = id; chestTier = tier;
            chestRegion.ChestInteractionStarted += OnChestInteractionStarted;
        }

        private void OnChestInteractionStarted(string id)
        {
            if (id != chestId || sprite == null) return;
            if (chestSequence != null) StopCoroutine(chestSequence);
            sequenceFinalKey = "chest_" + chestTier + "_open";
            currentSpriteKey = sequenceFinalKey;
            chestSequence = StartCoroutine(PlayChestSequence());
        }

        private IEnumerator PlayChestSequence()
        {
            sprite.sprite = AquaSpriteFactory.Get("chest_" + chestTier + "_closed");
            yield return new WaitForSeconds(0.12f);
            sprite.sprite = AquaSpriteFactory.Get("chest_" + chestTier + "_opening");
            yield return new WaitForSeconds(0.24f);
            sprite.sprite = AquaSpriteFactory.Get(sequenceFinalKey);
            chestSequence = null;
        }

        private void HideMeshes()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer) || r.GetComponent<TextMesh>() != null) continue;
                r.forceRenderingOff = true;
                hiddenMeshes.Add(r);
            }
        }

        private void ScaleTo(Transform holder, float worldHeight)
        {
            var h = sprite.sprite.bounds.size.y;
            if (h <= 0.0001f) return;
            var scale = worldHeight / h;
            holder.localScale = new Vector3(scale, scale, scale);
        }

        private static float Reciprocal(float value) => 1f / Mathf.Max(0.0001f, Mathf.Abs(value));

        private void LateUpdate()
        {
            if (sprite == null) return;

            transientRemaining = Mathf.Max(0f, transientRemaining - Time.deltaTime);

            // Gameplay hides consumed/respawning objects through their original renderer.
            // The presentation must follow that state even though those meshes are suppressed.
            var visible = hiddenMeshes.Count == 0;
            foreach (var mesh in hiddenMeshes)
                if (mesh != null && mesh.enabled && mesh.gameObject.activeInHierarchy) { visible = true; break; }
            sprite.enabled = visible;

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
                sprite.color = highlightProbe() ? Color.Lerp(Color.white, highlightColor, 0.16f) : Color.white;
        }

        private void OnDestroy()
        {
            if (chestRegion != null) chestRegion.ChestInteractionStarted -= OnChestInteractionStarted;
            foreach (var r in hiddenMeshes)
                if (r != null) r.forceRenderingOff = false;
        }
    }
}
