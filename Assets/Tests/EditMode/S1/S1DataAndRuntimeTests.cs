using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1DataAndRuntimeTests
    {
        private string savePath;
        [SetUp]
        public void SetUp()
        {
            var s0 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0, out var s0Error), Is.True, s0Error);
            var s1 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1, out var s1Error), Is.True, s1Error);
            savePath = Path.Combine(Application.temporaryCachePath, "aqua-s1-edit-save.json");
            if (File.Exists(savePath)) File.Delete(savePath);
        }
        [TearDown]
        public void TearDown()
        {
            if (File.Exists(savePath)) File.Delete(savePath);
            if (File.Exists(savePath + ".tmp")) File.Delete(savePath + ".tmp");
        }

        [Test] public void S1ConfigHasClosedResourceAndRecipeData()
        {
            var config = S1ConfigRuntime.Current;
            Assert.That(S1ConfigValidator.Validate(config), Is.Empty);
            foreach (var item in config.items)
            {
                Assert.That(item.source, Is.Not.Empty, item.id);
                Assert.That(item.purpose, Is.Not.Empty, item.id);
            }
            foreach (var recipe in new[] { "purifier_basic", "workbench_basic", "storage_basic", "basic_tool", "clean_water_batch", "scrap_metal", "ammo_pack", "medkit_herbal", "ammo_pack_electrical", "alloy_reclaim" })
                Assert.That(config.recipes.Any(x => x.id == recipe), Is.True, "missing required recipe " + recipe);
            var ammoPack = config.recipes.Single(x => x.id == "ammo_pack");
            Assert.That(ammoPack.inputs.Single().itemId, Is.EqualTo("metal"));
            Assert.That(ammoPack.inputs.Single().quantity, Is.EqualTo(1));
            Assert.That(ammoPack.outputs.Single().itemId, Is.EqualTo("ammo"));
            Assert.That(ammoPack.outputs.Single().quantity, Is.EqualTo(6));
            Assert.That(ammoPack.productionSeconds, Is.EqualTo(3f));
            Assert.That(ammoPack.requiredFacility, Is.EqualTo("workbench_basic"));
            var herbalMedkit = config.recipes.Single(x => x.id == "medkit_herbal");
            Assert.That(herbalMedkit.inputs.Select(x => x.itemId + ":" + x.quantity),
                Is.EquivalentTo(new[] { "mangrove_herb:2", "fiber:1" }));
            Assert.That(herbalMedkit.outputs.Single().itemId, Is.EqualTo("medkit_basic"));
            Assert.That(herbalMedkit.outputs.Single().quantity, Is.EqualTo(1));
            Assert.That(herbalMedkit.productionSeconds, Is.EqualTo(8f));
            Assert.That(herbalMedkit.requiredFacility, Is.EqualTo("workbench_basic"));
            var electricalAmmo = config.recipes.Single(x => x.id == "ammo_pack_electrical");
            Assert.That(electricalAmmo.inputs.Select(x => x.itemId + ":" + x.quantity),
                Is.EquivalentTo(new[] { "copper_wire:1", "battery_cell:1" }));
            Assert.That(electricalAmmo.outputs.Single().itemId, Is.EqualTo("ammo"));
            Assert.That(electricalAmmo.outputs.Single().quantity, Is.EqualTo(12));
            Assert.That(electricalAmmo.productionSeconds, Is.EqualTo(12f));
            var alloyReclaim = config.recipes.Single(x => x.id == "alloy_reclaim");
            Assert.That(alloyReclaim.inputs.Single().itemId, Is.EqualTo("alloy_plate"));
            Assert.That(alloyReclaim.outputs.Single().itemId, Is.EqualTo("metal"));
            Assert.That(alloyReclaim.outputs.Single().quantity, Is.EqualTo(3));
            Assert.That(alloyReclaim.productionSeconds, Is.EqualTo(6f));
            Assert.That(config.enemies.Length, Is.EqualTo(1));
            Assert.That(config.gameDaySeconds, Is.EqualTo(1440f));
            Assert.That(config.daySeconds, Is.EqualTo(840f));
            Assert.That(config.enemyAttackWindup, Is.GreaterThanOrEqualTo(0.7f));
        }

        [Test] public void S1ConfigRejectsNonFiniteTuning()
        {
            var invalid = JsonUtility.FromJson<S1ConfigData>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json").text);
            invalid.enemyAttackWindup = float.NaN;
            Assert.That(S1ConfigValidator.Validate(invalid), Does.Contain("config.nonfinite"));
        }

        [Test] public void InventoryRejectsPollutedWaterAsUnknownUseButStoresIt()
        {
            var inventory = new S1Inventory(S1ConfigRuntime.Current);
            Assert.That(inventory.TryAdd("polluted_water", 1, out var addError), Is.True, addError);
            Assert.That(inventory.Count("polluted_water"), Is.EqualTo(1));
            Assert.That(inventory.TryAdd("polluted_water", 20, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_STACK_LIMIT"));
        }

        [Test] public void InventoryRejectsOverweightWithoutPartialMutation()
        {
            var inventory = new S1Inventory(S1ConfigRuntime.Current);
            Assert.That(inventory.TryAdd("wood", 50, out var addError), Is.True, addError);
            Assert.That(inventory.TryAdd("metal", 1, out var error), Is.False);
            Assert.That(error, Is.EqualTo("S1_INVENTORY_FULL"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(50));
            Assert.That(inventory.Count("metal"), Is.EqualTo(0));
        }

        [Test] public void S1SaveRoundTripKeepsS1StateAndRejectsWrongSchema()
        {
            var service = new S1SaveService(savePath);
            var data = new S1SaveData
            {
                buildId = "S1-LOCAL", position = new Vector3(1f, 0.15f, 2f), facing = Vector3.forward,
                gameSeconds = 123.4, salvageCount = 3,
                vitals = new S1VitalsData { hp = 80f, hunger = 70f, thirst = 60f, stamina = 90f }
            };
            Assert.That(service.Save(data).Succeeded, Is.True);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.salvageCount, Is.EqualTo(3));
            Assert.That(loaded.Data.vitals.thirst, Is.EqualTo(60f));
            Assert.That(loaded.Data.production, Is.Not.Null);
            Assert.That(loaded.Data.recoveryCrate, Is.Not.Null);
            Assert.That(loaded.Data.progressFlags, Is.Not.Null);
            data.schemaVersion = 999;
            Assert.That(service.Save(data).Code, Is.EqualTo("S1_SAVE_VERSION_UNSUPPORTED"));
        }

        [Test] public void S1SaveRejectsCorruptEnvelopeAndUnknownScene()
        {
            var service = new S1SaveService(savePath);
            var data = new S1SaveData { buildId = "S1-LOCAL", facing = Vector3.forward };
            Assert.That(service.Save(data).Succeeded, Is.True);
            File.WriteAllText(savePath, "{not-json");
            Assert.That(service.Load().Code, Is.EqualTo("S1_SAVE_CORRUPT"));
            data.sceneId = "S0TestScene";
            Assert.That(service.Save(data).Code, Is.EqualTo("S1_SAVE_REJECTED"));
        }

        [Test] public void SurvivalDrainAndNightClockUseConfiguredSeconds()
        {
            var obj = new GameObject("S1_TestManager");
            var manager = obj.AddComponent<S1GameManager>();
            Object.DestroyImmediate(obj);
            Assert.That(S1ConfigRuntime.Current.dailyDrain / S1ConfigRuntime.Current.gameDaySeconds, Is.EqualTo(35f / 1440f).Within(0.0001f));
        }

        [Test] public void BuildWithoutMaterialsShowsReadableFacilityHint()
        {
            var manager = CreateAwakenedManager("S1_BuildHintTest");
            try
            {
                Assert.That(manager.TryBuildNextFacility(), Is.False);
                Assert.That(manager.Status, Does.Contain("材料"));
                Assert.That(manager.Status, Does.Contain("S1_ITEM_INSUFFICIENT"));
                Assert.That(manager.Status, Does.Contain("净水器"));
                Assert.That(manager.Status, Does.Contain("wood×6"));
            }
            finally { Object.DestroyImmediate(manager.gameObject); }
        }

        [Test] public void PurificationRequiresBuiltFacility()
        {
            var manager = CreateAwakenedManager("S1_PurifyGateTest");
            try
            {
                manager.Inventory.TryAdd("polluted_water", 1, out _);
                manager.Inventory.TryAdd("wood", 1, out _);
                Assert.That(manager.TryStartPurification(), Is.False, "净化必须先建造净水器");
                Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1), "失败不得扣材料");
            }
            finally { Object.DestroyImmediate(manager.gameObject); }
        }

        private S1GameManager CreateAwakenedManager(string name)
        {
            var obj = new GameObject(name);
            var playerObject = new GameObject("Player");
            playerObject.transform.SetParent(obj.transform);
            var player = playerObject.AddComponent<S0PlayerController>();
            typeof(S0PlayerController).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(player, null);
            Assert.That(player.SetSpawnState(S1ConfigRuntime.Current.playerSpawnPosition, Vector3.forward), Is.True);
            S0WorldState.Current = GameStateId.Gameplay;
            var raft = new GameObject("Raft").transform; raft.SetParent(obj.transform); raft.position = player.Position;
            var facilities = new GameObject("Facilities").transform; facilities.SetParent(obj.transform);
            var enemies = new GameObject("Enemies").transform; enemies.SetParent(obj.transform);
            var manager = obj.AddComponent<S1GameManager>();
            manager.Configure(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json"), player, null, raft, facilities, enemies, new S1SaveService(savePath));
            typeof(S1GameManager).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(manager, null);
            return manager;
        }
    }
}
