using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S3
{
    [Serializable]
    public sealed class S3MaterialAmount
    {
        public string itemId;
        public int quantity;

        public S3MaterialAmount() { }

        public S3MaterialAmount(string id, int count)
        {
            itemId = id;
            quantity = count;
        }

        public S3MaterialAmount Copy() => new S3MaterialAmount(itemId, quantity);
    }

    public readonly struct S3GridEdge : IEquatable<S3GridEdge>
    {
        public readonly Vector2Int Cell;
        public readonly S3WallEdge Edge;

        public S3GridEdge(Vector2Int cell, S3WallEdge edge)
        {
            Cell = cell;
            Edge = edge;
        }

        public static S3GridEdge Canonical(Vector2Int cell, S3WallEdge edge)
        {
            switch (edge)
            {
                case S3WallEdge.West: return new S3GridEdge(cell + Vector2Int.left, S3WallEdge.East);
                case S3WallEdge.South: return new S3GridEdge(cell + Vector2Int.down, S3WallEdge.North);
                default: return new S3GridEdge(cell, edge);
            }
        }

        public bool Touches(Vector2Int cell)
        {
            var other = Edge switch
            {
                S3WallEdge.North => Cell + Vector2Int.up,
                S3WallEdge.East => Cell + Vector2Int.right,
                S3WallEdge.South => Cell + Vector2Int.down,
                S3WallEdge.West => Cell + Vector2Int.left,
                _ => Cell
            };
            return Cell == cell || other == cell;
        }

        public bool Equals(S3GridEdge other) => Cell == other.Cell && Edge == other.Edge;
        public override bool Equals(object obj) => obj is S3GridEdge other && Equals(other);
        public override int GetHashCode() => (Cell.GetHashCode() * 397) ^ (int)Edge;
        public static bool operator ==(S3GridEdge left, S3GridEdge right) => left.Equals(right);
        public static bool operator !=(S3GridEdge left, S3GridEdge right) => !left.Equals(right);
    }

    public readonly struct S3BuildValidation
    {
        public readonly bool IsValid;
        public readonly string Code;
        public readonly string Message;

        public S3BuildValidation(bool valid, string code, string message)
        {
            IsValid = valid;
            Code = code;
            Message = message;
        }

        public static S3BuildValidation Valid() => new S3BuildValidation(true, "OK", "可以建造");
        public static S3BuildValidation Invalid(string code, string message) => new S3BuildValidation(false, code, message);
    }

    public sealed class S3PlacedModuleRecord
    {
        private readonly S3MaterialAmount[] constructionInputs;

        public string Id { get; }
        public S3ModuleKind Kind { get; }
        public S3ModuleLayer Layer => S3ModuleCatalog.GetSpecification(Kind).Layer;
        public Vector2Int AnchorCell { get; private set; }
        public int RotationQuarterTurns { get; private set; }
        public S3WallEdge WallEdge { get; private set; }
        public bool IsCore { get; }
        public bool IsLegacy { get; }
        public bool IsComplete { get; internal set; }
        public float Health { get; internal set; } = 100f;
        public bool Powered { get; internal set; } = true;
        public bool IsOperational => IsComplete && Health > 0f && Powered;
        public GameObject View { get; internal set; }
        public IReadOnlyList<S3MaterialAmount> ConstructionInputs => constructionInputs;

        public S3PlacedModuleRecord(string id, S3ModuleKind kind, Vector2Int anchorCell, int rotationQuarterTurns,
            S3WallEdge wallEdge, IEnumerable<S3MaterialAmount> inputs, bool isCore, bool isLegacy, bool isComplete)
        {
            Id = string.IsNullOrWhiteSpace(id) ? throw new ArgumentException(nameof(id)) : id;
            Kind = kind;
            AnchorCell = anchorCell;
            RotationQuarterTurns = rotationQuarterTurns;
            WallEdge = wallEdge;
            IsCore = isCore;
            IsLegacy = isLegacy;
            IsComplete = isComplete;
            constructionInputs = (inputs ?? Enumerable.Empty<S3MaterialAmount>())
                .Where(x => x != null)
                .Select(x => x.Copy())
                .ToArray();
        }

        public IReadOnlyList<Vector2Int> OccupiedCells()
        {
            var specification = S3ModuleCatalog.GetSpecification(Kind);
            if (specification.Layer == S3ModuleLayer.Edge) return Array.Empty<Vector2Int>();
            S3GridCoordinates.TryGetRotatedFootprint(specification.Footprint, RotationQuarterTurns, out var size);
            var cells = new List<Vector2Int>(size.x * size.y);
            for (var x = 0; x < size.x; x++)
                for (var z = 0; z < size.y; z++)
                    cells.Add(new Vector2Int(AnchorCell.x + x, AnchorCell.y + z));
            return cells;
        }

        public S3GridEdge EdgeKey()
        {
            return S3GridEdge.Canonical(AnchorCell, WallEdge);
        }

        internal void UpdatePlacement(Vector2Int anchorCell, int rotationQuarterTurns, S3WallEdge wallEdge)
        {
            AnchorCell = anchorCell;
            RotationQuarterTurns = rotationQuarterTurns;
            WallEdge = wallEdge;
        }
    }

    public static class S3BuildCostCatalog
    {
        public static IReadOnlyList<S3MaterialAmount> DefaultCosts(S3ModuleKind kind)
        {
            switch (kind)
            {
                case S3ModuleKind.DeckPanel: return Costs(("wood", 6), ("plastic", 2));
                case S3ModuleKind.WallSegment: return Costs(("wood", 3), ("metal", 1));
                case S3ModuleKind.Storage: return Costs(("wood", 6), ("plastic", 4));
                case S3ModuleKind.Purifier: return Costs(("wood", 6), ("metal", 2), ("plastic", 2));
                case S3ModuleKind.Campfire: return Costs(("wood", 4), ("metal", 1));
                case S3ModuleKind.Workbench: return Costs(("wood", 4), ("metal", 2));
                case S3ModuleKind.Lighting: return Costs(("metal", 2), ("plastic", 1));
                case S3ModuleKind.RepairPoint: return Costs(("wood", 2), ("metal", 4));
                default: return Array.Empty<S3MaterialAmount>();
            }
        }

        private static IReadOnlyList<S3MaterialAmount> Costs(params (string id, int quantity)[] values)
        {
            return values.Select(x => new S3MaterialAmount(x.id, x.quantity)).ToArray();
        }
    }
}
