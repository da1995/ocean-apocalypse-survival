using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S3
{
    public enum S3ModuleKind
    {
        DeckPanel,
        WallSegment,
        Storage,
        Purifier,
        Campfire,
        Workbench,
        Lighting,
        RepairPoint
    }

    public enum S3ModuleLayer
    {
        Deck,
        Edge,
        Facility
    }

    public enum S3WallEdge
    {
        North,
        East,
        South,
        West
    }

    public readonly struct S3ModuleSpecification
    {
        public S3ModuleLayer Layer { get; }
        public Vector2Int Footprint { get; }

        public S3ModuleSpecification(S3ModuleLayer layer, Vector2Int footprint)
        {
            Layer = layer;
            Footprint = footprint;
        }
    }

    public static class S3ModuleCatalog
    {
        public static S3ModuleSpecification GetSpecification(S3ModuleKind kind)
        {
            if (!TryGetSpecification(kind, out var specification))
                throw new ArgumentOutOfRangeException(nameof(kind));
            return specification;
        }

        public static bool TryGetSpecification(S3ModuleKind kind, out S3ModuleSpecification specification)
        {
            switch (kind)
            {
                case S3ModuleKind.DeckPanel:
                    specification = new S3ModuleSpecification(S3ModuleLayer.Deck, new Vector2Int(2, 2));
                    return true;
                case S3ModuleKind.WallSegment:
                    specification = new S3ModuleSpecification(S3ModuleLayer.Edge, Vector2Int.one);
                    return true;
                case S3ModuleKind.Storage:
                case S3ModuleKind.Purifier:
                case S3ModuleKind.Campfire:
                case S3ModuleKind.Workbench:
                case S3ModuleKind.Lighting:
                case S3ModuleKind.RepairPoint:
                    specification = new S3ModuleSpecification(S3ModuleLayer.Facility, Vector2Int.one);
                    return true;
                default:
                    specification = default;
                    return false;
            }
        }
    }

    [DisallowMultipleComponent]
    public sealed class S3ModuleMarker : MonoBehaviour
    {
        [SerializeField] private S3ModuleKind kind;
        [SerializeField] private S3WallEdge wallEdge = S3WallEdge.North;
        [SerializeField] private Transform interactionPoint;
        [SerializeField] private S3MaterialAmount[] constructionInputs = Array.Empty<S3MaterialAmount>();
        [SerializeField] private bool isTechnicalGraybox = true;

        public S3ModuleKind Kind => kind;
        public S3WallEdge WallEdge => wallEdge;
        public Transform InteractionPoint => interactionPoint;
        public bool IsTechnicalGraybox => isTechnicalGraybox;
        public bool HasInteractionPoint => interactionPoint != null;
        public IReadOnlyList<S3MaterialAmount> ConstructionInputs => constructionInputs ?? Array.Empty<S3MaterialAmount>();

        public S3ModuleSpecification Specification
        {
            get
            {
                if (!S3ModuleCatalog.TryGetSpecification(kind, out var specification))
                    throw new InvalidOperationException("Unknown S3 module kind: " + kind);
                return specification;
            }
        }

        public void ConfigureGraybox(S3ModuleKind moduleKind, Transform moduleInteractionPoint,
            S3WallEdge moduleWallEdge = S3WallEdge.North, IEnumerable<S3MaterialAmount> moduleInputs = null)
        {
            Configure(moduleKind, moduleInteractionPoint, moduleWallEdge, moduleInputs, true);
        }

        public void ConfigureArt(S3ModuleKind moduleKind, Transform moduleInteractionPoint,
            S3WallEdge moduleWallEdge = S3WallEdge.North, IEnumerable<S3MaterialAmount> moduleInputs = null)
        {
            Configure(moduleKind, moduleInteractionPoint, moduleWallEdge, moduleInputs, false);
        }

        private void Configure(S3ModuleKind moduleKind, Transform moduleInteractionPoint,
            S3WallEdge moduleWallEdge, IEnumerable<S3MaterialAmount> moduleInputs, bool technicalGraybox)
        {
            if (!S3ModuleCatalog.TryGetSpecification(moduleKind, out _))
                throw new ArgumentOutOfRangeException(nameof(moduleKind));
            if ((int)moduleWallEdge < (int)S3WallEdge.North || (int)moduleWallEdge > (int)S3WallEdge.West)
                throw new ArgumentOutOfRangeException(nameof(moduleWallEdge));

            kind = moduleKind;
            interactionPoint = moduleInteractionPoint;
            wallEdge = moduleWallEdge;
            isTechnicalGraybox = technicalGraybox;
            constructionInputs = (moduleInputs ?? S3BuildCostCatalog.DefaultCosts(moduleKind))
                .Where(x => x != null)
                .Select(x => x.Copy())
                .ToArray();
        }
    }
}
