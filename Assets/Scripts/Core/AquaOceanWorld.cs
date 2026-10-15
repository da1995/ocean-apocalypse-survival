using UnityEngine;

namespace Aqua.Core
{
    // Optional S4 world space. S0's isolated acceptance scene keeps its original bounds.
    public static class AquaOceanWorld
    {
        // Playable sea bounds. Enlarged alongside the S4 region layout so the four
        // expeditions sit in open water with a real approach distance between them and
        // the base; the rendered sea plane already extends far past these limits.
        public const float MinX = -92f, MaxX = 92f, MinZ = -80f, MaxZ = 84f;
        public static bool Enabled { get; set; }
        public static bool Contains(Vector3 position, float margin = 0f) =>
            position.x >= MinX + margin && position.x <= MaxX - margin &&
            position.z >= MinZ + margin && position.z <= MaxZ - margin;
    }
}
