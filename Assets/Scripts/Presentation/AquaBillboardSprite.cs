using UnityEngine;

namespace Aqua.Presentation
{
    /// <summary>
    /// Keeps a sprite facing the orthographic iso camera and depth-sorted by its world
    /// position, so billboarded 2D actors read as upright and overlap correctly.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class AquaBillboardSprite : MonoBehaviour
    {
        private Camera view;
        private Transform viewTransform;
        [SerializeField] private bool flat;

        public void SetFlat(bool value)
        {
            flat = value;
            if (flat) transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Synchronize();
        }

        private void LateUpdate() => Synchronize();

        public void Synchronize()
        {
            if (view == null)
            {
                view = Camera.main;
                viewTransform = view != null ? view.transform : null;
                if (view == null) return;
            }

            if (!flat)
                transform.rotation = viewTransform.rotation;

            // Deterministic back-to-front order along the camera view direction.
            var depth = Vector3.Dot(transform.position, viewTransform.forward);
            GetComponent<SpriteRenderer>().sortingOrder = -Mathf.RoundToInt(depth * 100f);
        }
    }
}
