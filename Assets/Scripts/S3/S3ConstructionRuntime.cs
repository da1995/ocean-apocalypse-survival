using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    public sealed class S3ConstructionRuntime
    {
        public Func<Vector2Int, bool> ExternalCellReserved { get; set; }
        public Func<S3PlacedModuleRecord, bool> ExternalModuleBusy { get; set; }
        private readonly HashSet<Vector2Int> deckCells = new HashSet<Vector2Int>();
        private readonly HashSet<S3GridEdge> wallEdges = new HashSet<S3GridEdge>();
        private readonly List<S3PlacedModuleRecord> modules = new List<S3PlacedModuleRecord>();
        private int nextModuleNumber = 1;

        public IReadOnlyCollection<Vector2Int> DeckCells => deckCells;
        public IReadOnlyCollection<S3GridEdge> WallEdges => wallEdges;
        public IReadOnlyList<S3PlacedModuleRecord> Modules => modules;

        public S3ConstructionRuntime()
        {
            SeedInitialHull();
        }

        public void SeedInitialHull()
        {
            if (deckCells.Count > 0) return;
            for (var x = 0; x < S3GridCoordinates.InitialHullWidth; x++)
                for (var z = 0; z < S3GridCoordinates.InitialHullDepth; z++)
                    deckCells.Add(new Vector2Int(x, z));

            AddSeedRecord(S3ModuleKind.DeckPanel, new Vector2Int(0, 0));
            AddSeedRecord(S3ModuleKind.DeckPanel, new Vector2Int(2, 0));
            AddSeedRecord(S3ModuleKind.DeckPanel, new Vector2Int(0, 2));
            AddSeedRecord(S3ModuleKind.DeckPanel, new Vector2Int(2, 2));
        }

        public bool TrySeedLegacyFacility(string facilityId, Vector2Int cell, GameObject view, out string error)
        {
            return TrySeedLegacyFacility(facilityId, cell, view, null, out error);
        }

        public bool TrySeedLegacyFacility(string facilityId, Vector2Int cell, GameObject view,
            IEnumerable<S3MaterialAmount> costs, out string error)
        {
            error = null;
            var kind = facilityId switch
            {
                "storage_basic" => S3ModuleKind.Storage,
                "purifier_basic" => S3ModuleKind.Purifier,
                "workbench_basic" => S3ModuleKind.Workbench,
                "campfire" => S3ModuleKind.Campfire,
                "S3_Legacy_Campfire" => S3ModuleKind.Campfire,
                _ => S3ModuleKind.RepairPoint
            };
            if (kind == S3ModuleKind.RepairPoint)
            {
                error = "S3_LEGACY_FACILITY_UNKNOWN";
                return false;
            }

            var validation = ValidatePlacement(kind, cell, 0, S3WallEdge.North, default, false);
            if (!validation.IsValid && validation.Code != "S3_FACILITY_OCCUPIED")
            {
                error = validation.Code;
                return false;
            }
            if (FindFacilityAtCell(cell) != null)
            {
                error = "S3_FACILITY_DUPLICATE";
                return false;
            }

            var record = new S3PlacedModuleRecord(facilityId, kind, cell, 0, S3WallEdge.North,
                costs ?? S3BuildCostCatalog.DefaultCosts(kind), false, true, true) { View = view };
            modules.Add(record);
            return true;
        }

        public S3BuildValidation ValidatePlacement(S3ModuleKind kind, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, Vector2Int playerCell, bool hasPlayerCell)
        {
            if (!S3ModuleCatalog.TryGetSpecification(kind, out var specification))
                return S3BuildValidation.Invalid("S3_MODULE_UNKNOWN", "未知建造模块");
            if (!S3GridCoordinates.IsQuarterTurn(quarterTurns))
                return S3BuildValidation.Invalid("S3_ROTATION_INVALID", "只允许四向旋转");
            if (!S3GridCoordinates.IsValidCell(anchorCell))
                return S3BuildValidation.Invalid("S3_GRID_OUT_OF_BOUNDS", "目标超出船体网格");

            if (specification.Layer == S3ModuleLayer.Edge)
                return ValidateWall(anchorCell, wallEdge, playerCell, hasPlayerCell);

            if (!S3GridCoordinates.TryGetRotatedFootprint(specification.Footprint, quarterTurns, out var footprint))
                return S3BuildValidation.Invalid("S3_FOOTPRINT_INVALID", "模块占地无效");

            var candidateCells = Cells(anchorCell, footprint).ToArray();
            if (candidateCells.Any(cell => !S3GridCoordinates.IsValidCell(cell)))
                return S3BuildValidation.Invalid("S3_GRID_OUT_OF_BOUNDS", "目标超出船体网格");
            if (hasPlayerCell && candidateCells.Contains(playerCell))
                return S3BuildValidation.Invalid("S3_PLAYER_BLOCKED", "玩家正位于目标占地内");

            if (specification.Layer == S3ModuleLayer.Deck)
            {
                if (candidateCells.Any(deckCells.Contains))
                    return S3BuildValidation.Invalid("S3_DECK_OVERLAP", "甲板与现有甲板重叠");
                if (!SharesCompleteDeckEdge(candidateCells, footprint))
                    return S3BuildValidation.Invalid("S3_DECK_NOT_CONNECTED", "甲板必须与现有甲板共享完整边");

                var candidateDeck = new HashSet<Vector2Int>(deckCells);
                foreach (var cell in candidateCells) candidateDeck.Add(cell);
                return IsHullAndFacilityAccessValid(candidateDeck, wallEdges, modules, null)
                    ? S3BuildValidation.Valid()
                    : S3BuildValidation.Invalid("S3_PATH_BLOCKED", "放置后会破坏船体连通或设施通路");
            }

            if (candidateCells.Any(cell => !deckCells.Contains(cell)))
                return S3BuildValidation.Invalid("S3_NO_DECK_SUPPORT", "设施必须完全落在已铺设甲板上");
            if (candidateCells.Any(cell => !modules.Any(module => module.Layer == S3ModuleLayer.Deck && module.IsComplete && module.OccupiedCells().Contains(cell))))
                return S3BuildValidation.Invalid("S3_DECK_INCOMPLETE", "请等待支撑甲板完工");
            if (candidateCells.Any(cell => FindFacilityAtCell(cell) != null))
                return S3BuildValidation.Invalid("S3_FACILITY_OCCUPIED", "该格已有设施");
            if (candidateCells.Any(cell => ExternalCellReserved?.Invoke(cell) == true))
                return S3BuildValidation.Invalid("S3_FACILITY_OCCUPIED", "该格已有种植箱");
            if (kind != S3ModuleKind.Storage && S3RuntimeConfig.FacilityId(kind) != null && modules.Any(module => module.Kind == kind))
                return S3BuildValidation.Invalid("S3_FACILITY_DUPLICATE", "该基础设施只能建造一个");

            var candidate = new S3PlacedModuleRecord("preview", kind, anchorCell, quarterTurns, wallEdge,
                S3BuildCostCatalog.DefaultCosts(kind), false, false, true);
            var candidateModules = new List<S3PlacedModuleRecord>(modules) { candidate };
            return IsHullAndFacilityAccessValid(deckCells, wallEdges, candidateModules, null)
                ? S3BuildValidation.Valid()
                : S3BuildValidation.Invalid("S3_PATH_BLOCKED", "放置后会破坏设施通路");
        }

        public bool TryCommitPlacement(S3ModuleKind kind, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, Vector2Int playerCell, bool hasPlayerCell, S3MaterialAmount[] costs,
            S1Inventory inventory, out S3PlacedModuleRecord record, out S3BuildValidation validation)
        {
            record = null;
            validation = ValidatePlacement(kind, anchorCell, quarterTurns, wallEdge, playerCell, hasPlayerCell);
            if (!validation.IsValid) return false;
            if (inventory == null)
            {
                validation = S3BuildValidation.Invalid("S3_INVENTORY_MISSING", "建造库存不可用");
                return false;
            }

            var normalizedCosts = NormalizeCosts(costs ?? S3BuildCostCatalog.DefaultCosts(kind));
            var inputs = normalizedCosts.Select(x => new S1Amount { itemId = x.itemId, quantity = x.quantity }).ToArray();
            if (!inventory.TryExchange(inputs, null, out var error))
            {
                var missing = S1MaterialFeedback.Missing(inventory, inputs);
                validation = S3BuildValidation.Invalid("S3_MATERIALS_INSUFFICIENT", missing.Length > 0 ? missing : error);
                return false;
            }

            record = new S3PlacedModuleRecord("S3_Module_" + nextModuleNumber++, kind, anchorCell, quarterTurns,
                wallEdge, normalizedCosts, false, false, true);
            CommitOccupancy(record);
            modules.Add(record);
            validation = S3BuildValidation.Valid();
            return true;
        }

        public S3PlacedModuleRecord FindById(string id)
        {
            return modules.FirstOrDefault(x => x.Id == id);
        }

        public bool RemoveLegacyModule(string id)
        {
            var record = modules.FirstOrDefault(module => module.Id == id && module.IsLegacy);
            return record != null && modules.Remove(record);
        }

        public S3PlacedModuleRecord FindFacilityAtCell(Vector2Int cell)
        {
            return modules.FirstOrDefault(x => x.Layer == S3ModuleLayer.Facility && x.OccupiedCells().Contains(cell));
        }

        public S3PlacedModuleRecord FindModuleAtCell(Vector2Int cell)
        {
            return modules.LastOrDefault(x => x.Layer != S3ModuleLayer.Edge && x.OccupiedCells().Contains(cell));
        }

        public S3PlacedModuleRecord FindWallAtEdge(Vector2Int cell, S3WallEdge edge)
        {
            var key = S3GridEdge.Canonical(cell, edge);
            return modules.LastOrDefault(x => x.Layer == S3ModuleLayer.Edge && x.EdgeKey() == key);
        }

        public bool TryRemove(S3PlacedModuleRecord record, Vector2Int playerCell, bool hasPlayerCell,
            S1Inventory inventory, out S3BuildValidation validation)
        {
            validation = ValidateRemoval(record, playerCell, hasPlayerCell);
            if (!validation.IsValid) return false;
            if (inventory == null)
            {
                validation = S3BuildValidation.Invalid("S3_INVENTORY_MISSING", "拆除库存不可用");
                return false;
            }

            var refunds = record.ConstructionInputs
                .Select(x => new S1Amount { itemId = x.itemId, quantity = Mathf.FloorToInt(x.quantity * 0.8f) })
                .Where(x => x.quantity > 0)
                .ToArray();
            if (!inventory.TryExchange(null, refunds, out var error))
            {
                validation = S3BuildValidation.Invalid("S3_REFUND_CAPACITY", error ?? "背包无法容纳返还材料");
                return false;
            }

            RemoveOccupancy(record);
            modules.Remove(record);
            validation = S3BuildValidation.Valid();
            return true;
        }

        public bool TryMove(S3PlacedModuleRecord record, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, Vector2Int playerCell, bool hasPlayerCell, out S3BuildValidation validation)
        {
            validation = ValidateRemoval(record, playerCell, hasPlayerCell);
            if (!validation.IsValid && validation.Code != "S3_PATH_BLOCKED") return false;
            if (record == null || !modules.Contains(record) || record.IsCore || !record.IsComplete)
            {
                validation = S3BuildValidation.Invalid("S3_MODULE_NOT_MOVABLE", "该模块当前不能移动");
                return false;
            }

            var oldAnchor = record.AnchorCell;
            var oldRotation = record.RotationQuarterTurns;
            var oldEdge = record.WallEdge;
            RemoveOccupancy(record);
            modules.Remove(record);
            validation = ValidatePlacement(record.Kind, anchorCell, quarterTurns, wallEdge, playerCell, hasPlayerCell);
            if (!validation.IsValid)
            {
                modules.Add(record);
                CommitOccupancy(record);
                record.UpdatePlacement(oldAnchor, oldRotation, oldEdge);
                return false;
            }

            record.UpdatePlacement(anchorCell, quarterTurns, wallEdge);
            modules.Add(record);
            CommitOccupancy(record);
            return true;
        }

        public S3BuildValidation ValidateMove(S3PlacedModuleRecord record, Vector2Int anchorCell, int quarterTurns,
            S3WallEdge wallEdge, Vector2Int playerCell, bool hasPlayerCell)
        {
            if (record == null || !modules.Contains(record) || record.IsCore || !record.IsComplete)
                return S3BuildValidation.Invalid("S3_MODULE_NOT_MOVABLE", "该模块当前不能移动");
            var validation = ValidateRemoval(record, playerCell, hasPlayerCell);
            if (!validation.IsValid && validation.Code != "S3_PATH_BLOCKED") return validation;
            RemoveOccupancy(record);
            modules.Remove(record);
            validation = ValidatePlacement(record.Kind, anchorCell, quarterTurns, wallEdge, playerCell, hasPlayerCell);
            modules.Add(record);
            CommitOccupancy(record);
            return validation;
        }

        public S3BuildValidation ValidateRemoval(S3PlacedModuleRecord record, Vector2Int playerCell, bool hasPlayerCell)
        {
            if (record == null || !modules.Contains(record))
                return S3BuildValidation.Invalid("S3_MODULE_MISSING", "目标模块不存在");
            if (record.IsCore)
                return S3BuildValidation.Invalid("S3_CORE_MODULE", "核心模块不能拆除");
            if (!record.IsComplete)
                return S3BuildValidation.Invalid("S3_MODULE_INCOMPLETE", "施工中的模块不能拆除");
            if (ExternalModuleBusy?.Invoke(record) == true)
                return S3BuildValidation.Invalid("S3_MODULE_BUSY", "该设施有待完成或领取的生产任务");
            if (record.Layer == S3ModuleLayer.Deck && record.OccupiedCells().Any(cell => ExternalCellReserved?.Invoke(cell) == true))
                return S3BuildValidation.Invalid("S3_DECK_DEPENDENCY", "种植箱依赖该甲板，请先回收空种植箱");
            if (hasPlayerCell && record.OccupiedCells().Contains(playerCell))
                return S3BuildValidation.Invalid("S3_PLAYER_BLOCKED", "玩家正位于目标模块内");
            if (record.Layer == S3ModuleLayer.Edge && hasPlayerCell && record.EdgeKey().Touches(playerCell))
                return S3BuildValidation.Invalid("S3_PLAYER_BLOCKED", "玩家正在墙边");

            var candidateModules = modules.Where(x => x != record).ToList();
            var candidateDeck = new HashSet<Vector2Int>(deckCells);
            var candidateWalls = new HashSet<S3GridEdge>(wallEdges);
            if (record.Layer == S3ModuleLayer.Deck)
            {
                foreach (var cell in record.OccupiedCells()) candidateDeck.Remove(cell);
                if (candidateModules.Any(x => x.Layer != S3ModuleLayer.Edge && x.OccupiedCells().Any(record.OccupiedCells().Contains)))
                    return S3BuildValidation.Invalid("S3_DECK_DEPENDENCY", "仍有模块依赖该甲板");
                if (candidateModules.Any(x => x.Layer == S3ModuleLayer.Edge && x.EdgeKey().TouchesAny(record.OccupiedCells())))
                    return S3BuildValidation.Invalid("S3_WALL_DEPENDENCY", "仍有墙段依赖该甲板");
            }
            else if (record.Layer == S3ModuleLayer.Edge)
            {
                candidateWalls.Remove(record.EdgeKey());
            }

            if (!IsHullAndFacilityAccessValid(candidateDeck, candidateWalls, candidateModules, null))
                return S3BuildValidation.Invalid("S3_PATH_BLOCKED", "拆除后会破坏船体连通或设施通路");
            return S3BuildValidation.Valid();
        }

        private S3BuildValidation ValidateWall(Vector2Int cell, S3WallEdge edge, Vector2Int playerCell, bool hasPlayerCell)
        {
            if (!modules.Any(module => module.Layer == S3ModuleLayer.Deck && module.IsComplete && module.OccupiedCells().Contains(cell)))
                return S3BuildValidation.Invalid("S3_NO_DECK_SUPPORT", "墙段必须安装在甲板边缘");
            var key = S3GridEdge.Canonical(cell, edge);
            if (wallEdges.Contains(key))
                return S3BuildValidation.Invalid("S3_WALL_OCCUPIED", "该墙边已有墙段");
            if (hasPlayerCell && cell == playerCell)
                return S3BuildValidation.Invalid("S3_PLAYER_BLOCKED", "玩家正位于目标墙边格");
            var candidateWalls = new HashSet<S3GridEdge>(wallEdges) { key };
            return IsHullAndFacilityAccessValid(new HashSet<Vector2Int>(deckCells), candidateWalls, modules, null)
                ? S3BuildValidation.Valid()
                : S3BuildValidation.Invalid("S3_PATH_BLOCKED", "墙段不能封闭船体通路");
        }

        private bool SharesCompleteDeckEdge(IReadOnlyList<Vector2Int> cells, Vector2Int footprint)
        {
            var candidate = new HashSet<Vector2Int>(cells);
            var minX = cells.Min(x => x.x);
            var maxX = cells.Max(x => x.x);
            var minZ = cells.Min(x => x.y);
            var maxZ = cells.Max(x => x.y);
            var completeCells = new HashSet<Vector2Int>(modules.Where(module => module.Layer == S3ModuleLayer.Deck && module.IsComplete).SelectMany(module => module.OccupiedCells()));
            var north = Enumerable.Range(minX, footprint.x).Select(x => new Vector2Int(x, maxZ + 1)).Count(completeCells.Contains);
            var south = Enumerable.Range(minX, footprint.x).Select(x => new Vector2Int(x, minZ - 1)).Count(completeCells.Contains);
            var east = Enumerable.Range(minZ, footprint.y).Select(z => new Vector2Int(maxX + 1, z)).Count(completeCells.Contains);
            var west = Enumerable.Range(minZ, footprint.y).Select(z => new Vector2Int(minX - 1, z)).Count(completeCells.Contains);
            return north == footprint.x || south == footprint.x || east == footprint.y || west == footprint.y;
        }

        private bool IsHullAndFacilityAccessValid(HashSet<Vector2Int> candidateDeck, HashSet<S3GridEdge> candidateWalls,
            IReadOnlyList<S3PlacedModuleRecord> candidateModules, S3PlacedModuleRecord ignored)
        {
            if (!candidateDeck.Contains(new Vector2Int(2, 2))) return false;
            var visited = ReachableCells(candidateDeck, candidateWalls, candidateModules);
            if (visited.Count != candidateDeck.Count(x => !candidateModules.Any(m => m.Layer == S3ModuleLayer.Facility && m.OccupiedCells().Contains(x))))
                return false;

            foreach (var facility in candidateModules.Where(x => x.Layer == S3ModuleLayer.Facility))
            {
                if (!facility.OccupiedCells().Any(cell => HasReachableNeighbor(cell, visited, candidateDeck,
                        candidateModules, candidateWalls))) return false;
            }
            return true;
        }

        private HashSet<Vector2Int> ReachableCells(HashSet<Vector2Int> candidateDeck, HashSet<S3GridEdge> candidateWalls,
            IReadOnlyList<S3PlacedModuleRecord> candidateModules)
        {
            var blocked = new HashSet<Vector2Int>(candidateModules.Where(x => x.Layer == S3ModuleLayer.Facility)
                .SelectMany(x => x.OccupiedCells()));
            var start = new Vector2Int(2, 2);
            if (!candidateDeck.Contains(start) || blocked.Contains(start)) return new HashSet<Vector2Int>();
            var visited = new HashSet<Vector2Int> { start };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var direction in CardinalDirections)
                {
                    var next = current + direction;
                    if (!candidateDeck.Contains(next) || blocked.Contains(next) || visited.Contains(next)) continue;
                    var edge = EdgeBetween(current, next);
                    if (candidateWalls.Contains(edge)) continue;
                    visited.Add(next);
                    queue.Enqueue(next);
                }
            }
            return visited;
        }

        private static bool HasReachableNeighbor(Vector2Int cell, HashSet<Vector2Int> reachable, HashSet<Vector2Int> deck,
            IReadOnlyList<S3PlacedModuleRecord> modulesAtCandidate, HashSet<S3GridEdge> walls)
        {
            foreach (var direction in CardinalDirections)
            {
                var neighbor = cell + direction;
                if (!deck.Contains(neighbor) || !reachable.Contains(neighbor)) continue;
                if (!modulesAtCandidate.Any(x => x.Layer == S3ModuleLayer.Facility && x.OccupiedCells().Contains(neighbor)) &&
                    !walls.Contains(EdgeBetween(cell, neighbor))) return true;
            }
            return false;
        }

        private static readonly Vector2Int[] CardinalDirections =
        {
            Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left
        };

        private static S3GridEdge EdgeBetween(Vector2Int from, Vector2Int to)
        {
            if (to == from + Vector2Int.up) return new S3GridEdge(from, S3WallEdge.North);
            if (to == from + Vector2Int.right) return new S3GridEdge(from, S3WallEdge.East);
            if (to == from + Vector2Int.down) return S3GridEdge.Canonical(from, S3WallEdge.South);
            return S3GridEdge.Canonical(from, S3WallEdge.West);
        }

        private static IEnumerable<Vector2Int> Cells(Vector2Int anchor, Vector2Int footprint)
        {
            for (var x = 0; x < footprint.x; x++)
                for (var z = 0; z < footprint.y; z++)
                    yield return new Vector2Int(anchor.x + x, anchor.y + z);
        }

        private void CommitOccupancy(S3PlacedModuleRecord record)
        {
            if (record.Layer == S3ModuleLayer.Deck)
                foreach (var cell in record.OccupiedCells()) deckCells.Add(cell);
            else if (record.Layer == S3ModuleLayer.Edge)
                wallEdges.Add(record.EdgeKey());
        }

        private void RemoveOccupancy(S3PlacedModuleRecord record)
        {
            if (record.Layer == S3ModuleLayer.Deck)
                foreach (var cell in record.OccupiedCells()) deckCells.Remove(cell);
            else if (record.Layer == S3ModuleLayer.Edge)
                wallEdges.Remove(record.EdgeKey());
        }

        private void AddSeedRecord(S3ModuleKind kind, Vector2Int anchor)
        {
            modules.Add(new S3PlacedModuleRecord("S3_Core_Deck_" + nextModuleNumber++, kind, anchor, 0,
                S3WallEdge.North, S3BuildCostCatalog.DefaultCosts(kind), true, true, true));
        }
        public void ReleaseConstruction(S3PlacedModuleRecord record)
        {
            if (record == null || record.IsComplete || record.IsCore) throw new InvalidOperationException("S3_CANCEL_INVALID");
            RemoveOccupancy(record);
            modules.Remove(record);
        }

        public static S3ConstructionRuntime FromRecords(IEnumerable<S3PlacedModuleRecord> source)
        {
            var result = new S3ConstructionRuntime();
            result.modules.Clear(); result.deckCells.Clear(); result.wallEdges.Clear();
            foreach (var record in source) { result.modules.Add(record); result.CommitOccupancy(record); }
            result.nextModuleNumber = result.modules.Select(record => int.TryParse(record.Id.Replace("S3_Module_", ""), out var number) ? number : 0)
                .DefaultIfEmpty(0).Max() + 1;
            return result;
        }

        public bool ValidateLayout() => modules.Count >= 4 && IsHullAndFacilityAccessValid(deckCells, wallEdges, modules, null);

        private static S3MaterialAmount[] NormalizeCosts(IEnumerable<S3MaterialAmount> costs)
        {
            return costs.Where(x => x != null && !string.IsNullOrWhiteSpace(x.itemId) && x.quantity > 0)
                .GroupBy(x => x.itemId, StringComparer.Ordinal)
                .Select(x => new S3MaterialAmount(x.Key, x.Sum(item => item.quantity)))
                .ToArray();
        }
    }

    public static class S3GridEdgeExtensions
    {
        public static bool TouchesAny(this S3GridEdge edge, IReadOnlyList<Vector2Int> cells)
        {
            return cells.Any(edge.Touches);
        }
    }
}
