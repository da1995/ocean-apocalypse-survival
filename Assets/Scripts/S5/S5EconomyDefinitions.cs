using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;

namespace Aqua.S5
{
    [Serializable] public sealed class S5EconomyDatabase
    {
        public int version = 1;
        public string buildId;
        public int plotLimit = 4, startingCoins = 30, dailyTraderBudget = 40, dailyPurchaseLimit = 12;
        public int maxCoins = 100000, simulationStockLimit = 200;
        public float priceMin = .75f, priceMax = 1.35f, sellRate = .55f, buyRate = 1.25f;
        public S1Amount[] plotInputs = Array.Empty<S1Amount>();
        public S5CropDefinition[] crops = Array.Empty<S5CropDefinition>();
        public S5TradeDefinition[] trades = Array.Empty<S5TradeDefinition>();
        public S5RecipeDefinition[] recipes = Array.Empty<S5RecipeDefinition>();
        public S5EconomyProfile[] profiles = Array.Empty<S5EconomyProfile>();
        public S5LuckyConfig lucky;
        public S5VipTier[] vipTiers = Array.Empty<S5VipTier>();
    }
    [Serializable] public sealed class S5CropDefinition
    {
        public string id, displayName, seedItemId, harvestItemId, seedSource, recipeUse, requiredItemId;
        public float growthDays, weedChance, pestChance;
        public int waterRequired, basicYield, tendedYield, seedRetentionYield;
        public float quality = 1;
    }
    [Serializable] public sealed class S5TradeDefinition
    {
        public string itemId;
        public int basePrice, dailyStock;
        public bool canBuy, canSell;
    }
    [Serializable] public sealed class S5RecipeDefinition
    {
        public string id, displayName, outputId, facilityId;
        public S1Amount[] inputs = Array.Empty<S1Amount>();
        public float seconds, hungerRestore, thirstRestore;
    }
    [Serializable] public sealed class S5EconomyProfile
    {
        public string id;
        public int dailySalvageCycles;
        public float careChance, deathChance, recoveryChance;
        public bool hoards;
    }
    /// <summary>Virtual-coin sink: a daily salvage draw with a weighted table, pity, and duplicate protection.</summary>
    [Serializable] public sealed class S5LuckyConfig
    {
        public int cost = 12;            // coins burned per draw — this is the sink
        public int dailyDraws = 10;      // base draws allowed per game-day
        public int pityThreshold = 20;   // forced jackpot after this many consecutive non-jackpot draws
        public S5LuckyReward[] rewards = Array.Empty<S5LuckyReward>();
    }
    [Serializable] public sealed class S5LuckyReward
    {
        public string id, itemId, tier; // tier: "common" | "rare" | "jackpot"
        public int quantity = 1;
        public int weight = 1;          // relative draw weight within its usage
        public int coinValue;           // coin-equivalent payout, used only for sink validation
    }
    /// <summary>In-coin convenience entitlement. Benefits are economic only — never combat power.</summary>
    [Serializable] public sealed class S5VipTier
    {
        public string id, displayName, cosmeticId;
        public int cost;                 // coins to purchase (coin sink)
        public int durationDays;         // game-days of entitlement
        public int bonusDailyDraws;      // extra lucky draws per day (convenience)
        public int luckyDiscountPercent; // percent off the lucky draw cost (convenience), 0..90
    }
    public static class S5EconomyValidator
    {
        public static IReadOnlyList<string> Validate(S5EconomyDatabase db)
        {
            var errors = new List<string>();
            if (db == null) return new[] { "s5.database.missing" };
            if (db.version != 1 || string.IsNullOrWhiteSpace(db.buildId)) errors.Add("s5.identity");
            if (db.plotLimit != 4 || db.startingCoins < 0 || db.dailyTraderBudget <= 0 || db.dailyPurchaseLimit <= 0 || db.maxCoins < db.startingCoins ||
                db.simulationStockLimit < 100 || !Positive(db.priceMin) || !Positive(db.priceMax) || db.priceMax < db.priceMin ||
                !Positive(db.sellRate) || !Positive(db.buyRate) || db.priceMax * db.sellRate >= db.priceMin * db.buyRate)
                errors.Add("s5.economy.rangeOrArbitrage");
            if (!Amounts(db.plotInputs)) errors.Add("s5.plot.cost");
            var crops = db.crops ?? Array.Empty<S5CropDefinition>();
            if (crops.Length != 4 || crops.Where(x => x != null).Select(x => x.id).Distinct().Count() != 4) errors.Add("s5.crop.count");
            foreach (var c in crops)
                if (c == null || string.IsNullOrWhiteSpace(c.id) || string.IsNullOrWhiteSpace(c.displayName) || string.IsNullOrWhiteSpace(c.seedItemId) ||
                    string.IsNullOrWhiteSpace(c.harvestItemId) || !Positive(c.growthDays) || c.waterRequired <= 0 || c.basicYield < 1 ||
                    c.tendedYield < c.basicYield || c.seedRetentionYield < 0 || c.seedRetentionYield > 1 ||
                    !Probability(c.weedChance) || !Probability(c.pestChance) || !Positive(c.quality)) errors.Add("s5.crop.invalid");
            var trades = db.trades ?? Array.Empty<S5TradeDefinition>();
            if (trades.Where(x => x != null).Select(x => x.itemId).Distinct().Count() != trades.Length) errors.Add("s5.trade.duplicate");
            foreach (var t in trades)
                if (t == null || string.IsNullOrWhiteSpace(t.itemId) || t.basePrice <= 0 || t.dailyStock <= 0 || (!t.canBuy && !t.canSell))
                    errors.Add("s5.trade.invalid");
            foreach (var c in crops.Where(x => x != null))
                if (!trades.Any(x => x != null && x.itemId == c.seedItemId && x.canBuy)) errors.Add("s5.seed.source:" + c.id);
            if (db.recipes == null || db.recipes.Length < 3 || db.recipes.Length > 5) errors.Add("s5.recipe.count");
            foreach (var r in db.recipes ?? Array.Empty<S5RecipeDefinition>())
                if (r == null || string.IsNullOrWhiteSpace(r.id) || string.IsNullOrWhiteSpace(r.outputId) || !Amounts(r.inputs) ||
                    !Positive(r.seconds) || !Positive(r.hungerRestore) || !Finite(r.thirstRestore)) errors.Add("s5.recipe.invalid");
            var profiles = db.profiles ?? Array.Empty<S5EconomyProfile>();
            if (profiles.Length != 4 || profiles.Where(x => x != null).Select(x => x.id).Distinct().Count() != 4) errors.Add("s5.profile.count");
            foreach (var p in profiles)
                if (p == null || p.dailySalvageCycles <= 0 || p.dailySalvageCycles > 80 || !Probability(p.careChance) ||
                    !Probability(p.deathChance) || !Probability(p.recoveryChance)) errors.Add("s5.profile.invalid");
            ValidateLucky(db.lucky, errors);
            ValidateVip(db.vipTiers, errors);
            return errors;
        }
        private static void ValidateLucky(S5LuckyConfig cfg, List<string> errors)
        {
            if (cfg == null) { errors.Add("s5.lucky.missing"); return; }
            if (cfg.cost <= 0 || cfg.dailyDraws < 1 || cfg.dailyDraws > 100 || cfg.pityThreshold < 1) errors.Add("s5.lucky.range");
            var rewards = cfg.rewards ?? Array.Empty<S5LuckyReward>();
            if (rewards.Length == 0 || rewards.Where(r => r != null).Select(r => r.id).Distinct().Count() != rewards.Length)
                errors.Add("s5.lucky.reward.count");
            foreach (var r in rewards)
                if (r == null || string.IsNullOrWhiteSpace(r.id) || string.IsNullOrWhiteSpace(r.itemId) || r.quantity < 1 || r.weight < 1 ||
                    r.coinValue < 0 || (r.tier != "common" && r.tier != "rare" && r.tier != "jackpot")) errors.Add("s5.lucky.reward.invalid");
            var jackpots = rewards.Where(r => r != null && r.tier == "jackpot").ToArray();
            if (jackpots.Length == 0) { errors.Add("s5.lucky.jackpot.missing"); return; }
            // Sink guarantee: even in the worst pity cycle (one max-value jackpot plus the
            // weighted average on every other draw) the per-draw payout must stay below the cost,
            // so coins strictly drain over time rather than acting as a faucet.
            var valid = rewards.Where(r => r != null && r.weight > 0).ToArray();
            if (valid.Length > 0 && cfg.cost > 0 && cfg.pityThreshold >= 1)
            {
                double totalWeight = valid.Sum(r => (double)r.weight);
                double expected = valid.Sum(r => (double)r.weight * r.coinValue) / totalWeight;
                double maxJackpot = jackpots.Max(r => (double)r.coinValue);
                double cycleAverage = (expected * (cfg.pityThreshold - 1) + maxJackpot) / cfg.pityThreshold;
                if (cycleAverage >= cfg.cost) errors.Add("s5.lucky.faucet");
            }
        }
        private static void ValidateVip(S5VipTier[] tiers, List<string> errors)
        {
            tiers ??= Array.Empty<S5VipTier>();
            if (tiers.Length == 0 || tiers.Where(t => t != null).Select(t => t.id).Distinct().Count() != tiers.Length)
                errors.Add("s5.vip.count");
            foreach (var t in tiers)
                if (t == null || string.IsNullOrWhiteSpace(t.id) || string.IsNullOrWhiteSpace(t.displayName) || t.cost <= 0 ||
                    t.durationDays < 1 || t.bonusDailyDraws < 0 || t.luckyDiscountPercent < 0 || t.luckyDiscountPercent > 90)
                    errors.Add("s5.vip.invalid");
        }
        private static bool Amounts(S1Amount[] a) => a != null && a.Length > 0 && a.All(x => x != null && !string.IsNullOrWhiteSpace(x.itemId) && x.quantity > 0) &&
            a.Select(x => x.itemId).Distinct().Count() == a.Length;
        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        private static bool Positive(float f) => Finite(f) && f > 0;
        private static bool Probability(float f) => Finite(f) && f >= 0 && f <= 1;
    }

    /// <summary>Pure price function: day/seed/item fixed, cannot reroll by reopening or reloading.</summary>
    public static class S5Prices
    {
        public static float Multiplier(S5EconomyDatabase db, int day, int seed, string itemId)
        {
            if (day < 0) throw new ArgumentOutOfRangeException(nameof(day));
            unchecked {
                uint h = (uint)seed ^ ((uint)day * 2246822519u);
                foreach (var c in itemId) h = (h ^ c) * 16777619u;
                h ^= h >> 16; h *= 2246822519u; h ^= h >> 13;
                return db.priceMin + (db.priceMax - db.priceMin) * ((h & 0xffffff) / 16777215f);
            }
        }
        public static int UnitPrice(S5EconomyDatabase db, S5TradeDefinition trade, int day, int seed, bool buy)
        {
            var amount = trade.basePrice * Multiplier(db, day, seed, trade.itemId) * (buy ? db.buyRate : db.sellRate);
            return buy ? Math.Max(1, (int)Math.Ceiling(amount)) : Math.Max(1, (int)Math.Floor(amount));
        }
    }

    /// <summary>Deterministic lucky-draw resolution shared by the live runtime and the offline simulator.</summary>
    public static class S5Lucky
    {
        public static int EffectiveCost(S5LuckyConfig cfg, int discountPercent)
        {
            var pct = Math.Clamp(discountPercent, 0, 90);
            return Math.Max(1, (int)Math.Round(cfg.cost * (1 - pct / 100f), MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Resolves one draw purely from (seed, ordinal, pity, lastJackpotId); the same ordinal always
        /// yields the same reward, so a reload cannot reroll an unfavourable result. Pity forces a jackpot
        /// once <paramref name="pity"/>+1 reaches the threshold; duplicate protection rerolls a jackpot that
        /// would repeat the previous jackpot when another jackpot entry exists.
        /// </summary>
        public static S5LuckyReward Resolve(S5LuckyConfig cfg, int seed, long ordinal, int pity, string lastJackpotId, out bool jackpot)
        {
            jackpot = false;
            var rewards = cfg.rewards ?? Array.Empty<S5LuckyReward>();
            if (rewards.Length == 0) return null;
            uint h = Hash(seed, ordinal);
            var forced = pity + 1 >= cfg.pityThreshold;
            S5LuckyReward chosen;
            if (forced)
            {
                chosen = PickWeighted(JackpotPool(rewards), h);
                jackpot = true;
            }
            else
            {
                chosen = PickWeighted(rewards, h);
                jackpot = chosen != null && chosen.tier == "jackpot";
            }
            if (jackpot) chosen = AvoidDuplicate(JackpotPool(rewards), chosen, lastJackpotId, h);
            return chosen;
        }

        private static S5LuckyReward[] JackpotPool(S5LuckyReward[] rewards) =>
            rewards.Where(r => r != null && r.tier == "jackpot" && r.weight > 0).ToArray();

        private static S5LuckyReward PickWeighted(S5LuckyReward[] pool, uint h)
        {
            if (pool.Length == 0) return null;
            long total = pool.Sum(r => (long)Math.Max(1, r.weight));
            long roll = (long)(h % (ulong)total);
            foreach (var r in pool)
            {
                roll -= Math.Max(1, r.weight);
                if (roll < 0) return r;
            }
            return pool[pool.Length - 1];
        }

        private static S5LuckyReward AvoidDuplicate(S5LuckyReward[] jackpots, S5LuckyReward chosen, string lastJackpotId, uint h)
        {
            if (chosen == null || jackpots.Length <= 1 || string.IsNullOrEmpty(lastJackpotId) || chosen.id != lastJackpotId) return chosen;
            var alternatives = jackpots.Where(r => r.id != lastJackpotId).ToArray();
            if (alternatives.Length == 0) return chosen;
            return alternatives[(int)((h >> 11) % (uint)alternatives.Length)];
        }

        private static uint Hash(int seed, long ordinal)
        {
            unchecked
            {
                uint h = (uint)seed * 2246822519u;
                h = (h ^ (uint)(ordinal & 0xffffffff)) * 16777619u;
                h = (h ^ (uint)((ordinal >> 32) & 0xffffffff)) * 16777619u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
                return h;
            }
        }
    }
}
