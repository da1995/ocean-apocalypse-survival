namespace Aqua.SceneFlow
{
    /// <summary>
    /// Implemented by a stage-side component placed in the Title scene.
    /// Routes the primary title menu into that stage's gameplay scene while keeping the
    /// Aqua.S0.Runtime assembly free of references to stage assemblies.
    /// </summary>
    public interface ITitleGameSource
    {
        string GameplaySceneId { get; }
        bool HasValidSave { get; }
        bool TryPrepareContinue();
        void PrepareNewGame();
    }
    public interface ITitleSaveManagement
    {
        bool HasStoredSave { get; }
        bool TryDeleteSave(out string message);
    }
}
