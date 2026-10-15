using System.Linq;
using Aqua.S1;
using Aqua.S3;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S3
{
    public sealed class S3GrayboxTests
    {
        [TestCase(-2f, -2f, 0, 0)]
        [TestCase(-1f, -1f, 1, 1)]
        [TestCase(1.999f, 1.999f, 3, 3)]
        public void GridBoundaryAndCellCenterMappingMatchesContract(float localX, float localZ, int expectedX, int expectedZ)
        {
            Assert.That(S3GridCoordinates.TryLocalToCell(new Vector3(localX, 0f, localZ), out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(new Vector2Int(expectedX, expectedZ)));
            Assert.That(S3GridCoordinates.CellCenterLocal(cell), Is.EqualTo(new Vector3(expectedX - 1.5f, 0.3f, expectedZ - 1.5f)));
        }

        [Test]
        public void SignedGridBoundaryAndNonQuarterTurnRulesAreEnforced()
        {
            Assert.That(S3GridCoordinates.TryLocalToCell(new Vector3(-2.001f, 0f, 0f), out var signedCell), Is.True);
            Assert.That(signedCell, Is.EqualTo(new Vector2Int(-1, 2)));
            Assert.That(S3GridCoordinates.TryLocalToCell(new Vector3(-34.001f, 0f, 0f), out _), Is.False);
            Assert.That(S3GridCoordinates.TryGetRotatedFootprint(new Vector2Int(2, 2), 4, out _), Is.False);
            Assert.That(S3GridCoordinates.TryGetFootprintCenterLocal(new Vector2Int(0, 0), new Vector2Int(2, 2), -1, out _), Is.False);
        }

        [Test]
        public void DeckCanExpandAcrossEverySideOfTheInitialHull()
        {
            var runtime = new S3ConstructionRuntime();
            var left = runtime.ValidatePlacement(S3ModuleKind.DeckPanel, new Vector2Int(-2, 0), 0,
                S3WallEdge.North, new Vector2Int(2, 2), true);
            var below = runtime.ValidatePlacement(S3ModuleKind.DeckPanel, new Vector2Int(0, -2), 0,
                S3WallEdge.North, new Vector2Int(2, 2), true);
            var right = runtime.ValidatePlacement(S3ModuleKind.DeckPanel, new Vector2Int(4, 0), 0,
                S3WallEdge.North, new Vector2Int(2, 2), true);
            var above = runtime.ValidatePlacement(S3ModuleKind.DeckPanel, new Vector2Int(0, 4), 0,
                S3WallEdge.North, new Vector2Int(2, 2), true);
            Assert.That(left.IsValid, Is.True, left.Message);
            Assert.That(below.IsValid, Is.True, below.Message);
            Assert.That(right.IsValid, Is.True, right.Message);
            Assert.That(above.IsValid, Is.True, above.Message);
        }

        [TestCase(0, 1, 2, 1, 2)]
        [TestCase(1, 1, 2, 2, 0)]
        [TestCase(2, 1, 2, 0, 0)]
        [TestCase(3, 1, 2, 0, 1)]
        public void RectangleCellRotationStaysInBounds(int quarterTurns, int sourceX, int sourceZ, int expectedX, int expectedZ)
        {
            var sourceCell = new Vector2Int(sourceX, sourceZ);
            var sourceSize = new Vector2Int(2, 3);
            Assert.That(S3GridCoordinates.TryRotateFootprintCell(sourceCell, sourceSize, quarterTurns,
                out var rotatedCell, out var rotatedSize), Is.True);
            Assert.That(rotatedCell.x, Is.InRange(0, rotatedSize.x - 1));
            Assert.That(rotatedCell.y, Is.InRange(0, rotatedSize.y - 1));
            Assert.That(rotatedCell, Is.EqualTo(new Vector2Int(expectedX, expectedZ)));
        }

        [TestCase(S3WallEdge.North, 0, S3WallEdge.North, 0f, 0.5f)]
        [TestCase(S3WallEdge.North, 1, S3WallEdge.East, 0.5f, 0f)]
        [TestCase(S3WallEdge.North, 2, S3WallEdge.South, 0f, -0.5f)]
        [TestCase(S3WallEdge.North, 3, S3WallEdge.West, -0.5f, 0f)]
        public void WallPreviewUsesRotatedCellEdge(S3WallEdge baseEdge, int quarterTurns, S3WallEdge expectedEdge,
            float expectedOffsetX, float expectedOffsetZ)
        {
            Assert.That(S3GridCoordinates.TryGetWallEdgeCenterLocal(new Vector2Int(1, 1), baseEdge, quarterTurns,
                out var center, out var rotatedEdge), Is.True);
            Assert.That(rotatedEdge, Is.EqualTo(expectedEdge));
            Assert.That(center.x, Is.EqualTo(-0.5f + expectedOffsetX).Within(0.0001f));
            Assert.That(center.z, Is.EqualTo(-0.5f + expectedOffsetZ).Within(0.0001f));
        }

        [Test]
        public void AllModulePrefabsExposeContractFootprintsCollidersAndFacilityInteractionPoints()
        {
            foreach (S3ModuleKind kind in System.Enum.GetValues(typeof(S3ModuleKind)))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(kind));
                Assert.That(prefab, Is.Not.Null, "Missing module prefab for " + kind);
                var marker = prefab.GetComponent<S3ModuleMarker>();
                Assert.That(marker, Is.Not.Null);
                Assert.That(marker.Kind, Is.EqualTo(kind));
                Assert.That(marker.IsTechnicalGraybox, Is.False,
                    "Playable S3 module prefabs must carry dedicated art: " + kind);
                var expectedSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/AquaSprites/" + ArtSpriteKey(kind) + ".png");
                Assert.That(prefab.GetComponentsInChildren<SpriteRenderer>(true)
                    .Any(renderer => renderer.sprite == expectedSprite), Is.True,
                    "Missing dedicated art on S3 prefab " + kind);
                Assert.That(prefab.GetComponentsInChildren<MeshRenderer>(true)
                    .SelectMany(renderer => renderer.sharedMaterials)
                    .Any(material => material != null && material.name.IndexOf("GRAYBOX", System.StringComparison.OrdinalIgnoreCase) >= 0), Is.False);
                var collider = prefab.GetComponent<BoxCollider>();
                Assert.That(collider, Is.Not.Null);
                var footprint = marker.Specification.Footprint;
                Assert.That(collider.size.x, Is.LessThanOrEqualTo(footprint.x + 0.0001f));
                Assert.That(collider.size.z, Is.LessThanOrEqualTo(footprint.y + 0.0001f));
                if (marker.Specification.Layer == S3ModuleLayer.Facility)
                    Assert.That(marker.InteractionPoint, Is.Not.Null, "Missing interaction point for " + kind);
            }
        }

        [Test]
        public void PreviewSnapsToGridAndDisablesClonedCollision()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/S3/S3_Storage_1x1.prefab");
            var source = prefab.GetComponent<S3ModuleMarker>();
            var raft = new GameObject("TestRaftRoot").transform;
            var previewObject = new GameObject("TestPreview");
            var preview = previewObject.AddComponent<S3PlacementPreview>();
            try
            {
                raft.position = new Vector3(-4f, 0f, 2f);
                Assert.That(preview.Show(source, raft, new Vector2Int(1, 2), 0, true), Is.True);
                Assert.That(preview.IsVisible, Is.True);
                Assert.That(preview.IsLegal, Is.True);
                Assert.That(previewObject.transform.position, Is.EqualTo(new Vector3(-4.5f, 0.3f, 2.5f)));
                var previewColliders = previewObject.GetComponentsInChildren<Collider>();
                Assert.That(previewColliders, Is.Not.Empty);
                foreach (var collider in previewColliders)
                    Assert.That(collider.enabled, Is.False);
                preview.SetLegality(false);
                Assert.That(preview.IsLegal, Is.False);
                preview.Hide();
                Assert.That(preview.IsVisible, Is.False);
            }
            finally
            {
                preview.Hide();
                Object.DestroyImmediate(previewObject);
                Object.DestroyImmediate(raft.gameObject);
            }
        }

        [Test]
        public void DeckPlacementRequiresFullSharedEdgeAndCommitsMaterialsAtomically()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Add(inventory, "wood", 20);
            Add(inventory, "plastic", 20);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.DeckPanel).ToArray();
            var initialModuleCount = runtime.Modules.Count;
            var initialWood = inventory.Count("wood");
            var initialPlastic = inventory.Count("plastic");

            var disconnected = runtime.ValidatePlacement(S3ModuleKind.DeckPanel, new Vector2Int(4, 4), 0,
                S3WallEdge.North, new Vector2Int(2, 2), false);
            Assert.That(disconnected.IsValid, Is.False);
            Assert.That(disconnected.Code, Is.EqualTo("S3_DECK_NOT_CONNECTED"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(initialWood));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(initialPlastic));

            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.DeckPanel, new Vector2Int(0, 4), 0,
                S3WallEdge.North, new Vector2Int(2, 2), false, costs, inventory, out _, out var committed), Is.True,
                committed.Message);
            Assert.That(inventory.Count("wood"), Is.EqualTo(initialWood - 6));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(initialPlastic - 2));
            Assert.That(runtime.Modules.Count, Is.EqualTo(initialModuleCount + 1));

            var beforeFailedWood = inventory.Count("wood");
            var beforeFailedPlastic = inventory.Count("plastic");
            var beforeFailedModules = runtime.Modules.Count;
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.DeckPanel, new Vector2Int(0, 4), 0,
                S3WallEdge.North, new Vector2Int(2, 2), false, costs, inventory, out _, out var rejected), Is.False);
            Assert.That(rejected.Code, Is.EqualTo("S3_DECK_OVERLAP"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(beforeFailedWood));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(beforeFailedPlastic));
            Assert.That(runtime.Modules.Count, Is.EqualTo(beforeFailedModules));
        }

        [Test]
        public void WallPlacementRejectsDuplicateAndSealedRoutes()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Add(inventory, "wood", 10);
            Add(inventory, "metal", 10);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.WallSegment).ToArray();

            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.WallSegment, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory, out var wall, out var committed), Is.True,
                committed.Message);
            var duplicate = runtime.ValidatePlacement(S3ModuleKind.WallSegment, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true);
            Assert.That(duplicate.Code, Is.EqualTo("S3_WALL_OCCUPIED"));

            var sealing = runtime.ValidatePlacement(S3ModuleKind.WallSegment, new Vector2Int(0, 0), 0,
                S3WallEdge.East, new Vector2Int(3, 3), true);
            Assert.That(sealing.IsValid, Is.False);
            Assert.That(sealing.Code, Is.EqualTo("S3_PATH_BLOCKED"));
            Assert.That(runtime.FindById(wall.Id), Is.Not.Null);
        }

        [Test]
        public void FacilityRequiresSupportedFreeCellAndCannotContainPlayer()
        {
            var runtime = new S3ConstructionRuntime();
            var unsupported = runtime.ValidatePlacement(S3ModuleKind.Storage, new Vector2Int(4, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true);
            Assert.That(unsupported.Code, Is.EqualTo("S3_NO_DECK_SUPPORT"));

            var occupiedByPlayer = runtime.ValidatePlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(0, 0), true);
            Assert.That(occupiedByPlayer.Code, Is.EqualTo("S3_PLAYER_BLOCKED"));

            var valid = runtime.ValidatePlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true);
            Assert.That(valid.IsValid, Is.True, valid.Message);
        }

        [Test]
        public void RemovalRefundsFloorEightyPercent()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Add(inventory, "wood", 6);
            Add(inventory, "plastic", 4);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage).ToArray();
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory, out var storage, out var committed), Is.True,
                committed.Message);

            Assert.That(runtime.TryRemove(storage, new Vector2Int(3, 3), true, inventory, out var removed), Is.True,
                removed.Message);
            Assert.That(inventory.Count("wood"), Is.EqualTo(4));
            Assert.That(inventory.Count("plastic"), Is.EqualTo(3));
            Assert.That(runtime.FindById(storage.Id), Is.Null);
        }

        [Test]
        public void RemovalCapacityFailureLeavesLayoutAndInventoryUnchanged()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory(20f);
            Add(inventory, "wood", 6);
            Add(inventory, "plastic", 4);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage).ToArray();
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory, out var storage, out var committed), Is.True,
                committed.Message);
            Add(inventory, "metal", 20);

            var beforeEntries = inventory.ToEntries().Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToArray();
            var beforeModuleCount = runtime.Modules.Count;
            Assert.That(runtime.TryRemove(storage, new Vector2Int(3, 3), true, inventory, out var rejected), Is.False);
            Assert.That(rejected.Code, Is.EqualTo("S3_REFUND_CAPACITY"));
            Assert.That(runtime.FindById(storage.Id), Is.SameAs(storage));
            Assert.That(runtime.Modules.Count, Is.EqualTo(beforeModuleCount));
            Assert.That(inventory.ToEntries().Select(x => x.itemId + ":" + x.quantity),
                Is.EqualTo(beforeEntries.Select(x => x.itemId + ":" + x.quantity)));
        }

        [Test]
        public void MovingFacilityCommitsNewCellAndRejectsInvalidTargetWithoutChangingIt()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Add(inventory, "wood", 6);
            Add(inventory, "plastic", 4);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.Storage).ToArray();
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.Storage, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory, out var storage, out var committed), Is.True,
                committed.Message);

            Assert.That(runtime.TryMove(storage, new Vector2Int(1, 0), 1, S3WallEdge.North,
                new Vector2Int(3, 3), true, out var moved), Is.True, moved.Message);
            Assert.That(storage.AnchorCell, Is.EqualTo(new Vector2Int(1, 0)));
            Assert.That(storage.RotationQuarterTurns, Is.EqualTo(1));
            Assert.That(runtime.FindFacilityAtCell(new Vector2Int(1, 0)), Is.SameAs(storage));
            Assert.That(runtime.FindFacilityAtCell(new Vector2Int(0, 0)), Is.Null);

            Assert.That(runtime.TryMove(storage, new Vector2Int(4, 0), 1, S3WallEdge.North,
                new Vector2Int(3, 3), true, out var rejected), Is.False);
            Assert.That(rejected.Code, Is.EqualTo("S3_NO_DECK_SUPPORT"));
            Assert.That(storage.AnchorCell, Is.EqualTo(new Vector2Int(1, 0)));
            Assert.That(storage.RotationQuarterTurns, Is.EqualTo(1));
            Assert.That(runtime.FindFacilityAtCell(new Vector2Int(1, 0)), Is.SameAs(storage));
        }

        [Test]
        public void MovingWallStoresTheFinalRotatedEdgeOnce()
        {
            var runtime = new S3ConstructionRuntime();
            var inventory = CreateInventory();
            Add(inventory, "wood", 3);
            Add(inventory, "metal", 1);
            var costs = S3BuildCostCatalog.DefaultCosts(S3ModuleKind.WallSegment).ToArray();
            Assert.That(runtime.TryCommitPlacement(S3ModuleKind.WallSegment, new Vector2Int(0, 0), 0,
                S3WallEdge.North, new Vector2Int(3, 3), true, costs, inventory, out var wall, out var committed), Is.True,
                committed.Message);

            Assert.That(runtime.TryMove(wall, new Vector2Int(0, 0), 1, S3WallEdge.East,
                new Vector2Int(3, 3), true, out var moved), Is.True, moved.Message);
            Assert.That(wall.RotationQuarterTurns, Is.EqualTo(1));
            Assert.That(wall.WallEdge, Is.EqualTo(S3WallEdge.East));
            Assert.That(runtime.FindWallAtEdge(new Vector2Int(0, 0), S3WallEdge.North), Is.Null);
            Assert.That(runtime.FindWallAtEdge(new Vector2Int(0, 0), S3WallEdge.East), Is.SameAs(wall));
        }

        private static S1Inventory CreateInventory(float capacity = 100f)
        {
            var config = new S1ConfigData
            {
                inventoryCapacity = capacity,
                items = new[]
                {
                    Item("wood"), Item("plastic"), Item("metal")
                }
            };
            return new S1Inventory(config, capacity);
        }

        private static S1ItemDefinition Item(string id)
        {
            return new S1ItemDefinition { id = id, weight = 1f, maxStack = 999, source = "test", purpose = "test" };
        }

        private static void Add(S1Inventory inventory, string id, int quantity)
        {
            Assert.That(inventory.TryAdd(id, quantity, out var error), Is.True, error);
        }

        private static string PrefabName(S3ModuleKind kind)
        {
            switch (kind)
            {
                case S3ModuleKind.DeckPanel: return "DeckPanel_2x2";
                case S3ModuleKind.WallSegment: return "WallSegment_1m";
                case S3ModuleKind.Storage: return "Storage_1x1";
                case S3ModuleKind.Purifier: return "Purifier_1x1";
                case S3ModuleKind.Campfire: return "Campfire_1x1";
                case S3ModuleKind.Workbench: return "Workbench_1x1";
                case S3ModuleKind.Lighting: return "Lighting_1x1";
                case S3ModuleKind.RepairPoint: return "RepairPoint_1x1";
                default: return kind.ToString();
            }
        }

        private static string PrefabPath(S3ModuleKind kind)
        {
            return "Assets/Prefabs/S3/S3_" + PrefabName(kind) + ".prefab";
        }

        private static string ArtSpriteKey(S3ModuleKind kind) => kind switch
        {
            S3ModuleKind.DeckPanel => "build_deck_complete",
            S3ModuleKind.WallSegment => "build_wall_complete",
            S3ModuleKind.Storage => "facility_storage_basic_idle",
            S3ModuleKind.Purifier => "facility_purifier_basic_idle",
            S3ModuleKind.Campfire => "campfire_cooking_idle",
            S3ModuleKind.Workbench => "facility_workbench_basic_idle",
            S3ModuleKind.Lighting => "lighting_lamp_world",
            S3ModuleKind.RepairPoint => "repair_station",
            _ => throw new System.ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
    }
}
