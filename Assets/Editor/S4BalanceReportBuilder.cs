using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aqua.S4;
using UnityEditor;
using UnityEngine;

namespace Aqua.Editor
{
    public static class S4BalanceReportBuilder
    {
        public static void Build()
        {
            var db = Load<S4BalanceDatabase>("Assets/Data/S4/S4Balance.json");
            var errors = S4BalanceValidator.Validate(db, Load<S4RegionContentDatabase>("Assets/Data/S4/S4RegionContent.json"))
                .Concat(S4BalanceValidator.ValidateRewardSources(db, Load<S4RegionContentDatabase>("Assets/Data/S4/S4RegionContent.json"),
                    Load<S4ResourceNodeDatabase>("Assets/Resources/S4ResourceNodes.json"), Load<S4LootDatabase>("Assets/Resources/S4LootTables.json"))).ToArray();
            if (errors.Length != 0) throw new InvalidOperationException("S4_BALANCE_INVALID: " + string.Join(",", errors));
            var evidence = Path.GetFullPath(Path.Combine(Application.dataPath, "../Evidence"));
            Directory.CreateDirectory(evidence);
            foreach (var days in new[] { 30, 100 })
            {
                db.simulationDays = days;
                var result = S4EconomySimulator.Run(db, 41007, 1000);
                if (result.profiles.Any(x => x.maxConservationError >= 0.001f))
                    throw new InvalidOperationException("S4_LEDGER_CONSERVATION_FAILED");
                var stem = Path.Combine(evidence, "S4_007_EconomySimulation_R2_" + days + "d_20261010");
                File.WriteAllText(stem + ".json", JsonUtility.ToJson(result, true), new UTF8Encoding(false));
                File.WriteAllText(stem + ".md", Markdown(db, result), new UTF8Encoding(false));
                Debug.Log("S4_007_REPORT " + stem + " profiles=" + result.profiles.Length);
            }
        }

        private static T Load<T>(string path) => JsonUtility.FromJson<T>(
            AssetDatabase.LoadAssetAtPath<TextAsset>(path)?.text ?? throw new InvalidOperationException("Missing " + path));
        private static string F(float n) => n.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Markdown(S4BalanceDatabase db, S4EconomySimulationResult result)
        {
            var runtime = new S4BalanceRuntime(db);
            var b = new StringBuilder();
            b.AppendLine("# S4-007 " + result.days + " 游戏日数值模拟（R2）\n");
            b.AppendLine("配置：" + db.buildId + "；种子：" + result.seed + "；四类玩家各 " + result.runsPerProfile + " 次。\n");
            b.AppendLine("## 数据与假设\n");
            b.AppendLine("- 奖励逐物品交叉核对 8 个固定资源点和 9 个宝箱；装备门槛、区域内路线秒数、刷新次数也与内容表核对。BOSS 只解锁金箱，不另发同一奖励。");
            b.AppendLine("- 两个铁箱首次领取后经过 30×1440 秒可刷新一次。窗口是第 0～29 日或第 0～99 日，因此 30 日窗口不包含首日开箱的刷新，100 日包含。");
            b.AppendLine("- RU 是用途比较权重，非金币。弹药按 1 金属→6 发的替代成本计 0.333 RU/发。药品/稀有件还含恢复便利、解锁与稀缺溢价；不能据此推断市场套利。");
            b.AppendLine("- 路线秒数、撤退概率、死亡概率、碰撞船损和回收箱到达概率是设计假设；秒数按玩家在区域内绕行，不包含驶入入口。环境伤害为玩家危险提示，不等同船损。");
            b.AppendLine("- 准备物资是多个储物箱的远征储备，并非新游戏赠送，也非一个背包能装下。每趟只携带计划补给及备用 4 发弹药/2 个医疗包；返航后物资入库。");
            b.AppendLine("- 按需要消耗 35/日、罐头恢复20、净水恢复30向上取整准备补给；战斗补给保守地每次尝试全部扣除，失败不领取任何部分奖励。模型只比较远征，不计留在基地期间的生存/普通漂浮物收入。");
            b.AppendLine("- 船损累计到25后执行整数维修，2木料+1金属；剩余船损单独记录。路线解析表使用按25HP摊销的机会成本。维修专家折扣尚未纳入此保守基线。");
            b.AppendLine("- 死亡移入持久回收箱 floor(随身物品/2)，钩子、工具、雨衣保护，仓储不掉落。回收趟另扣补给与6分钟，只在成功到达时回库；模型暂不模拟回收途中再次死亡/载重限制。");
            b.AppendLine("- 总净收益=掉落收益−消耗；可支配净收益=期末可用库存−初始库存，总净收益还包括未取回箱内物资。每轮验证库存+回收箱=初始+掉落−消耗。\n");
            b.AppendLine("## 路线收益与返航成本\n");
            b.AppendLine("| 路线 | 区域内秒数 | 撤退率 | 死亡率 | 奖励RU | 补给/战斗/维修RU | 期望净RU* |");
            b.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
            foreach (var r in db.routes)
                b.AppendLine("| " + r.id + " | " + S4BalanceValidator.RouteSeconds(r) + " | " + F(r.failureChance * 100) + "% | " + F(r.deathChance * 100) + "% | " +
                    F(runtime.ExpectedGrossValue(r.id)) + " | " + F(runtime.ExpectedCostValue(r.id)) + " | " + F(runtime.ExpectedNetValue(r.id)) + " |");
            b.AppendLine("\n*首次成功领取的概率加权收益减计划成本，死亡对携带库存的影响在下表模拟，不对未领到的奖励重复扣半。\n");
            b.AppendLine("## 玩家与死亡回收\n");
            b.AppendLine("| 行为 | 完成路线 | 总净RU | 可支配净RU | 消耗RU | 死亡 | 回收趟 | 掉落RU | 回收率 | 箱内RU | 维修次 | 未修HP | 守恒误差上限 | 缺料轮次 |");
            b.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var p in result.profiles)
                b.AppendLine("| " + p.profileId + " | " + F(p.meanCompletedRoutes) + " | " + F(p.meanNetValue) + " | " + F(p.meanDisposableNetValue) + " | " +
                    F(p.meanCostValue) + " | " + F(p.meanDeaths) + " | " + F(p.meanRecoveryAttempts) + " | " + F(p.meanDroppedValue) + " | " + F(p.recoveryRate * 100) +
                    "% | " + F(p.meanPendingRecoveryValue) + " | " + F(p.meanRepairJobs) + " | " + F(p.meanOutstandingHullDamage) + " | " + p.maxConservationError.ToString("G4", CultureInfo.InvariantCulture) +
                    " | " + p.runsWithUnaffordableRoute + "/" + p.runs + " |");
            b.AppendLine("\n## 耗尽后的额外远征压力模型\n");
            b.AppendLine("假定首日已耗尽路线，仍盲目再去1/3/10次，每次付同样计划成本；这是错误重复行为的压力上界。正常策略会跳过耗尽路线。只有到达刷新时间且尚有次数的铁箱可产出，固定点/银金箱不再产出。\n");
            b.AppendLine("| 路线 | 窗口日 | 额外趟 | 最多刷新 | 期望新增RU | 成本RU | 净RU |");
            b.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
            foreach (var r in result.repeatScenarios)
                b.AppendLine("| " + r.routeId + " | " + r.horizonDays + " | " + r.extraExpeditions + " | " + r.oneTimeRefreshesAvailable + " | " +
                    F(r.expectedGrossValue) + " | " + F(r.expectedCostValue) + " | " + F(r.expectedNetValue) + " |");
            b.AppendLine("\n本报告是自动数值基线与漏洞核查，不等于人工黄金路径、实机成本校准或正式美术签收。");
            return b.ToString();
        }
    }
}
