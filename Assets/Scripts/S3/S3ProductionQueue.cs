using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    public sealed class S3ProductionQueue
    {
        private readonly S3RuntimeConfig config;
        private readonly List<S1BaseJobData> jobs = new List<S1BaseJobData>();
        private int nextId = 1;
        public IReadOnlyList<S1BaseJobData> Jobs => jobs;
        public string Status { get; private set; } = "队列空闲";
        public bool CanConstruct => jobs.Count == 0;
        public S3ProductionQueue(S3RuntimeConfig config) { this.config = config; }

        public bool EnqueueCraft(S1RecipeDefinition recipe, out string error)
        {
            error = null;
            if (recipe == null || jobs.Count >= config.queueLimit) { error = "制作队列已满或配方不存在"; return false; }
            if (recipe.outputs.Any(output => output.itemId == "basic_tool" || output.itemId == "raincoat") &&
                jobs.Any(job => job.recipeId == recipe.id)) { error = "唯一物品已在队列中"; return false; }
            jobs.Add(new S1BaseJobData { id = "S3_Job_" + nextId++, type = "Craft", recipeId = recipe.id,
                duration = recipe.productionSeconds, remaining = recipe.productionSeconds });
            return true;
        }

        public void EnqueueConstruction(S3PlacedModuleRecord module, float seconds)
        {
            if (!CanConstruct) throw new InvalidOperationException("S3_PRODUCTION_BUSY");
            module.IsComplete = false;
            jobs.Add(new S1BaseJobData { id = "S3_Job_" + nextId++, type = "Construction", moduleId = module.Id,
                duration = seconds, remaining = seconds, paid = true, inputs = module.ConstructionInputs.Select(input =>
                    new S1Amount { itemId = input.itemId, quantity = input.quantity }).ToList() });
        }

        public bool EnqueueRepair(S3PlacedModuleRecord target, IEnumerable<S1Amount> inputs, out string error)
        {
            error = null;
            if (!CanConstruct || target == null) { error = "队列忙或维修目标不存在"; return false; }
            jobs.Add(new S1BaseJobData { id = "S3_Job_" + nextId++, type = "Repair", moduleId = target.Id,
                duration = config.repairSeconds, remaining = config.repairSeconds, inputs = CopyAmounts(inputs) });
            return true;
        }

        public void Tick(float seconds, S1Inventory inventory, Func<S1BaseJobData, bool> operational,
            Func<string, S1RecipeDefinition> recipeLookup, Action<S1BaseJobData> complete)
        {
            if (seconds < 0 || float.IsNaN(seconds) || float.IsInfinity(seconds) || jobs.Count == 0) return;
            var job = jobs[0];
            if (!operational(job)) { Status = "设施断电、受损或不在交互范围 · 等待"; return; }
            var recipe = job.type == "Craft" ? recipeLookup(job.recipeId) : null;
            var inputs = job.type == "Craft" ? recipe?.inputs : job.inputs.ToArray();
            if (inputs == null) { Status = "配方缺失 · 请取消"; return; }
            if (!job.paid)
            {
                if (!inventory.TryExchange(inputs, null, out var error))
                { var missing = S1MaterialFeedback.Missing(inventory, inputs); Status = missing.Length > 0 ? missing : error; return; }
                job.inputs = CopyAmounts(inputs);
                job.paid = true;
            }
            job.remaining = Mathf.Max(0, job.remaining - seconds);
            Status = job.remaining > 0 ? "生产中 · " + job.remaining.ToString("0.0") + " 秒" : "待领取";
            if (job.remaining > 0) return;
            if (recipe != null && !inventory.TryExchange(null, recipe.outputs, out _)) { Status = "背包已满 · 等待领取"; return; }
            complete(job);
            jobs.RemoveAt(0);
            Status = jobs.Count == 0 ? "队列空闲" : "等待下一项";
        }

        public bool Cancel(string id, S1Inventory inventory, Action<S1BaseJobData> cancel, out string error)
        {
            error = null;
            var job = jobs.FirstOrDefault(candidate => candidate.id == id);
            if (job == null) { error = "任务不存在"; return false; }
            var refund = job.paid ? job.inputs.Select(input => new S1Amount { itemId = input.itemId,
                quantity = Mathf.FloorToInt(input.quantity * config.cancelRefundRate) }).Where(input => input.quantity > 0).ToArray()
                : Array.Empty<S1Amount>();
            if (!inventory.TryExchange(null, refund, out _)) { error = "背包无法容纳返还 · 未取消"; return false; }
            cancel(job);
            jobs.Remove(job);
            Status = "已取消 · 已扣材料返还 80%";
            return true;
        }

        public void Restore(IEnumerable<S1BaseJobData> source)
        {
            jobs.Clear();
            jobs.AddRange(source.Select(job => JsonUtility.FromJson<S1BaseJobData>(JsonUtility.ToJson(job))));
            nextId = jobs.Select(job => int.TryParse(job.id.Replace("S3_Job_", ""), out var number) ? number : 0).DefaultIfEmpty(0).Max() + 1;
        }

        public bool References(S3PlacedModuleRecord module, Func<string, S1RecipeDefinition> lookup) => jobs.Any(job =>
            job.moduleId == module.Id || (job.type == "Repair" && module.Kind == S3ModuleKind.RepairPoint) ||
            (job.type == "Craft" && lookup(job.recipeId)?.requiredFacility == S3RuntimeConfig.FacilityId(module.Kind)));
        private static List<S1Amount> CopyAmounts(IEnumerable<S1Amount> inputs) => inputs.Select(input =>
            new S1Amount { itemId = input.itemId, quantity = input.quantity }).ToList();
    }
}
