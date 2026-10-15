using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S3
{
    [DisallowMultipleComponent]
    public sealed class S3PlacedModule : MonoBehaviour
    {
        [SerializeField] private string moduleId;
        [SerializeField] private S3ModuleKind kind;
        [SerializeField] private Vector2Int anchorCell;
        [SerializeField] private int rotationQuarterTurns;
        [SerializeField] private S3WallEdge wallEdge;
        [SerializeField] private bool complete = true;
        [SerializeField] private S3MaterialAmount[] constructionInputs;

        public string ModuleId => moduleId;
        public S3ModuleKind Kind => kind;
        public Vector2Int AnchorCell => anchorCell;
        public int RotationQuarterTurns => rotationQuarterTurns;
        public S3WallEdge WallEdge => wallEdge;
        public bool IsComplete => complete;
        public S3ModuleMarker Marker => GetComponent<S3ModuleMarker>();
        public IReadOnlyList<S3MaterialAmount> ConstructionInputs => constructionInputs ?? System.Array.Empty<S3MaterialAmount>();

        public void Configure(S3PlacedModuleRecord record)
        {
            moduleId = record.Id;
            kind = record.Kind;
            anchorCell = record.AnchorCell;
            rotationQuarterTurns = record.RotationQuarterTurns;
            wallEdge = record.WallEdge;
            complete = record.IsComplete;
            constructionInputs = new List<S3MaterialAmount>(record.ConstructionInputs).ConvertAll(x => x.Copy()).ToArray();
        }

        public S3PlacedModuleRecord ToRecord()
        {
            return new S3PlacedModuleRecord(moduleId, kind, anchorCell, rotationQuarterTurns, wallEdge,
                constructionInputs, false, false, complete) { View = gameObject };
        }
    }
}
