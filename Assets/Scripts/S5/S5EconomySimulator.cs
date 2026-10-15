using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using Aqua.S4;

namespace Aqua.S5
{
    [Serializable] public sealed class S5DailyLedger
    {
        public string profileId;
        public int run, day, coins, coinIncome, coinExpense, foodUsed, waterUsed, seedsUsed, harvests;
        public float foodRestore, waterRestore, craftingCost, buildingCost, resourceIncome, inventoryValue, deathDroppedValue, recoveredValue, pendingRecoveryValue;
        public float disposableResources, conservationError;
        public int unmetFood, unmetWater, discardedItems;
        public S1InventoryEntry[] stock = Array.Empty<S1InventoryEntry>();
    }
    [Serializable] public sealed class S5EconomySummary
    {
        public string profileId;
        public int runs, starvationDays, dehydrationDays, negativeStockDays, failedConservationDays;
        public float meanFinalCoins, meanIncome, meanExpense, meanFinalInventory, meanPendingRecovery, meanCropFoodShare;
    }
    [Serializable] public sealed class S5EconomyResult
    {
        public int days, seed, runs;
        public bool passed;
        public string[] failures = Array.Empty<string>();
        public S5EconomySummary[] profiles = Array.Empty<S5EconomySummary>();
        public S5DailyLedger[] representativeDays = Array.Empty<S5DailyLedger>();
    }

    /// <summary>Design baseline: integer item flows, 4 time/water/seed-limited plots,
    /// capped trader demand, bounded prices and S4 finite regional sources.
    /// 1 cycle means one claim EACH from existing renewable crates 01,02,03.</summary>
    public static class S5EconomySimulator
    {
        private sealed class Plot { public S5CropDefinition crop; public int readyDay; public bool cared; }
        public static S5EconomyResult Run(S5EconomyDatabase db, S4BalanceDatabase regions, int days, int seed = 5001, int runs = 100)
        {
            var errors = S5EconomyValidator.Validate(db).Concat(S4BalanceValidator.Validate(regions)).ToList();
            if (errors.Count > 0) throw new ArgumentException(string.Join(",", errors));
            if (days < 1 || days > 365 || runs < 1 || runs > 10000) throw new ArgumentOutOfRangeException();
            var weights = regions.itemValues.ToDictionary(x => x.itemId, x => (double)x.value, StringComparer.Ordinal);
            foreach (var trade in db.trades) if (!weights.ContainsKey(trade.itemId)) weights[trade.itemId] = trade.basePrice;
            foreach (var recipe in db.recipes) weights[recipe.outputId] = recipe.inputs.Sum(x => weights[x.itemId] * x.quantity);
            var results = new List<S5EconomySummary>();
            var ledgers = new List<S5DailyLedger>();
            foreach (var profile in db.profiles)
            {
                var summary = new S5EconomySummary { profileId = profile.id, runs = runs };
                for (var run = 0; run < runs; run++)
                {
                    var rng = new Random(seed + run * 397 + Hash(profile.id));
                    var stock = new Dictionary<string,int>(StringComparer.Ordinal) {
                        ["wood"]=16, ["plastic"]=8, ["metal"]=6, ["fiber"]=4, ["canned_food"]=8, ["clean_water"]=8,
                        ["hook"]=1, ["basic_tool"]=1, ["raincoat"]=1 };
                    var cache = new Dictionary<string,int>(StringComparer.Ordinal);
                    var plots = new Plot[db.plotLimit];
                    var coins = db.startingCoins;
                    float hunger = 100, thirst = 100, cropFood = 0, totalFood = 0;
                    var initialValue = Value(stock, weights);
                    double incomeValue = 0, expenseValue = 0;
                    for (var day = 0; day < days; day++)
                    {
                        var row = new S5DailyLedger { profileId=profile.id, run=run, day=day+1 };
                        var traderRemaining = db.dailyTraderBudget;
                        var purchased = 0;
                        var sold = new Dictionary<string,int>();
                        var bought = new Dictionary<string,int>();
                        void Grant(string id,int n,bool source=true) {
                            var accepted = Math.Min(n, db.simulationStockLimit - Count(stock,id));
                            Add(stock,id,accepted);
                            if (source) { row.resourceIncome += (float)(weights[id] * n); incomeValue += weights[id] * n; }
                            var rejected = n-accepted; row.discardedItems+=rejected; expenseValue+=weights[id]*rejected;
                        }
                        bool Consume(IEnumerable<S1Amount> amounts, string reason) {
                            var a=amounts.GroupBy(x=>x.itemId).ToDictionary(x=>x.Key,x=>x.Sum(y=>y.quantity));
                            if(a.Any(x=>Count(stock,x.Key)<x.Value))return false;
                            foreach(var x in a)Add(stock,x.Key,-x.Value);
                            var cost=a.Sum(x=>weights[x.Key]*x.Value);
                            expenseValue+=cost;
                            if(reason=="build") row.buildingCost+=(float)cost;
                            if(reason=="craft") row.craftingCost+=(float)cost;
                            return true;
                        }
                        bool Buy(string id,int n) {
                            var t=db.trades.Single(x=>x.itemId==id);
                            var price=S5Prices.UnitPrice(db,t,day,seed,true);
                            var paid=price*n;
                            if (!t.canBuy || coins<paid || purchased+n>db.dailyPurchaseLimit || Count(bought,id)+n>t.dailyStock ||
                                Count(stock,id)+n>db.simulationStockLimit)return false;
                            Add(bought,id,n); coins-=paid; purchased+=n; row.coinExpense+=paid;
                            Grant(id,n); return true;
                        }
                        void SellSurplus() {
                            foreach(var t in db.trades.Where(x=>x.canSell)) {
                                var keep=t.itemId=="wood"?16:t.itemId=="metal"?6:t.itemId=="fiber"?4:t.itemId=="plastic"?8:4;
                                var available=Math.Max(0,Count(stock,t.itemId)-keep);
                                if(profile.hoards) available=Math.Min(available, coins<20?4:0);
                                var price=S5Prices.UnitPrice(db,t,day,seed,false);
                                var n=Math.Min(available,Math.Min(t.dailyStock-Count(sold,t.itemId),traderRemaining/price));
                                n=Math.Min(n,(db.maxCoins-coins)/price);
                                if(n<=0)continue;
                                Add(stock,t.itemId,-n);Add(sold,t.itemId,n);
                                var paid=n*price;coins+=paid;traderRemaining-=paid;row.coinIncome+=paid;
                                expenseValue+=weights[t.itemId]*n;
                            }
                        }
                        if (cache.Count>0 && rng.NextDouble()<profile.recoveryChance) {
                            row.recoveredValue=(float)Value(cache,weights);
                            foreach(var c in cache.ToArray())Grant(c.Key,c.Value,false);
                            cache.Clear();
                        }
                        // Real S1 crate 01 + 02 + 03, modeled player-selected daily claims.
                        foreach(var a in new[] {
                            new S1Amount{itemId="wood",quantity=8},new S1Amount{itemId="plastic",quantity=4},
                            new S1Amount{itemId="metal",quantity=4},new S1Amount{itemId="fiber",quantity=1},
                            new S1Amount{itemId="polluted_water",quantity=1},new S1Amount{itemId="canned_food",quantity=1}})
                            Grant(a.itemId,a.quantity*profile.dailySalvageCycles);
                        // One authored route every 3 days until all eight finite rewards claimed.
                        var routeIndex=day/3;
                        if(day%3==0 && routeIndex<regions.routes.Length) {
                            var r=regions.routes[routeIndex];
                            if(Consume(r.entryCost.Concat(r.returnCost).Concat(r.combatCost).Select(x=>new S1Amount{itemId=x.itemId,quantity=x.quantity}),"craft")) {
                                foreach(var a in r.oneTimeRewards.Concat(r.repeatableRewards).Concat(r.bossRewards))Grant(a.itemId,a.quantity);
                            }
                        }
                        for(var i=0;i<plots.Length;i++) {
                            var plot=plots[i];
                            if(plot?.crop!=null && day>=plot.readyDay) {
                                var yield=plot.cared?plot.crop.tendedYield:plot.crop.basicYield;
                                if(!plot.cared && (rng.NextDouble()<plot.crop.weedChance || rng.NextDouble()<plot.crop.pestChance))yield=Math.Max(1,yield-1);
                                Grant(plot.crop.harvestItemId,yield);row.harvests+=yield;
                                plot.crop=null;
                            }
                        }
                        // Convert polluted water through the formal wood+water recipe; no free purifier output.
                        var waterTarget=6;
                        var batches=Math.Min(Math.Max(0,waterTarget-Count(stock,"clean_water")),Math.Min(Count(stock,"polluted_water"),Count(stock,"wood")));
                        if(batches>0 && Consume(new[]{new S1Amount{itemId="wood",quantity=batches},new S1Amount{itemId="polluted_water",quantity=batches}},"craft"))
                            Grant("clean_water",batches);
                        SellSurplus();
                        for(var i=0;i<plots.Length;i++) {
                            if(plots[i]==null) {
                                if(!Consume(db.plotInputs,"build"))continue;
                                plots[i]=new Plot();
                            }
                            if(plots[i].crop!=null)continue;
                            var crop=db.crops[i%3];
                            if(Count(stock,crop.seedItemId)==0 && !Buy(crop.seedItemId,1))continue;
                            if(Count(stock,"clean_water")<crop.waterRequired)Buy("clean_water",crop.waterRequired-Count(stock,"clean_water"));
                            if(!Consume(new[]{new S1Amount{itemId=crop.seedItemId,quantity=1},new S1Amount{itemId="clean_water",quantity=crop.waterRequired}},"craft"))continue;
                            row.seedsUsed++;row.waterUsed+=crop.waterRequired;
                            plots[i].crop=crop;plots[i].readyDay=day+(int)Math.Ceiling(crop.growthDays);
                            plots[i].cared=rng.NextDouble()<profile.careChance;
                        }
                        hunger=Math.Max(0,hunger-35);thirst=Math.Max(0,thirst-35);
                        foreach(var recipe in db.recipes.Take(3)) {
                            if(hunger>=65)break;
                            if(!Consume(recipe.inputs,"craft"))continue;
                            Grant(recipe.outputId,1);
                            Consume(new[]{new S1Amount{itemId=recipe.outputId,quantity=1}},"food");
                            var restored=Math.Min(100-hunger,recipe.hungerRestore);
                            hunger+=restored;thirst=Math.Min(100,thirst+recipe.thirstRestore);
                            row.foodUsed++;row.foodRestore+=restored;cropFood+=restored;totalFood+=restored;
                        }
                        while(hunger<65) {
                            if(Count(stock,"canned_food")==0 && !Buy("canned_food",1))break;
                            if(!Consume(new[]{new S1Amount{itemId="canned_food",quantity=1}},"food"))break;
                            var restored=Math.Min(20,100-hunger);hunger+=restored;row.foodRestore+=restored;totalFood+=restored;row.foodUsed++;
                        }
                        while(thirst<65) {
                            if(Count(stock,"clean_water")==0 && !Buy("clean_water",1))break;
                            if(!Consume(new[]{new S1Amount{itemId="clean_water",quantity=1}},"water"))break;
                            var restored=Math.Min(30,100-thirst);thirst+=restored;row.waterRestore+=restored;row.waterUsed++;
                        }
                        if(rng.NextDouble()<profile.deathChance) {
                            // Prepared expedition inventory only, stored reserve stays on raft.
                            var carried=new[]{new S4BalanceReward{itemId="canned_food",quantity=Math.Min(4,Count(stock,"canned_food"))},
                                new S4BalanceReward{itemId="clean_water",quantity=Math.Min(4,Count(stock,"clean_water"))}};
                            var before=Value(cache,weights); S4EconomySimulator.DepositDeathRecovery(stock,cache,carried);
                            row.deathDroppedValue=(float)(Value(cache,weights)-before);
                        }
                        if(day%7==6)Consume(new[]{new S1Amount{itemId="wood",quantity=4},new S1Amount{itemId="metal",quantity=2}},"build");
                        row.coins=coins;row.inventoryValue=(float)Value(stock,weights);
                        row.pendingRecoveryValue=(float)Value(cache,weights);
                        row.disposableResources=row.inventoryValue;
                        row.conservationError=(float)Math.Abs(Value(stock,weights)+Value(cache,weights)-initialValue-incomeValue+expenseValue);
                        row.unmetFood=hunger<20?1:0;row.unmetWater=thirst<20?1:0;
                        summary.starvationDays+=row.unmetFood;summary.dehydrationDays+=row.unmetWater;
                        summary.negativeStockDays+=stock.Any(x=>x.Value<0)||coins<0?1:0;
                        summary.failedConservationDays+=row.conservationError>.005?1:0;
                        summary.meanIncome+=row.coinIncome;summary.meanExpense+=row.coinExpense;
                        if(run==0) {row.stock=stock.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>new S1InventoryEntry(x.Key,x.Value)).ToArray();ledgers.Add(row);}
                    }
                    summary.meanFinalCoins+=coins;summary.meanFinalInventory+=(float)Value(stock,weights);
                    summary.meanPendingRecovery+=(float)Value(cache,weights);
                    summary.meanCropFoodShare+=totalFood<=0?0:cropFood/totalFood;
                }
                summary.meanFinalCoins/=runs;summary.meanIncome/=runs;summary.meanExpense/=runs;
                summary.meanFinalInventory/=runs;summary.meanPendingRecovery/=runs;summary.meanCropFoodShare/=runs;
                if(summary.negativeStockDays>0 || summary.failedConservationDays>0)errors.Add("s5.ledger:"+profile.id);
                if(profile.id=="normal" && (summary.starvationDays>0 || summary.dehydrationDays>0 || summary.meanFinalCoins<0))errors.Add("s5.normal.survival");
                if(summary.meanExpense<=0)errors.Add("s5.coin.noSink:"+profile.id);
                if (profile.id == "normal" && summary.meanCropFoodShare > .7f) errors.Add("s5.crop.replacesExplorationFood");
                results.Add(summary);
            }
            return new S5EconomyResult {days=days,seed=seed,runs=runs,passed=errors.Count==0,failures=errors.ToArray(),profiles=results.ToArray(),representativeDays=ledgers.ToArray()};
        }
        private static int Count(IDictionary<string,int> d,string id)=>d.TryGetValue(id,out var n)?n:0;
        private static void Add(IDictionary<string,int> d,string id,int n) {
            var next=checked(Count(d,id)+n);if(next<0)throw new InvalidOperationException("S5_NEGATIVE_STOCK");d[id]=next;
        }
        private static double Value(IDictionary<string,int> d,IReadOnlyDictionary<string,double> w)=>d.Sum(x=>x.Value*w[x.Key]);
        private static int Hash(string s) {unchecked{var h=17;foreach(var c in s)h=h*31+c;return h&0x7fffff;}}
    }
}
