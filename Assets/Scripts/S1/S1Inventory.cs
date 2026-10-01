using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S1
{
    public sealed class S1Inventory : IS1Inventory
    {
        private readonly Dictionary<string, int> items = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly S1ConfigData config;
        private readonly float capacity;
        public float Capacity => capacity;
        public float CurrentWeight => items.Sum(pair => pair.Value * Weight(pair.Key));
        public IReadOnlyDictionary<string, int> Items => items;

        public S1Inventory(S1ConfigData data, float? capacityOverride = null)
        {
            config = data ?? throw new ArgumentNullException(nameof(data));
            capacity = capacityOverride ?? data.inventoryCapacity;
            if (float.IsNaN(capacity) || float.IsInfinity(capacity) || capacity <= 0f)
                throw new ArgumentOutOfRangeException(nameof(capacityOverride));
        }

        public int Count(string id) => string.IsNullOrWhiteSpace(id) ? 0 : (items.TryGetValue(id, out var count) ? count : 0);

        public bool TryAdd(string id, int quantity, out string error)
        {
            error = null;
            if (!TryDefinition(id, out var definition)) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (quantity <= 0) { error = "S1_ITEM_QUANTITY_INVALID"; return false; }
            if ((long)Count(id) + quantity > definition.maxStack) { error = "S1_STACK_LIMIT"; return false; }
            if ((double)CurrentWeight + (double)definition.weight * quantity > Capacity + 0.0001d) { error = "S1_INVENTORY_FULL"; return false; }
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

        /// <summary>Validate the entire exchange on a copy before committing any item changes.</summary>
        public bool TryExchange(IEnumerable<S1Amount> inputs, IEnumerable<S1Amount> outputs, out string error)
        {
            var candidate = new S1Inventory(config, Capacity);
            if (!candidate.TryRestore(ToEntries(), out error)) return false;
            error = null;
            if (inputs != null)
                foreach (var amount in inputs)
                {
                    if (amount == null) { error = "S1_ITEM_QUANTITY_INVALID"; return false; }
                    if (!candidate.TryRemove(amount.itemId, amount.quantity, out error)) return false;
                }
            if (outputs != null)
                foreach (var amount in outputs)
                {
                    if (amount == null) { error = "S1_ITEM_QUANTITY_INVALID"; return false; }
                    if (!candidate.TryAdd(amount.itemId, amount.quantity, out error)) return false;
                }
            Commit(candidate);
            return true;
        }

        public bool TryTransferTo(S1Inventory destination, string itemId, int quantity, out string error)
        {
            error = null;
            if (destination == null || ReferenceEquals(this, destination)) { error = "S1_TRANSFER_TARGET_INVALID"; return false; }
            var sourceCandidate = new S1Inventory(config, Capacity);
            var destinationCandidate = new S1Inventory(destination.config, destination.Capacity);
            if (!sourceCandidate.TryRestore(ToEntries(), out error) ||
                !destinationCandidate.TryRestore(destination.ToEntries(), out error) ||
                !sourceCandidate.TryRemove(itemId, quantity, out error) ||
                !destinationCandidate.TryAdd(itemId, quantity, out error)) return false;
            Commit(sourceCandidate);
            destination.Commit(destinationCandidate);
            return true;
        }

        public List<S1InventoryEntry> ToEntries()
        {
            return items.OrderBy(x => x.Key).Select(x => new S1InventoryEntry(x.Key, x.Value)).ToList();
        }

        public void Restore(IEnumerable<S1InventoryEntry> entries)
        {
            if (!TryRestore(entries, out var error))
                throw new InvalidOperationException("S1 inventory restore rejected: " + error);
        }

        public bool TryRestore(IEnumerable<S1InventoryEntry> entries, out string error)
        {
            error = null;
            if (entries == null) { error = "S1_INVENTORY_ENTRIES_MISSING"; return false; }
            var candidate = new S1Inventory(config, Capacity);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry == null) { error = "S1_INVENTORY_ENTRY_INVALID"; return false; }
                if (!seen.Add(entry.itemId)) { error = "S1_INVENTORY_DUPLICATE_ITEM"; return false; }
                if (!candidate.TryAdd(entry.itemId, entry.quantity, out error)) return false;
            }
            Commit(candidate);
            return true;
        }

        private void Commit(S1Inventory candidate)
        {
            items.Clear();
            foreach (var entry in candidate.items) items.Add(entry.Key, entry.Value);
        }

        public float Weight(string id)
        {
            var definition = config.items?.FirstOrDefault(x => x != null && x.id == id);
            return definition == null ? 0f : definition.weight;
        }

        private bool TryDefinition(string id, out S1ItemDefinition definition)
        {
            definition = string.IsNullOrWhiteSpace(id) ? null : config.items?.FirstOrDefault(x => x != null && x.id == id);
            return definition != null;
        }
    }
}
