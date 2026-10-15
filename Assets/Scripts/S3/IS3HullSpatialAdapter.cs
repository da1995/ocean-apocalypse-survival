namespace Aqua.S3
{
    /// <summary>Optional stage adapter used by a region to validate the real S3 hull footprint.</summary>
    public interface IS3HullSpatialAdapter
    {
        bool TryValidateMove(UnityEngine.Vector3 currentHullPosition, UnityEngine.Vector3 delta,
            UnityEngine.Transform hullRoot, Aqua.Player.S0PlayerController player, out string reason);
    }
    public interface IS3HullRecoverySpatialAdapter
    {
        bool TryFindRepairRecovery(UnityEngine.Transform hullRoot, Aqua.Player.S0PlayerController player,
            out UnityEngine.Vector3 offset);
    }
}
