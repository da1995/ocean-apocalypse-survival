using System.Linq;
using Aqua.S1;
using Aqua.S5;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S5
{
    public sealed class S5LuckyVipTests
    {
        private static S5EconomyDatabase LoadEconomy() => JsonUtility.FromJson<S5EconomyDatabase>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S5/S5Economy.json").text);
        private static S1ConfigData LoadConfig()
        {
            var config = JsonUtility.FromJson<S1ConfigData>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json").text);
            Assert.That(S1ConfigValidator.Validate(config), Is.Empty, string.Join("\n", S1ConfigValidator.Validate(config)));
            return config;
        }
        private static S1Inventory Inventory(S1ConfigData config) => new S1Inventory(config, 2000f, 200, false, true, true);

        [Test]
        public void BaselineLuckyAndVipConfigValidate()
        {
            Assert.That(S5EconomyValidator.Validate(LoadEconomy()), Is.Empty);
        }

        [Test]
        public void FaucetMissingJackpotAndNoVipAreRejected()
        {
            var faucet = LoadEconomy(); faucet.lucky.cost = 1;
            Assert.That(S5EconomyValidator.Validate(faucet), Has.Some.EqualTo("s5.lucky.faucet"));
            var noJackpot = LoadEconomy();
            foreach (var r in noJackpot.lucky.rewards.Where(r => r.tier == "jackpot")) r.tier = "rare";
            Assert.That(S5EconomyValidator.Validate(noJackpot), Has.Some.EqualTo("s5.lucky.jackpot.missing"));
            var noVip = LoadEconomy(); noVip.vipTiers = new S5VipTier[0];
            Assert.That(S5EconomyValidator.Validate(noVip), Has.Some.EqualTo("s5.vip.count"));
        }

        [TestCase(1)] [TestCase(99)] [TestCase(5001)] [TestCase(123456)]
        public void TenThousandDrawsDrainCoinsRespectPityAndStayInTable(int seed)
        {
            var db = LoadEconomy();
            var sim = S5LuckySimulator.Run(db.lucky, 10000, seed);
            Assert.That(sim.passed, Is.True, string.Join(",", sim.failures));
            Assert.That(sim.NetSink, Is.True, "coins must drain");
            Assert.That(sim.AveragePayout, Is.LessThan(db.lucky.cost));
            Assert.That(sim.jackpots, Is.GreaterThan(0));
            Assert.That(sim.maxGapBetweenJackpots, Is.LessThanOrEqualTo(db.lucky.pityThreshold));
            Assert.That(sim.maxPityObserved, Is.LessThan(db.lucky.pityThreshold));
            Assert.That(sim.consecutiveDuplicateJackpots, Is.EqualTo(0));
            Assert.That(sim.allRewardsInTable, Is.True);
        }

        [Test]
        public void DrawIsDeterministicPityForcesJackpotAndDuplicatesAreAvoided()
        {
            var db = LoadEconomy();
            var a = S5Lucky.Resolve(db.lucky, 5001, 42, 0, "", out _);
            var b = S5Lucky.Resolve(db.lucky, 5001, 42, 0, "", out _);
            Assert.That(a.id, Is.EqualTo(b.id), "same ordinal must resolve to the same reward (no reroll)");
            // Pity: one draw short of the threshold always forces a jackpot regardless of the roll.
            for (var ordinal = 0; ordinal < 200; ordinal++)
            {
                var forced = S5Lucky.Resolve(db.lucky, ordinal, ordinal, db.lucky.pityThreshold - 1, "", out var jackpot);
                Assert.That(jackpot, Is.True);
                Assert.That(forced.tier, Is.EqualTo("jackpot"));
            }
            // Duplicate protection: a forced jackpot never repeats the previous jackpot while alternatives exist.
            for (var seed = 0; seed < 500; seed++)
            {
                var reward = S5Lucky.Resolve(db.lucky, seed, 0, db.lucky.pityThreshold - 1, "lucky_alloy", out _);
                Assert.That(reward.id, Is.Not.EqualTo("lucky_alloy"));
            }
        }

        [Test]
        public void DrawBurnsCoinsGrantsItemsAndEnforcesDailyCap()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config);
            var runtime = new S5BaseRuntime(db); runtime.State.coins = 5000;
            var granted = 0;
            for (var i = 0; i < db.lucky.dailyDraws; i++)
            {
                Assert.That(runtime.DrawLucky(inv, out var error, out var reward, out _), Is.True, error);
                granted += reward.quantity;
            }
            Assert.That(runtime.State.coins, Is.EqualTo(5000 - db.lucky.cost * db.lucky.dailyDraws));
            Assert.That(runtime.LuckyDrawsRemaining, Is.EqualTo(0));
            Assert.That(runtime.DrawLucky(inv, out var capped, out _, out _), Is.False, "daily cap must stop further draws");
            Assert.That(capped, Is.Not.Null);
            Assert.That(granted, Is.GreaterThan(0));
            // Draws reset on the next game-day.
            runtime.Tick(1440, false);
            Assert.That(runtime.LuckyDrawsRemaining, Is.EqualTo(db.lucky.dailyDraws));
            // A draw cannot proceed without coins for the cost.
            var poor = new S5BaseRuntime(db); poor.State.coins = db.lucky.cost - 1;
            Assert.That(poor.DrawLucky(inv, out _, out _, out _), Is.False);
        }

        [Test]
        public void DrawContinuesAtSameOrdinalAfterSaveRestore()
        {
            var db = LoadEconomy(); var config = LoadConfig(); var inv = Inventory(config);
            var runtime = new S5BaseRuntime(db); runtime.State.coins = 5000;
            Assert.That(runtime.DrawLucky(inv, out var error, out _, out _), Is.True, error);
            var snapshot = runtime.Capture();
            var predicted = S5Lucky.Resolve(db.lucky, snapshot.priceSeed, snapshot.luckyTotalDraws, snapshot.luckyPity, snapshot.lastJackpotId, out _);
            var restored = new S5BaseRuntime(db, snapshot.lastGameSeconds, snapshot); restored.State.coins = 5000;
            Assert.That(restored.DrawLucky(inv, out error, out var reward, out _), Is.True, error);
            Assert.That(reward.id, Is.EqualTo(predicted.id), "a reload must not reroll the next draw");
            Assert.That(S5BaseRuntime.Validate(db, restored.Capture(), restored.State.lastGameSeconds), Is.Null);
        }

        [Test]
        public void VipPurchaseIsConvenienceOnlyExpiresAndRenews()
        {
            var db = LoadEconomy();
            var runtime = new S5BaseRuntime(db); runtime.State.coins = 5000;
            Assert.That(runtime.VipActive, Is.False);
            Assert.That(runtime.EffectiveDailyDraws, Is.EqualTo(db.lucky.dailyDraws));
            Assert.That(runtime.PurchaseVip("ghost", out _), Is.False, "unknown tier is rejected");
            Assert.That(runtime.PurchaseVip("deckhand", out var error), Is.True, error);
            var tier = db.vipTiers.Single(t => t.id == "deckhand");
            Assert.That(runtime.State.coins, Is.EqualTo(5000 - tier.cost));
            Assert.That(runtime.VipActive, Is.True);
            Assert.That(runtime.EffectiveDailyDraws, Is.EqualTo(db.lucky.dailyDraws + tier.bonusDailyDraws));
            Assert.That(runtime.LuckyCost, Is.LessThan(db.lucky.cost), "VIP discount lowers draw cost");
            Assert.That(runtime.VipDaysRemaining, Is.EqualTo(tier.durationDays));
            // Renewing the same tier while active stacks the duration rather than restarting it.
            runtime.PurchaseVip("deckhand", out error);
            Assert.That(runtime.State.vipExpiresDay, Is.EqualTo(tier.durationDays * 2 - 1), error);
            // Lapses once the game-time passes the entitlement window.
            runtime.Tick((runtime.State.vipExpiresDay + 1) * S5BaseRuntime.GameDaySeconds, false);
            Assert.That(runtime.VipActive, Is.False);
            Assert.That(runtime.State.vipTierId, Is.Empty);
        }

        [Test]
        public void TamperedLuckyAndVipStateFailSaveValidation()
        {
            var db = LoadEconomy();
            var runtime = new S5BaseRuntime(db);
            Assert.That(S5BaseRuntime.Validate(db, runtime.Capture(), runtime.State.lastGameSeconds), Is.Null);

            var overdraw = runtime.Capture(); overdraw.luckyDrawsToday = db.lucky.dailyDraws + 1;
            Assert.That(S5BaseRuntime.Validate(db, overdraw, overdraw.lastGameSeconds), Is.EqualTo("save.s5.lucky"));

            var overpity = runtime.Capture(); overpity.luckyPity = db.lucky.pityThreshold;
            Assert.That(S5BaseRuntime.Validate(db, overpity, overpity.lastGameSeconds), Is.EqualTo("save.s5.lucky"));

            var fakeJackpot = runtime.Capture(); fakeJackpot.lastJackpotId = "lucky_wood";
            Assert.That(S5BaseRuntime.Validate(db, fakeJackpot, fakeJackpot.lastGameSeconds), Is.EqualTo("save.s5.lucky"));

            var ghostVip = runtime.Capture(); ghostVip.vipTierId = "ghost"; ghostVip.vipExpiresDay = 5;
            Assert.That(S5BaseRuntime.Validate(db, ghostVip, ghostVip.lastGameSeconds), Is.EqualTo("save.s5.vip"));
        }
    }
}
