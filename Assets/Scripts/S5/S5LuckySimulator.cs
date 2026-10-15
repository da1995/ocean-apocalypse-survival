using System.Collections.Generic;
using System.Linq;

namespace Aqua.S5
{
    /// <summary>
    /// Offline economy proof for the lucky-salvage draw (S5-007). Replays the exact deterministic
    /// resolution the live runtime uses (same seed, ordinal, pity and duplicate-protection path) so a
    /// large sample can confirm the event drains coins, honours its pity ceiling, never pays an item
    /// outside the table, and never repeats a jackpot back-to-back.
    /// </summary>
    public struct S5LuckySimResult
    {
        public int draws;
        public long coinsSpent;
        public long payoutValue;
        public int jackpots;
        public int maxPityObserved;
        public int maxGapBetweenJackpots;
        public int consecutiveDuplicateJackpots;
        public bool allRewardsInTable;
        public bool pityRespected;
        public bool passed;
        public List<string> failures;

        public bool NetSink => coinsSpent > payoutValue;
        public double AveragePayout => draws == 0 ? 0 : (double)payoutValue / draws;
    }

    public static class S5LuckySimulator
    {
        public static S5LuckySimResult Run(S5LuckyConfig cfg, int draws, int seed)
        {
            var result = new S5LuckySimResult { draws = draws, allRewardsInTable = true, pityRespected = true, failures = new List<string>() };
            if (cfg == null || cfg.rewards == null || cfg.rewards.Length == 0 || draws <= 0)
            {
                result.allRewardsInTable = false;
                result.failures.Add("lucky.sim.config");
                return result;
            }
            var ids = new HashSet<string>(cfg.rewards.Where(r => r != null).Select(r => r.id));
            var pity = 0;
            var lastJackpot = string.Empty;
            var gap = 0;
            for (long ordinal = 0; ordinal < draws; ordinal++)
            {
                var reward = S5Lucky.Resolve(cfg, seed, ordinal, pity, lastJackpot, out var jackpot);
                if (reward == null || !ids.Contains(reward.id))
                {
                    result.allRewardsInTable = false;
                    continue;
                }
                result.coinsSpent += cfg.cost;
                result.payoutValue += reward.coinValue;
                gap++;
                if (jackpot)
                {
                    result.jackpots++;
                    if (gap > result.maxGapBetweenJackpots) result.maxGapBetweenJackpots = gap;
                    if (!string.IsNullOrEmpty(lastJackpot) && lastJackpot == reward.id) result.consecutiveDuplicateJackpots++;
                    gap = 0;
                    pity = 0;
                    lastJackpot = reward.id;
                }
                else
                {
                    pity++;
                    if (pity > result.maxPityObserved) result.maxPityObserved = pity;
                }
            }
            if (result.maxGapBetweenJackpots > cfg.pityThreshold) result.pityRespected = false;
            if (result.maxPityObserved >= cfg.pityThreshold) result.pityRespected = false;

            if (!result.NetSink) result.failures.Add("lucky.sim.faucet");
            if (!result.pityRespected) result.failures.Add("lucky.sim.pity");
            if (!result.allRewardsInTable) result.failures.Add("lucky.sim.table");
            if (result.consecutiveDuplicateJackpots != 0) result.failures.Add("lucky.sim.duplicate");
            result.passed = result.failures.Count == 0;
            return result;
        }
    }
}
