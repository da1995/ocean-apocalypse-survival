using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>Short-lived billboarded VFX playback driven by gameplay presentation events.</summary>
    public sealed class AquaTransientEffect : MonoBehaviour
    {
        private SpriteRenderer sprite;
        private string keyPrefix;
        private int frameCount;
        private float duration;
        private float elapsed;
        private float worldHeight;

        public static GameObject Spawn(string prefix, Vector3 position, int frames = 4,
            float seconds = 0.24f, float height = 0.65f)
        {
            var go = new GameObject("AquaFX_" + prefix);
            go.transform.position = position;
            var effect = go.AddComponent<AquaTransientEffect>();
            effect.Configure(prefix, frames, seconds, height);
            return go;
        }

        private void Configure(string prefix, int frames, float seconds, float height)
        {
            keyPrefix = prefix;
            frameCount = Mathf.Max(1, frames);
            duration = Mathf.Max(0.01f, seconds);
            worldHeight = Mathf.Max(0.05f, height);
            sprite = gameObject.AddComponent<SpriteRenderer>();
            gameObject.AddComponent<AquaBillboardSprite>().SetFlat(false);
            UpdateFrame();
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            if (elapsed >= duration)
            {
                Destroy(gameObject);
                return;
            }
            UpdateFrame();
        }

        private void UpdateFrame()
        {
            if (sprite == null) return;
            var frame = Mathf.Min(frameCount - 1, Mathf.FloorToInt(elapsed / duration * frameCount)) + 1;
            sprite.sprite = AquaSpriteFactory.Get(keyPrefix + "_" + frame.ToString("00"));
            var sourceHeight = Mathf.Max(0.0001f, sprite.sprite.bounds.size.y);
            var scale = worldHeight / sourceHeight;
            transform.localScale = new Vector3(scale, scale, scale);
        }
    }
}
