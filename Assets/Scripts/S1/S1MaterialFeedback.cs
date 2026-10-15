using System.Collections.Generic;
using System.Linq;
using Aqua.Core;

namespace Aqua.S1
{
    public static class S1MaterialFeedback
    {
        public static string Missing(S1Inventory inventory, IEnumerable<S1Amount> costs)
        {
            if (inventory == null || costs == null) return string.Empty;
            var missing = costs.Where(x => x != null).GroupBy(x => x.itemId).Select(group =>
                new { Id = group.Key, Required = group.Sum(x => (long)x.quantity) })
                .Where(x => inventory.Count(x.Id) < x.Required)
                .Select(x => AquaPlayerText.ItemName(x.Id) + " 缺 " + (x.Required - inventory.Count(x.Id)) +
                    "（" + inventory.Count(x.Id) + "/" + x.Required + "）");
            var detail = string.Join("、", missing);
            return detail.Length == 0 ? string.Empty : "材料不足：" + detail;
        }
    }
}
