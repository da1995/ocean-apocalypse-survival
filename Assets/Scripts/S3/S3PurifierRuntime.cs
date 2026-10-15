using System;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    public sealed class S3PurifierRuntime
    {
        private const int MaxRequestedBatches = 9999;
        private readonly float batchDuration;

        public bool IsActive { get; private set; }
        public int RemainingBatches { get; private set; }
        public float RemainingSeconds { get; private set; }
        public float BatchDuration => batchDuration;
        public string Status { get; private set; } = "\u5df2\u505c\u6b62";

        public S3PurifierRuntime(float duration)
        {
            if (float.IsNaN(duration) || float.IsInfinity(duration) || duration <= 0f)
                throw new ArgumentOutOfRangeException(nameof(duration));
            batchDuration = duration;
        }

        public bool TryStart(int requestedBatches, bool operational, out string error)
        {
            error = null;
            if (IsActive)
            {
                error = "\u51c0\u6c34\u5668\u5df2\u5728\u81ea\u52a8\u751f\u4ea7\u4e2d";
                return false;
            }
            if (!operational)
            {
                error = "\u51c0\u6c34\u5668\u672a\u5b8c\u5de5\u3001\u65ad\u7535\u6216\u5df2\u635f\u574f";
                return false;
            }

            if (RemainingBatches > 0)
            {
                IsActive = true;
                Status = "\u81ea\u52a8\u751f\u4ea7\u5df2\u6062\u590d \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd";
                return true;
            }

            if (requestedBatches <= 0 || requestedBatches > MaxRequestedBatches)
            {
                error = "\u751f\u4ea7\u4efd\u6570\u5fc5\u987b\u662f 1-" + MaxRequestedBatches + " \u7684\u6574\u6570";
                return false;
            }

            RemainingBatches = requestedBatches;
            RemainingSeconds = 0f;
            IsActive = true;
            Status = "\u81ea\u52a8\u751f\u4ea7\u5df2\u542f\u52a8 \u00b7 \u5171 " + requestedBatches + " \u4efd";
            return true;
        }

        public void Stop()
        {
            if (!IsActive)
            {
                Status = RemainingBatches > 0 ? "\u5df2\u505c\u6b62 \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd" : "\u5df2\u505c\u6b62";
                return;
            }
            IsActive = false;
            Status = RemainingBatches > 0 ? "\u5df2\u505c\u6b62 \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd" : "\u5df2\u505c\u6b62";
        }

        public void Tick(float seconds, S1Inventory inventory, Func<bool> operational, S1RecipeDefinition recipe)
        {
            if (!IsActive || inventory == null || operational == null || recipe == null ||
                seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;

            var budget = seconds;
            var guard = 0;
            while (IsActive && RemainingBatches > 0 && guard++ < MaxRequestedBatches)
            {
                if (!operational())
                {
                    Status = "\u7b49\u5f85\u51c0\u6c34\u5668\u5c31\u7eea";
                    return;
                }

                if (RemainingSeconds <= 0.0001f)
                {
                    if (!inventory.CanExchange(recipe.inputs, recipe.outputs))
                    {
                        Status = WaitingStatus(inventory, recipe);
                        return;
                    }
                    RemainingSeconds = batchDuration;
                }

                if (budget <= 0f)
                {
                    Status = "\u81ea\u52a8\u751f\u4ea7\u4e2d \u00b7 " + RemainingBatches + " \u4efd \u00b7 " + RemainingSeconds.ToString("0.0") + " \u79d2";
                    return;
                }

                var step = Mathf.Min(RemainingSeconds, budget);
                RemainingSeconds -= step;
                budget -= step;
                if (RemainingSeconds > 0.0001f)
                {
                    Status = "\u81ea\u52a8\u751f\u4ea7\u4e2d \u00b7 " + RemainingBatches + " \u4efd \u00b7 " + RemainingSeconds.ToString("0.0") + " \u79d2";
                    return;
                }

                RemainingSeconds = 0f;
                if (!inventory.TryExchange(recipe.inputs, recipe.outputs, out var error))
                {
                    Status = WaitingStatus(error);
                    return;
                }

                RemainingBatches--;
                if (RemainingBatches <= 0)
                {
                    RemainingBatches = 0;
                    IsActive = false;
                    Status = "\u81ea\u52a8\u751f\u4ea7\u5b8c\u6210";
                    return;
                }

                Status = "\u5df2\u5b8c\u6210 1 \u4efd \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd";
            }
        }

        public S1BasePurifierData Capture() => new S1BasePurifierData
        {
            active = IsActive,
            remainingBatches = RemainingBatches,
            remainingSeconds = RemainingSeconds
        };

        public void Restore(S1BasePurifierData data)
        {
            if (data == null)
            {
                IsActive = false;
                RemainingBatches = 0;
                RemainingSeconds = 0f;
                Status = "\u5df2\u505c\u6b62";
                return;
            }

            RemainingBatches = Mathf.Clamp(data.remainingBatches, 0, MaxRequestedBatches);
            RemainingSeconds = Mathf.Clamp(data.remainingSeconds, 0f, batchDuration);
            IsActive = data.active && RemainingBatches > 0;
            Status = IsActive ? "\u81ea\u52a8\u751f\u4ea7\u4e2d \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd" :
                RemainingBatches > 0 ? "\u5df2\u505c\u6b62 \u00b7 \u5269\u4f59 " + RemainingBatches + " \u4efd" : "\u5df2\u505c\u6b62";
        }

        private static string WaitingStatus(S1Inventory inventory, S1RecipeDefinition recipe)
        {
            if (inventory.CanExchange(recipe.inputs, recipe.outputs)) return "\u7b49\u5f85\u751f\u4ea7";
            var missing = S1MaterialFeedback.Missing(inventory, recipe.inputs);
            return missing.Length > 0 ? missing : "等待背包空间";
        }

        private static string WaitingStatus(string error)
        {
            return error == "S1_INVENTORY_FULL" || error == "S1_INVENTORY_SLOTS_FULL" || error == "S1_STACK_LIMIT"
                ? "\u7b49\u5f85\u80cc\u5305\u7a7a\u95f4" : "\u7b49\u5f85\u6c61\u67d3\u6c34\u6216\u6728\u6750";
        }
    }
}
