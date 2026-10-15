using System;
using Aqua.S1;

namespace Aqua.S4
{
    /// <summary>适配现有 S1 背包；S4 掉落服务不直接依赖具体库存实现。</summary>
    public sealed class S4InventoryPortAdapter : IS4InventoryPort
    {
        private readonly IS1Inventory inventory;

        public S4InventoryPortAdapter(IS1Inventory inventory)
        {
            this.inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        }

        public int Count(string itemId) => inventory.Count(itemId);

        public bool TryAdd(string itemId, int quantity, out string error) =>
            inventory.TryAdd(itemId, quantity, out error);
    }
}
