using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S5
{
    [Serializable] public sealed class S5PlotState
    {
        public int index, level = 1, plantingNumber;
        public Vector2Int cell;
        public double buildReadyAt, plantedAt, readyAt;
        public string cropId;
        public bool watered, weeds, pests, weeded, treated;
    }
    [Serializable] public sealed class S5TradeCount { public string itemId; public int bought, sold; }
    [Serializable] public sealed class S5TradeRecord
    { public int day, quantity, unitPrice, balance; public string itemId; public bool buy; }
    [Serializable] public sealed class S5CookingState
    { public string recipeId, moduleId; public float remainingSeconds; }
    [Serializable] public sealed class S5BaseState
    {
        public int version = 1, priceSeed = 5001, coins, marketDay, traderRemaining, purchasedToday;
        public double lastGameSeconds;
        public List<S5PlotState> plots = new List<S5PlotState>();
        public List<S5TradeCount> dailyTrades = new List<S5TradeCount>();
        public List<S5TradeRecord> tradeHistory = new List<S5TradeRecord>();
        public S5CookingState cooking;
        public int luckyDay, luckyDrawsToday, luckyPity;
        public long luckyTotalDraws;
        public string lastJackpotId = "";
        public string vipTierId = "";
        public int vipExpiresDay = -1;
    }

    /// <summary>Authoritative integer inventory exchanges. No wall clock, offline growth or reload reroll.</summary>
    public sealed class S5BaseRuntime
    {
        public const double GameDaySeconds = 1440d;
        public S5EconomyDatabase Data { get; }
        public S5BaseState State { get; private set; }
        public event Action Changed;
        public S5BaseRuntime(S5EconomyDatabase data, double gameSeconds = 0, S5BaseState restored = null)
        {
            if (S5EconomyValidator.Validate(data).Count != 0) throw new ArgumentException("S5_CONFIG_INVALID");
            Data = data;
            State = restored == null ? new S5BaseState { coins = data.startingCoins, lastGameSeconds = gameSeconds,
                marketDay = Day(gameSeconds), traderRemaining = data.dailyTraderBudget, luckyDay = Day(gameSeconds) } : Copy(restored);
            var error = Validate(Data, State, gameSeconds);
            if (error != null) throw new InvalidOperationException(error);
        }
        public static int Day(double seconds) => (int)Math.Floor(seconds / GameDaySeconds);
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        public static S5BaseState Copy(S5BaseState state)
        {
            var copy = JsonUtility.FromJson<S5BaseState>(JsonUtility.ToJson(state));
            if (EmptyCooking(copy.cooking)) copy.cooking = null;
            return copy;
        }
        public static bool EmptyCooking(S5CookingState job) => job != null && string.IsNullOrEmpty(job.recipeId) &&
            string.IsNullOrEmpty(job.moduleId) && job.remainingSeconds == 0;
        public S5BaseState Capture() => Copy(State);
        public S5CropDefinition Crop(string id) => Data.crops.FirstOrDefault(c => c.id == id);
        public S5RecipeDefinition Recipe(string id) => Data.recipes.FirstOrDefault(r => r.id == id);
        public S5PlotState Plot(int index) => State.plots.FirstOrDefault(p => p.index == index);
        public static S1Amount[] UpgradeInputs => new[] { Amount("wood", 4), Amount("plastic", 2), Amount("metal", 1) };
        private static S1Amount Amount(string id, int n) => new S1Amount { itemId = id, quantity = n };
        private bool Fail(out string error, string message) { error = message; return false; }
        private bool Exchange(S1Inventory inventory, IEnumerable<S1Amount> inputs, IEnumerable<S1Amount> outputs, out string error)
        {
            if (inventory == null) return Fail(out error, "背包未就绪");
            var missing = S1MaterialFeedback.Missing(inventory, inputs ?? Array.Empty<S1Amount>());
            if (missing.Length > 0) return Fail(out error, missing);
            return inventory.TryExchange(inputs, outputs, out error);
        }
        public bool BuildPlot(Vector2Int cell, S1Inventory inventory, out string error)
        {
            if (State.plots.Count >= Data.plotLimit || State.plots.Any(p => p.cell == cell)) return Fail(out error, "地块已占用或已达到四块上限");
            if (!Exchange(inventory, Data.plotInputs, null, out error)) return false;
            var index = Enumerable.Range(0, Data.plotLimit).First(i => Plot(i) == null);
            State.plots.Add(new S5PlotState { index = index, cell = cell, buildReadyAt = State.lastGameSeconds + 8 });
            Changed?.Invoke(); return true;
        }
        public bool UpgradePlot(int index, S1Inventory inventory, out string error)
        {
            var p = Plot(index);
            if (p == null || p.level != 1 || !EmptyAndBuilt(p)) return Fail(out error, "升级需要已完工空地块，最高为二级");
            if (!Exchange(inventory, UpgradeInputs, null, out error)) return false;
            p.level = 2; p.buildReadyAt = State.lastGameSeconds + 8; Changed?.Invoke(); return true;
        }
        private bool EmptyAndBuilt(S5PlotState p) => string.IsNullOrEmpty(p.cropId) && p.buildReadyAt <= State.lastGameSeconds;
        public bool Plant(int index, string cropId, S1Inventory inventory, out string error)
        {
            var p = Plot(index); var c = Crop(cropId);
            if (p == null || c == null || !EmptyAndBuilt(p)) return Fail(out error, "地块未完工或已有作物");
            if (!string.IsNullOrEmpty(c.requiredItemId) && inventory.Count(c.requiredItemId) < 1) return Fail(out error, "需要先探索取得蓝图碎片");
            if (!Exchange(inventory, new[] { Amount(c.seedItemId, 1), Amount("clean_water", c.waterRequired) }, null, out error)) return false;
            p.plantingNumber++; p.cropId = c.id; p.plantedAt = State.lastGameSeconds; p.readyAt = p.plantedAt + c.growthDays * GameDaySeconds;
            // Water is reserved at sowing, then applied by the care action. Unattended crops still mature.
            p.watered = p.weeded = p.treated = false;
            var rng = new System.Random(State.priceSeed + p.index * 997 + p.plantingNumber * 397);
            p.weeds = rng.NextDouble() < c.weedChance / p.level; p.pests = rng.NextDouble() < c.pestChance / p.level;
            Changed?.Invoke(); return true;
        }
        public bool Care(int index, string task, out string error)
        {
            error = null; var p = Plot(index);
            if (p == null || string.IsNullOrEmpty(p.cropId) || State.lastGameSeconds >= p.readyAt) return Fail(out error, "没有可照料的成长中作物");
            switch (task) {
                case "water": if (p.watered) return Fail(out error, "已浇灌"); p.watered = true; break;
                case "weed": if (p.weeded) return Fail(out error, "已除草"); p.weeded = true; break;
                case "pest": if (p.treated) return Fail(out error, "已防虫"); p.treated = true; break;
                default: return Fail(out error, "未知作业");
            }
            Changed?.Invoke(); return true;
        }
        public int HarvestYield(S5PlotState p)
        {
            var c = Crop(p.cropId); if (c == null) return 0;
            var tended = p.watered && p.weeded && p.treated;
            var n = tended ? c.tendedYield : c.basicYield;
            return !tended && (p.weeds && !p.weeded || p.pests && !p.treated) ? Math.Max(1, n - 1) : n;
        }
        public bool Harvest(int index, S1Inventory inventory, out string error)
        {
            var p = Plot(index); var c = p == null ? null : Crop(p.cropId);
            if (c == null || State.lastGameSeconds < p.readyAt) return Fail(out error, "作物尚未成熟");
            if (!Exchange(inventory, null, new[] { Amount(c.harvestItemId, HarvestYield(p)) }, out error)) return false;
            p.cropId = null; p.plantedAt = p.readyAt = 0; p.watered = p.weeds = p.pests = p.weeded = p.treated = false;
            Changed?.Invoke(); return true;
        }
        public bool RetainSeed(string cropId, S1Inventory inventory, out string error)
        {
            var c = Crop(cropId);
            if (c == null || c.seedRetentionYield <= 0) return Fail(out error, "该作物不能留种");
            if (!Exchange(inventory, new[] { Amount(c.harvestItemId, 1) }, new[] { Amount(c.seedItemId, c.seedRetentionYield) }, out error)) return false;
            Changed?.Invoke(); return true;
        }
        public bool RecyclePlot(int index, S1Inventory inventory, out string error)
        {
            var p = Plot(index);
            if (p == null || !EmptyAndBuilt(p)) return Fail(out error, "请收获作物并等待施工完成后再回收");
            var refund = Data.plotInputs.Concat(p.level == 2 ? UpgradeInputs : Array.Empty<S1Amount>())
                .GroupBy(a => a.itemId).Select(g => Amount(g.Key, (int)Math.Floor(g.Sum(a => a.quantity) * .8)))
                .Where(a => a.quantity > 0).ToArray();
            if (!Exchange(inventory, null, refund, out error)) return false;
            State.plots.Remove(p); Changed?.Invoke(); return true;
        }
        public bool StartCooking(string recipeId, string moduleId, S1Inventory inventory, out string error)
        {
            var r = Recipe(recipeId);
            if (r == null || State.cooking != null || string.IsNullOrWhiteSpace(moduleId)) return Fail(out error, "烹饪忙或设施不可用");
            if (!Exchange(inventory, r.inputs, null, out error)) return false;
            State.cooking = new S5CookingState { recipeId = r.id, moduleId = moduleId, remainingSeconds = r.seconds };
            Changed?.Invoke(); return true;
        }
        public bool ClaimCooking(S1Inventory inventory, out string error)
        {
            var job = State.cooking;
            if (job == null || job.remainingSeconds > 0) return Fail(out error, "烹饪尚未完成");
            if (!Exchange(inventory, null, new[] { Amount(Recipe(job.recipeId).outputId, 1) }, out error)) return false;
            State.cooking = null; Changed?.Invoke(); return true;
        }
        public bool CancelCooking(S1Inventory inventory, out string error)
        {
            if (State.cooking == null) return Fail(out error, "没有烹饪任务");
            var refund = Recipe(State.cooking.recipeId).inputs.Select(a => Amount(a.itemId, (int)Math.Floor(a.quantity * .8)))
                .Where(a => a.quantity > 0).ToArray();
            if (!Exchange(inventory, null, refund, out error)) return false;
            State.cooking = null; Changed?.Invoke(); return true;
        }
        public void Tick(double seconds, bool cookingOperational)
        {
            if (!Finite(seconds) || seconds < State.lastGameSeconds || seconds / GameDaySeconds > int.MaxValue) return;
            var delta = seconds - State.lastGameSeconds;
            if (State.cooking != null && cookingOperational) State.cooking.remainingSeconds = Math.Max(0, State.cooking.remainingSeconds - (float)delta);
            State.lastGameSeconds = seconds;
            var day = Day(seconds);
            if (day > State.marketDay)
            {
                State.marketDay = day; State.traderRemaining = Data.dailyTraderBudget; State.purchasedToday = 0; State.dailyTrades.Clear();
                State.luckyDay = day; State.luckyDrawsToday = 0;
                if (!string.IsNullOrEmpty(State.vipTierId) && State.vipExpiresDay < day) State.vipTierId = "";
                Changed?.Invoke();
            }
        }
        public int Price(string id, bool buy) => S5Prices.UnitPrice(Data, Data.trades.Single(t => t.itemId == id), State.marketDay, State.priceSeed, buy);
        public bool Trade(string id, int quantity, bool buy, S1Inventory inventory, out string error)
        {
            var t = Data.trades.FirstOrDefault(x => x.itemId == id);
            if (t == null || quantity < 1 || quantity > Data.dailyPurchaseLimit || buy && !t.canBuy || !buy && !t.canSell)
                return Fail(out error, "交易品种或数量无效");
            var crop = Data.crops.FirstOrDefault(c => c.seedItemId == id);
            if (buy && !string.IsNullOrEmpty(crop?.requiredItemId) && inventory.Count(crop.requiredItemId) == 0) return Fail(out error, "特殊种子需要蓝图碎片");
            var count = State.dailyTrades.FirstOrDefault(c => c.itemId == id) ?? new S5TradeCount { itemId = id };
            if ((buy ? count.bought : count.sold) + quantity > t.dailyStock) return Fail(out error, "今日该物品交易额度已用完");
            var price = Price(id, buy); var amount = checked(price * quantity);
            if (buy && (State.coins < amount || State.purchasedToday + quantity > Data.dailyPurchaseLimit)) return Fail(out error, "金币不足或今日购买数量已达上限");
            if (!buy && (State.traderRemaining < amount || State.coins > Data.maxCoins - amount)) return Fail(out error, "商人今日预算不足或金币余额已满");
            if (!Exchange(inventory, buy ? null : new[] { Amount(id, quantity) }, buy ? new[] { Amount(id, quantity) } : null, out error)) return false;
            if (!State.dailyTrades.Contains(count)) State.dailyTrades.Add(count);
            State.coins += buy ? -amount : amount;
            if (buy) { count.bought += quantity; State.purchasedToday += quantity; } else { count.sold += quantity; State.traderRemaining -= amount; }
            State.tradeHistory.Add(new S5TradeRecord { day = State.marketDay, itemId = id, quantity = quantity, unitPrice = price, buy = buy, balance = State.coins });
            if (State.tradeHistory.Count > 64) State.tradeHistory.RemoveAt(0);
            Changed?.Invoke(); return true;
        }

        // ---- S5-008 VIP convenience (coin sink → economic-only entitlement, never combat power) ----
        public S5VipTier VipTier => string.IsNullOrEmpty(State.vipTierId) ? null : Data.vipTiers?.FirstOrDefault(t => t.id == State.vipTierId);
        public bool VipActive => VipTier != null && State.vipExpiresDay >= State.marketDay;
        public int VipDaysRemaining => VipActive ? State.vipExpiresDay - State.marketDay + 1 : 0;
        public bool PurchaseVip(string tierId, out string error)
        {
            var tier = Data.vipTiers?.FirstOrDefault(t => t.id == tierId);
            if (tier == null) return Fail(out error, "无效的会员档位");
            if (State.coins < tier.cost) return Fail(out error, "金币不足");
            error = null;
            State.coins -= tier.cost;
            // Renewing the active tier stacks onto the remaining days; switching or lapsed starts from today.
            var startDay = !string.IsNullOrEmpty(State.vipTierId) && State.vipTierId == tier.id && State.vipExpiresDay >= State.marketDay
                ? State.vipExpiresDay + 1 : State.marketDay;
            State.vipTierId = tier.id;
            State.vipExpiresDay = startDay + tier.durationDays - 1;
            Changed?.Invoke(); return true;
        }

        // ---- S5-007 Lucky salvage (coin sink → weighted item draw with pity + duplicate protection) ----
        public int EffectiveDailyDraws => Data.lucky == null ? 0 : Data.lucky.dailyDraws + (VipActive ? Math.Max(0, VipTier.bonusDailyDraws) : 0);
        public int LuckyCost => Data.lucky == null ? 0 : S5Lucky.EffectiveCost(Data.lucky, VipActive ? VipTier.luckyDiscountPercent : 0);
        public int LuckyDrawsRemaining => Math.Max(0, EffectiveDailyDraws - State.luckyDrawsToday);
        public bool DrawLucky(S1Inventory inventory, out string error, out S5LuckyReward reward, out bool jackpot)
        {
            reward = null; jackpot = false;
            var cfg = Data.lucky;
            if (cfg == null) return Fail(out error, "幸运打捞未开放");
            if (State.luckyDrawsToday >= EffectiveDailyDraws) return Fail(out error, "今日打捞次数已用完");
            var cost = LuckyCost;
            if (State.coins < cost) return Fail(out error, "金币不足");
            var result = S5Lucky.Resolve(cfg, State.priceSeed, State.luckyTotalDraws, State.luckyPity, State.lastJackpotId, out jackpot);
            if (result == null) return Fail(out error, "奖励表为空");
            // Grant first: a full backpack fails the whole draw with coins and the draw ordinal untouched,
            // so a retry resolves to the identical reward — no reroll by reopening or reloading.
            if (!Exchange(inventory, null, new[] { Amount(result.itemId, result.quantity) }, out error)) return false;
            State.coins -= cost;
            State.luckyDrawsToday++;
            State.luckyTotalDraws++;
            if (jackpot) { State.luckyPity = 0; State.lastJackpotId = result.id; }
            else State.luckyPity++;
            reward = result;
            Changed?.Invoke(); return true;
        }

        public static string Validate(S5EconomyDatabase db, S5BaseState s, double rootSeconds)
        {
            if (s == null || s.version != 1 || s.priceSeed != 5001 || !Finite(rootSeconds) || rootSeconds < 0 || rootSeconds / GameDaySeconds > int.MaxValue ||
                !Finite(s.lastGameSeconds) || s.lastGameSeconds < 0 || s.lastGameSeconds > rootSeconds + .1 || s.marketDay != Day(s.lastGameSeconds) ||
                s.coins < 0 || s.coins > db.maxCoins || s.traderRemaining < 0 || s.traderRemaining > db.dailyTraderBudget ||
                s.purchasedToday < 0 || s.purchasedToday > db.dailyPurchaseLimit || s.plots == null || s.dailyTrades == null || s.tradeHistory == null ||
                s.plots.Count > db.plotLimit || s.plots.Any(p => p == null) || s.plots.Select(p => p.index).Distinct().Count() != s.plots.Count ||
                s.plots.Select(p => p.cell).Distinct().Count() != s.plots.Count) return "save.s5.state";
            foreach (var p in s.plots) {
                var c = db.crops.FirstOrDefault(x => x.id == p.cropId);
                if (p.index < 0 || p.index >= db.plotLimit || p.cell.x < -32 || p.cell.x > 32 || p.cell.y < -32 || p.cell.y > 32 || p.level < 1 || p.level > 2 || p.plantingNumber < 0 ||
                    !Finite(p.buildReadyAt) || p.buildReadyAt < 0 || p.buildReadyAt > s.lastGameSeconds + 8.1 ||
                    !Finite(p.plantedAt) || !Finite(p.readyAt)) return "save.s5.plot";
                if (string.IsNullOrEmpty(p.cropId)) { if (p.readyAt != 0 || p.plantedAt != 0) return "save.s5.emptyPlot"; }
                else if (c == null || p.plantingNumber < 1 || p.plantedAt < 0 || p.plantedAt > s.lastGameSeconds ||
                    Math.Abs(p.readyAt - p.plantedAt - c.growthDays * GameDaySeconds) > .01) return "save.s5.crop";
            }
            if (s.dailyTrades.Any(t => t == null) || s.dailyTrades.Select(t => t.itemId).Distinct().Count() != s.dailyTrades.Count) return "save.s5.tradeCounts";
            long purchased = 0, paid = 0;
            foreach (var t in s.dailyTrades) {
                var d = db.trades.FirstOrDefault(x => x.itemId == t.itemId);
                if (d == null || t.bought < 0 || t.sold < 0 || t.bought > d.dailyStock || t.sold > d.dailyStock ||
                    !d.canBuy && t.bought != 0 || !d.canSell && t.sold != 0) return "save.s5.tradeCount";
                purchased += t.bought; paid += (long)t.sold * S5Prices.UnitPrice(db, d, s.marketDay, s.priceSeed, false);
            }
            if (purchased != s.purchasedToday || paid != db.dailyTraderBudget - s.traderRemaining || s.tradeHistory.Count > 64) return "save.s5.budget";
            foreach (var h in s.tradeHistory) {
                var t = h == null ? null : db.trades.FirstOrDefault(x => x.itemId == h.itemId);
                if (t == null || h.day < 0 || h.day > s.marketDay || h.quantity <= 0 || h.quantity > db.dailyPurchaseLimit || h.balance < 0 ||
                    h.balance > db.maxCoins || h.buy && !t.canBuy || !h.buy && !t.canSell ||
                    h.unitPrice != S5Prices.UnitPrice(db,t,h.day,s.priceSeed,h.buy)) return "save.s5.history";
            }
            if (s.cooking != null && !EmptyCooking(s.cooking)) {
                var r = db.recipes.FirstOrDefault(x => x.id == s.cooking.recipeId);
                if (r == null || string.IsNullOrWhiteSpace(s.cooking.moduleId) || !Finite(s.cooking.remainingSeconds) ||
                    s.cooking.remainingSeconds < 0 || s.cooking.remainingSeconds > r.seconds) return "save.s5.cooking";
            }
            if (s.luckyDrawsToday < 0 || s.luckyPity < 0 || s.luckyTotalDraws < 0 || s.vipExpiresDay < -1 || s.luckyDay < 0) return "save.s5.lucky";
            var vip = string.IsNullOrEmpty(s.vipTierId) ? null : db.vipTiers?.FirstOrDefault(t => t.id == s.vipTierId);
            if (!string.IsNullOrEmpty(s.vipTierId) && (vip == null || s.vipExpiresDay < 0)) return "save.s5.vip";
            if (db.lucky != null)
            {
                if (s.luckyPity >= Math.Max(1, db.lucky.pityThreshold)) return "save.s5.lucky";
                var dailyDraws = db.lucky.dailyDraws + (vip != null && s.vipExpiresDay >= s.marketDay ? Math.Max(0, vip.bonusDailyDraws) : 0);
                if (s.luckyDrawsToday > dailyDraws) return "save.s5.lucky";
                if (!string.IsNullOrEmpty(s.lastJackpotId) &&
                    !(db.lucky.rewards ?? Array.Empty<S5LuckyReward>()).Any(r => r != null && r.id == s.lastJackpotId && r.tier == "jackpot"))
                    return "save.s5.lucky";
            }
            return null;
        }
    }
}
