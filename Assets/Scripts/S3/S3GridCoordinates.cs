using UnityEngine;

namespace Aqua.S3
{
    public static class S3GridCoordinates
    {
        public const float CellSize = 1f;
        public const float DeckHeight = 0.3f;
        public const int InitialHullWidth = 4;
        public const int InitialHullDepth = 4;
        public const int GridMinCell = -32;
        public const int GridMaxCell = 32;
        private const float GridOriginOffset = 2f;

        public static Vector3 CellCenterLocal(Vector2Int cell)
        {
            return new Vector3(cell.x + 0.5f - GridOriginOffset, DeckHeight, cell.y + 0.5f - GridOriginOffset);
        }

        public static bool TryLocalToCell(Vector3 raftLocalPoint, out Vector2Int cell)
        {
            cell = new Vector2Int(
                Mathf.FloorToInt((raftLocalPoint.x + GridOriginOffset) / CellSize),
                Mathf.FloorToInt((raftLocalPoint.z + GridOriginOffset) / CellSize));
            return IsValidCell(cell);
        }

        public static bool IsValidCell(Vector2Int cell)
        {
            return cell.x >= GridMinCell && cell.x <= GridMaxCell && cell.y >= GridMinCell && cell.y <= GridMaxCell;
        }

        public static bool IsInsideInitialHull(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < InitialHullWidth && cell.y >= 0 && cell.y < InitialHullDepth;
        }

        public static bool TryGetRotatedFootprint(Vector2Int footprint, int quarterTurns, out Vector2Int rotatedFootprint)
        {
            rotatedFootprint = default;
            if (footprint.x <= 0 || footprint.y <= 0 || !IsQuarterTurn(quarterTurns)) return false;
            rotatedFootprint = (quarterTurns & 1) == 0
                ? footprint
                : new Vector2Int(footprint.y, footprint.x);
            return true;
        }

        public static bool TryRotateFootprintCell(Vector2Int cell, Vector2Int footprint, int quarterTurns,
            out Vector2Int rotatedCell, out Vector2Int rotatedFootprint)
        {
            rotatedCell = default;
            rotatedFootprint = default;
            if (!TryGetRotatedFootprint(footprint, quarterTurns, out rotatedFootprint) ||
                cell.x < 0 || cell.x >= footprint.x || cell.y < 0 || cell.y >= footprint.y)
            {
                rotatedFootprint = default;
                return false;
            }

            switch (quarterTurns)
            {
                case 0: rotatedCell = cell; break;
                case 1: rotatedCell = new Vector2Int(cell.y, footprint.x - 1 - cell.x); break;
                case 2: rotatedCell = new Vector2Int(footprint.x - 1 - cell.x, footprint.y - 1 - cell.y); break;
                case 3: rotatedCell = new Vector2Int(footprint.y - 1 - cell.y, cell.x); break;
            }
            return true;
        }

        public static bool TryGetFootprintCenterLocal(Vector2Int anchorCell, Vector2Int footprint, int quarterTurns,
            out Vector3 center)
        {
            center = default;
            if (!IsValidCell(anchorCell) ||
                !TryGetRotatedFootprint(footprint, quarterTurns, out var rotated)) return false;
            center = new Vector3(
                anchorCell.x + rotated.x * 0.5f - GridOriginOffset,
                DeckHeight,
                anchorCell.y + rotated.y * 0.5f - GridOriginOffset);
            return true;
        }

        public static bool TryGetWallEdgeCenterLocal(Vector2Int cell, S3WallEdge baseEdge, int quarterTurns,
            out Vector3 center, out S3WallEdge rotatedEdge)
        {
            center = default;
            rotatedEdge = default;
            if (!IsValidCell(cell) || !IsQuarterTurn(quarterTurns) || !IsWallEdge(baseEdge)) return false;

            rotatedEdge = (S3WallEdge)(((int)baseEdge + quarterTurns) & 3);
            center = CellCenterLocal(cell) + WallEdgeOffset(rotatedEdge);
            return true;
        }

        public static bool IsQuarterTurn(int quarterTurns)
        {
            return quarterTurns >= 0 && quarterTurns <= 3;
        }

        public static Vector3 WallEdgeOffset(S3WallEdge edge)
        {
            switch (edge)
            {
                case S3WallEdge.North: return new Vector3(0f, 0f, 0.5f);
                case S3WallEdge.East: return new Vector3(0.5f, 0f, 0f);
                case S3WallEdge.South: return new Vector3(0f, 0f, -0.5f);
                case S3WallEdge.West: return new Vector3(-0.5f, 0f, 0f);
                default: return Vector3.zero;
            }
        }

        private static bool IsWallEdge(S3WallEdge edge)
        {
            return (int)edge >= (int)S3WallEdge.North && (int)edge <= (int)S3WallEdge.West;
        }
    }
}
