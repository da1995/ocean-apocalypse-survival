using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S1
{
    public sealed class S1Inventory
    {
        private readonly Dictionary<string, int> items = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly S1ConfigData config;
        public float Capacity => config.inventoryCapacity;
        public float CurrentWeight => items.Sum(pair => pair.Value * Weight(pair.Key));
        public IReadOnlyDictionary<string, int> Items => items;

        public S1Inventory(S1ConfigData data) { config = data; }

        public int Count(string id) => string.IsNullOrWhiteSpace(id) ? 0 : (items.TryGetValue(id, out var count) ? count : 0);

        public bool TryAdd(string id, int quantity, out string error)
        {
            error = null;
            if (!TryDefinition(id, out var definition)) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (quantity <= 0) { error = "S1_ITEM_QUANTITY_INVALID"; return false; }
            if (Count(id) + quantity > definition.maxStack) { error = "S1_STACK_LIMIT"; return false; }
            if (CurrentWeight + definition.weight * quantity > Capacity + 0.0001f) { error = "S1_INVENTORY_FULL"; return false; }
            items[id] = Count(id) + quantity;
            return true;
        }

        public bool TryRemove(string id, int quantity, out string error)
        {
            error = null;
            if (!TryDefinition(id, out _)) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (quantity <= 0 || Count(id) < quantity) { error = "S1_ITEM_INSUFFICIENT"; return false; }
            var remaining = Count(id) - quantity;
            if (remaining == 0) items.Remove(id); else items[id] = remaining;
            return true;
        }

        public void Clear()
        {
            items.Clear();
        }

        public List<S1InventoryEntry> ToEntries()
        {
            return items.OrderBy(x => x.Key).Select(x => new S1InventoryEntry(x.Key, x.Value)).ToList();
        }

        public void Restore(IEnumerable<S1InventoryEntry> entries)
        {
            items.Clear();
            if (entries == null) return;
            foreach (var entry in entries)
            {
                if (entry == null || entry.quantity <= 0) continue;
                if (!TryAdd(entry.itemId, entry.quantity, out _))
                    throw new InvalidOperationException("S1 inventory restore rejected: " + entry.itemId);
            }
        }

        public float Weight(string id)
        {
            var definition = config.items.FirstOrDefault(x => x.id == id);
            return definition == null ? 0f : definition.weight;
        }

        private bool TryDefinition(string id, out S1ItemDefinition definition)
        {
            definition = config.items.FirstOrDefault(x => x.id == id);
            return definition != null;
        }
    }
}
