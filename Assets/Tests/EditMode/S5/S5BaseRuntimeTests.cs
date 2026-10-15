using System.Linq;
using Aqua.S1;
using Aqua.S3;
using Aqua.S5;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S5
{
    public sealed class S5BaseRuntimeTests
    {
        private static S5EconomyDatabase LoadEconomy() => JsonUtility.FromJson<S5EconomyDatabase>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S5/S5Economy.json").text);
        private static S1ConfigData LoadConfig()
        {
            var config = JsonUtility.FromJson<S1ConfigData>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json").text);
            Assert.That(S1ConfigValidator.Validate(config), Is.Empty, string.Join("\n", S1ConfigValidator.Validate(config)));
            return config;
        }
        private static S1Inventory Inventory(S1ConfigData config)
        {
            var inventory = new S1Inventory(config, 300f, 100, false, true, true);
            foreach (var id in new[] { "wood", "plastic", "fiber", "metal", "clean_water", "seed_potato", "seed_carrot", "seed_bean", "canned_food", "crop_potato" })
                Assert.That(inventory.TryAdd(id, 50, out var error), Is.True, id + ": " + error);
            return inventory;
        }
        [Test]
        public void PlotLifecycleUsesGameTimeAndAtomicInventory()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            Assert.That(runtime.BuildPlot(new Vector2Int(0, 0), inv, out var error), Is.True, error);
            Assert.That(runtime.Plant(0, "potato", inv, out error), Is.False, "Unfinished ground cannot be planted.");
            runtime.Tick(8, false);
            Assert.That(runtime.Plant(0, "potato", inv, out error), Is.True, error);
            var planted = runtime.State.plots.Single(); Assert.That(planted.readyAt, Is.EqualTo(6 * 1440 + 8).Within(.01));
            Assert.That(runtime.Harvest(0, inv, out error), Is.False);
            runtime.Tick(6 * 1440 + 8, false);
            Assert.That(runtime.Harvest(0, inv, out error), Is.True, error);
            Assert.That(inv.Count("crop_potato"), Is.GreaterThan(50));
        }
        [Test]
        public void TradingIsBoundedAndPriceDeterministic()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            var price = runtime.Price("seed_potato", true); Assert.That(runtime.Trade("seed_potato", 1, true, inv, out var error), Is.True, error);
            Assert.That(runtime.State.coins, Is.EqualTo(db.startingCoins - price));
            Assert.That(runtime.Trade("wood", 999, false, inv, out error), Is.False);
            var saved = runtime.Capture(); Assert.That(S5BaseRuntime.Validate(db, saved, saved.lastGameSeconds), Is.Null);
            saved.traderRemaining = db.dailyTraderBudget + 1;
            Assert.That(S5BaseRuntime.Validate(db, saved, saved.lastGameSeconds), Is.EqualTo("save.s5.state"));
        }
        [Test]
        public void PlotCellsReserveDeckAndSavePayloadRejectsMissingSupport()
        {
            var db = LoadEconomy(); var state = new S5BaseState { coins = db.startingCoins, marketDay = 0, traderRemaining = db.dailyTraderBudget };
            state.plots.Add(new S5PlotState { index = 0, cell = new Vector2Int(99, 99), buildReadyAt = 0 });
            Assert.That(S5BaseRuntime.Validate(db, state, 0), Is.EqualTo("save.s5.plot"));
            var construction = new S3ConstructionRuntime();
            Assert.That(S5BaseRuntimeBridge.IsSupported(construction, new Vector2Int(0, 0)), Is.True);
        }

        [Test]
        public void FullBackpackHarvestAndCookingClaimKeepStateAndItemsAtomic()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            Assert.That(runtime.BuildPlot(new Vector2Int(0, 0), inv, out var error), Is.True, error);
            runtime.Tick(8, false); Assert.That(runtime.Plant(0, "potato", inv, out error), Is.True, error);
            runtime.Tick(6 * 1440 + 8, false);
            var full = new S1Inventory(config, .2f, 4, true, true, true);
            Assert.That(full.TryAdd("crop_potato", 1, out error), Is.True, error);
            Assert.That(runtime.Harvest(0, full, out error), Is.False, "A full backpack must not consume a mature crop.");
            Assert.That(runtime.Plot(0).cropId, Is.EqualTo("potato"));
            Assert.That(full.Count("crop_potato"), Is.EqualTo(1));

            var cookRuntime = new S5BaseRuntime(db); Assert.That(cookRuntime.StartCooking("s5_roast_potato", "fire-1", inv, out error), Is.True, error);
            cookRuntime.Tick(8, true);
            var fullMeal = new S1Inventory(config, .2f, 4, true, true, true);
            Assert.That(fullMeal.TryAdd("crop_potato", 1, out error), Is.True, error);
            Assert.That(cookRuntime.ClaimCooking(fullMeal, out error), Is.False, "A full backpack must keep a completed meal queued.");
            Assert.That(cookRuntime.State.cooking, Is.Not.Null);
        }

        [Test]
        public void SaveRestoreMidGrowthAndCookingDoesNotAdvanceOffline()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            Assert.That(runtime.BuildPlot(new Vector2Int(1, 0), inv, out var error), Is.True, error);
            runtime.Tick(8, false); Assert.That(runtime.Plant(0, "carrot", inv, out error), Is.True, error);
            var snapshot = runtime.Capture(); var restored = new S5BaseRuntime(db, snapshot.lastGameSeconds, snapshot);
            Assert.That(restored.State.lastGameSeconds, Is.EqualTo(snapshot.lastGameSeconds));
            Assert.That(restored.Plot(0).cropId, Is.EqualTo("carrot"));
            restored.Tick(snapshot.lastGameSeconds + 6 * 1440, false);
            Assert.That(restored.Plot(0).cropId, Is.EqualTo("carrot"));
            Assert.That(restored.State.lastGameSeconds, Is.EqualTo(snapshot.lastGameSeconds + 6 * 1440));

            var cooking = new S5BaseRuntime(db); Assert.That(cooking.StartCooking("s5_roast_potato", "fire-1", inv, out error), Is.True, error);
            var cookingSnapshot = cooking.Capture(); var reloaded = new S5BaseRuntime(db, cookingSnapshot.lastGameSeconds, cookingSnapshot);
            Assert.That(reloaded.State.cooking.remainingSeconds, Is.EqualTo(cookingSnapshot.cooking.remainingSeconds));
            reloaded.Tick(cookingSnapshot.lastGameSeconds + 2, false);
            Assert.That(reloaded.State.cooking.remainingSeconds, Is.EqualTo(cookingSnapshot.cooking.remainingSeconds));
            reloaded.Tick(cookingSnapshot.lastGameSeconds + 4, true);
            Assert.That(reloaded.State.cooking.remainingSeconds, Is.EqualTo(cookingSnapshot.cooking.remainingSeconds - 2).Within(.01));
        }

        [Test]
        public void BlueprintGateAndMonotonicClockRejectInvalidProgress()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            Assert.That(runtime.BuildPlot(new Vector2Int(0, 1), inv, out var error), Is.True, error); runtime.Tick(8, false);
            Assert.That(runtime.Plant(0, "salt_herb", inv, out error), Is.False);
            Assert.That(inv.TryAdd("blueprint_fragment", 1, out error), Is.True, error);
            Assert.That(inv.TryAdd("seed_salt_herb", 1, out error), Is.True, error);
            Assert.That(runtime.Plant(0, "salt_herb", inv, out error), Is.True, error);
            var before = runtime.State.lastGameSeconds;
            runtime.Tick(before - 1, false); runtime.Tick(double.NaN, false); runtime.Tick(double.PositiveInfinity, false);
            Assert.That(runtime.State.lastGameSeconds, Is.EqualTo(before));
            var invalid = runtime.Capture(); invalid.cooking = new S5CookingState { recipeId = "missing", moduleId = "fire", remainingSeconds = 1 };
            Assert.That(S5BaseRuntime.Validate(db, invalid, before), Is.EqualTo("save.s5.cooking"));
        }

        [Test]
        public void CookingCancelIsTransactionalWhenRefundCannotFit()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config); var runtime = new S5BaseRuntime(db);
            Assert.That(runtime.StartCooking("s5_roast_potato", "fire-1", inv, out var error), Is.True, error);
            var tiny = new S1Inventory(config, .2f, 4, true, true, true);
            Assert.That(tiny.TryAdd("crop_potato", 1, out error), Is.True, error);
            Assert.That(runtime.CancelCooking(tiny, out error), Is.False);
            Assert.That(runtime.State.cooking, Is.Not.Null);
            Assert.That(tiny.Count("crop_potato"), Is.EqualTo(1));
        }
    }
}
