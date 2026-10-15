using System;
using System.IO;
using System.Linq;
using System.Text;
using Aqua.S4;
using Aqua.S5;
using UnityEditor;
using UnityEngine;

namespace Aqua.Editor
{
    public static class S5EconomyReportBuilder
    {
        public static void Build()
        {
            var db = JsonUtility.FromJson<S5EconomyDatabase>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S5/S5Economy.json").text);
            var s4 = JsonUtility.FromJson<S4BalanceDatabase>(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S4/S4Balance.json").text);
            foreach (var days in new[] {30,100})
            {
                var result = S5EconomySimulator.Run(db,s4,days,5001,1000);
                var stem=Path.GetFullPath("Evidence/S5_001_Economy_R3_"+days+"d_20261010");
                File.WriteAllText(stem+".json",JsonUtility.ToJson(result,true),new UTF8Encoding(false));
                var b=new StringBuilder("# S5-001 "+days+" 游戏日经济设计基线\n\n");
                b.AppendLine("状态："+(result.passed?"自动基线通过":"失败")+"；配置："+db.buildId+"；固定种子5001；每行为1000轮。\n");
                b.AppendLine("## 模型边界\n");
                b.AppendLine("- 四块地、三种普通作物+一种蓝图门槛特殊作物；本模拟种普通作物，特殊作物收益不用于支撑基础生存。成长按游戏日，整数种子/水/食物扣料。");
                b.AppendLine("- 一次打捞循环是正式 S1 场景 01/02/03 三个可刷新漂浮物各取一次，产出8木、4塑料、4金属、1纤维、1污染水、1罐头。每天2/3/5/8循环分别代表新手/正常/效率/囤积玩家；不是自动赠送，每次仍需航行、瞄准和3秒打捞。该行为量仍需人工计时校准。");
                b.AppendLine("- 每三天最多尝试一条 S4 已有有限路线，缺补给不领取；只计一次奖励，无区域刷新和风险奖励重复。路线战斗/驾驶及装备门槛在 S4 单独回归，本经济模型不代表人工区域通关。");
                b.AppendLine("- 初始16木/8塑料/6金属/4纤维/8罐头/8净水与保护装备是已有基地的准备状态，非新游戏自动发放。地块建设每块4木+2塑料+1纤维；每7日额外4木+2金属维护。基础净水必须1污染水+1木，食谱每次扣料。");
                b.AppendLine("- 饥饿/口渴每日35；首先加工蔬菜，再用罐头/净水补至65。金币购买种子、缺少的水/食物；不依靠NPC加成生存。未引入免费种子复制，留种会消耗一份作物。");
                b.AppendLine("- 每日收购预算20金币、购买12件与逐物品库存限制。价格0.75～1.35、买入1.25倍/出售0.55倍；种子/水/罐头只买，材料/作物只卖。无现实货币。");
                b.AppendLine("- 每种物品模拟库上限200，多余物资计入丢弃去向；这是假定的仓储策略，尚不代表实际所有箱子的容量。稀有材料/蓝图无法种植或购买；金币受每日预算与100000余额上限约束。");
                b.AppendLine("- 死亡只对本次携带4食物/4水扣半入持久回收箱，基地仓储保留；到达概率分行为设置。本基线未模拟回收路途费用，死亡净损失另见 S4 的补给回收模型。\n");
                b.AppendLine("|行为|期末金币|金币收入|金币支出|库存价值|待回收价值|作物食物占比|饥饿危险日|缺水危险日|守恒失败日|");
                b.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
                foreach(var p in result.profiles)b.AppendLine("|"+p.profileId+"|"+p.meanFinalCoins.ToString("0.00")+"|"+p.meanIncome.ToString("0.00")+"|"+p.meanExpense.ToString("0.00")+"|"+p.meanFinalInventory.ToString("0.00")+"|"+p.meanPendingRecovery.ToString("0.00")+"|"+(p.meanCropFoodShare*100).ToString("0.0")+"%|"+p.starvationDays+"|"+p.dehydrationDays+"|"+p.failedConservationDays+"|");
                b.AppendLine("\nJSON 保留每类第1轮的逐日收入、食品/净水消耗、制作与建设消耗、金币收支、死亡/回收、可支配库存及逐物品期末账。加工产物与市场采购是有来源的库存流入，不能误读为野外免费资源。");
                b.AppendLine("\n通过判据：正常行为无饥饿/缺水危险日；无负库存；全部流向守恒；所有行为有金币支出；不提供关键探索材料的无限种植/交易来源。它是可开工的保守设计基线，实机经济验收仍需按实际玩家记录回标。");
                File.WriteAllText(stem+".md",b.ToString(),new UTF8Encoding(false));
                Debug.Log("S5_001_REPORT days="+days+" passed="+result.passed);
                if(!result.passed)throw new InvalidOperationException(string.Join(",",result.failures));
            }
        }
    }
}
