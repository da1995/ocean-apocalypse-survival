using System;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    [Serializable]
    public sealed class S3ModuleRecipe
    {
        public int kind;
        public float seconds;
        public S1Amount[] inputs;
    }

    [Serializable]
    public sealed class S3RuntimeConfig
    {
        public int queueLimit;
        public float cancelRefundRate;
        public float moveSpeed;
        public float collisionDamage;
        public float collisionCooldown;
        public float repairSeconds;
        public float repairAmount;
        public S1Amount[] repairInputs;
        public S3ModuleRecipe[] modules;

        public static S3RuntimeConfig Load()
        {
            var asset = Resources.Load<TextAsset>("S3Config");
            var config = asset != null ? JsonUtility.FromJson<S3RuntimeConfig>(asset.text) : null;
            Validate(config);
            return config;
        }

        public static void Validate(S3RuntimeConfig config)
        {
            var moduleKinds = new[] { S3ModuleKind.DeckPanel, S3ModuleKind.WallSegment, S3ModuleKind.Campfire, S3ModuleKind.Lighting, S3ModuleKind.RepairPoint };
            if (config == null || config.queueLimit != 8 || config.cancelRefundRate != 0.8f ||
                !Positive(config.moveSpeed) || !Positive(config.collisionDamage) || !Positive(config.collisionCooldown) ||
                !Positive(config.repairSeconds) || !Positive(config.repairAmount) || config.modules == null || config.modules.Length != 5 ||
                config.modules.Any(module => module == null || !moduleKinds.Contains((S3ModuleKind)module.kind)) ||
                config.modules.Select(module => module.kind).Distinct().Count() != 5 ||
                config.modules.Any(module => !Positive(module.seconds) || !ValidAmounts(module.inputs)) || !ValidAmounts(config.repairInputs))
                throw new InvalidOperationException("S3_CONFIG_INVALID");
        }

        public S1RecipeDefinition BuildRecipe(S3ModuleKind kind)
        {
            var id = FacilityId(kind);
            var existing = S1ConfigRuntime.Current.recipes.FirstOrDefault(recipe => recipe.id == id);
            if (existing != null) return existing;
            var module = modules.Single(recipe => recipe.kind == (int)kind);
            return new S1RecipeDefinition { id = "s3_build_" + (int)kind, inputs = module.inputs,
                productionSeconds = module.seconds, requiredFacility = "raft" };
        }

        public static string FacilityId(S3ModuleKind kind) => kind switch
        {
            S3ModuleKind.Storage => "storage_basic",
            S3ModuleKind.Purifier => "purifier_basic",
            S3ModuleKind.Workbench => "workbench_basic",
            _ => null
        };

        private static bool ValidAmounts(S1Amount[] amounts) => amounts != null && amounts.Length > 0 &&
            amounts.All(amount => amount != null && amount.quantity > 0 && S1ConfigRuntime.Current.items.Any(item => item.id == amount.itemId)) &&
            amounts.Select(amount => amount.itemId).Distinct().Count() == amounts.Length;
        private static bool Positive(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value > 0;
    }
}
