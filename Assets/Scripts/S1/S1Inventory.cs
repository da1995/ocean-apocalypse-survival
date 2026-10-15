using System;
using System.Collections.Generic;
using System.Linq;

namespace Aqua.S1
{
    public sealed class S1Inventory : IS1Inventory
    {
        private readonly Dictionary<string, int> items = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> testResources = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly S1ConfigData config;
        private float capacity;
        private readonly bool enforceWeightCapacity;
        private readonly bool enforceStackLimit;
        private readonly bool gridStacks;
        public const int BackpackStackSize = 99;
        public const int BackpackDisplaySlots = 100;
        private int slotCapacity;
        private bool allowOverCapacityForTest;
        public float Capacity => capacity;
        public static float BackpackWeightForSlots(int slots) => slots < 50 ? 50f : slots < 100 ? 100f : 300f;
        public int SlotCapacity => slotCapacity;
        public int UsedSlots => gridStacks ? items.Sum(pair => (int)(((long)pair.Value + 98) / 99)) : items.Count;
        public float MovementMultiplier => CurrentWeight <= Capacity ? 1f :
            Math.Max(0.2f, 1f - (CurrentWeight / Capacity - 1f) * 0.8f);
        public float CurrentWeight => items.Sum(pair => pair.Value * Weight(pair.Key));
        public IReadOnlyDictionary<string, int> Items => items;

        public S1Inventory(S1ConfigData data, float? capacityOverride = null, int? slotCapacityOverride = null,
            bool? enforceWeightOverride = null, bool enforceStackOverride = true, bool useGridStacks = false)
        {
            config = data ?? throw new ArgumentNullException(nameof(data));
            capacity = capacityOverride ?? data.inventoryCapacity;
            slotCapacity = slotCapacityOverride ?? data.inventorySlotCapacity;
            enforceWeightCapacity = enforceWeightOverride ?? true;
            enforceStackLimit = enforceStackOverride;
            gridStacks = useGridStacks;
            if (float.IsNaN(capacity) || float.IsInfinity(capacity) || capacity <= 0f)
                throw new ArgumentOutOfRangeException(nameof(capacityOverride));
            if (slotCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(slotCapacityOverride));
        }

        public int Count(string id) => string.IsNullOrWhiteSpace(id) ? 0 : (items.TryGetValue(id, out var count) ? count : 0);

        public bool TryAdd(string id, int quantity, out string error)
        {
            error = null;
            if (!TryDefinition(id, out var definition)) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (quantity <= 0) { error = "S1_ITEM_QUANTITY_INVALID"; return false; }
            if ((long)Count(id) + quantity > (enforceStackLimit && !gridStacks ? definition.maxStack : int.MaxValue))
            { error = "S1_STACK_LIMIT"; return false; }
            if (enforceWeightCapacity && !allowOverCapacityForTest &&
                (double)CurrentWeight + (double)definition.weight * quantity > Capacity + 0.0001d)
            { error = "S1_INVENTORY_FULL"; return false; }
            var slotsAfter = gridStacks ? (long)UsedSlots - ((long)Count(id) + 98) / 99 + ((long)Count(id) + quantity + 98) / 99 :
                UsedSlots + (items.ContainsKey(id) ? 0 : 1);
            if (slotsAfter > SlotCapacity) { error = "S1_INVENTORY_SLOTS_FULL"; return false; }
            items[id] = Count(id) + quantity;
            return true;
        }

        public bool TrySetSlotCapacity(int newCapacity, out string error)
        {
            error = null;
            if (newCapacity < UsedSlots || newCapacity < SlotCapacity || newCapacity > (gridStacks && enforceStackLimit ? 100 : 999))
            {
                error = "S1_SLOT_CAPACITY_INVALID";
                return false;
            }
            slotCapacity = newCapacity;
            return true;
        }

        public bool TrySetWeightCapacity(float newCapacity, out string error)
        {
            error = null;
            if (float.IsNaN(newCapacity) || float.IsInfinity(newCapacity) || newCapacity < Capacity)
            {
                error = "S1_WEIGHT_CAPACITY_INVALID";
                return false;
            }
            capacity = newCapacity;
            return true;
        }

        public bool TryRemove(string id, int quantity, out string error)
        {
            error = null;
            if (!TryDefinition(id, out _)) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (quantity <= 0 || Count(id) < quantity) { error = "S1_ITEM_INSUFFICIENT"; return false; }
            var remaining = Count(id) - quantity;
            if (testResources.TryGetValue(id, out var testCount))
            {
                var testRemaining = Math.Max(0, testCount - quantity);
                if (testRemaining == 0) testResources.Remove(id); else testResources[id] = testRemaining;
            }
            if (remaining == 0) items.Remove(id); else items[id] = remaining;
            return true;
        }

        public void Clear()
        {
            items.Clear();
            testResources.Clear();
        }

        public int FillForTest(IEnumerable<string> ids)
        {
            if (ids == null) return 0;
            var filled = 0;
            foreach (var id in ids.Distinct(StringComparer.Ordinal))
            {
                if (!TryDefinition(id, out var definition) || definition.maxStack <= 0) continue;
                var persistentCount = Count(id) - (testResources.TryGetValue(id, out var testCount) ? testCount : 0);
                items[id] = definition.maxStack;
                var bonus = definition.maxStack - persistentCount;
                if (bonus > 0) testResources[id] = bonus; else testResources.Remove(id);
                filled++;
            }
            if (filled > 0) allowOverCapacityForTest = true;
            return filled;
        }

        /// <summary>Validate the entire exchange on a copy before committing any item changes.</summary>
        public bool TryExchange(IEnumerable<S1Amount> inputs, IEnumerable<S1Amount> outputs, out string error)
        {
            var candidate = CloneCurrent();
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
            var sourceCandidate = CloneCurrent();
            var destinationCandidate = destination.CloneCurrent();
            var transferredTest = testResources.TryGetValue(itemId, out var testCount) ? Math.Min(testCount, quantity) : 0;
            if (!sourceCandidate.TryRemove(itemId, quantity, out error) ||
                !destinationCandidate.TryAdd(itemId, quantity, out error)) return false;
            if (transferredTest > 0)
                destinationCandidate.testResources[itemId] = (destinationCandidate.testResources.TryGetValue(itemId, out var existingTest) ? existingTest : 0) + transferredTest;
            Commit(sourceCandidate);
            destination.Commit(destinationCandidate);
            return true;
        }

        public List<S1InventoryEntry> ToEntries()
        {
            return items.OrderBy(x => x.Key).Select(x => new S1InventoryEntry(x.Key, x.Value)).ToList();
        }

        public List<S1InventoryEntry> ToPersistentEntries()
        {
            return items.OrderBy(entry => entry.Key).Select(entry => new S1InventoryEntry(entry.Key,
                entry.Value - (testResources.TryGetValue(entry.Key, out var bonus) ? bonus : 0)))
                .Where(entry => entry.quantity > 0).ToList();
        }

        public bool CanExchange(IEnumerable<S1Amount> inputs, IEnumerable<S1Amount> outputs)
        {
            return CloneCurrent().TryExchange(inputs, outputs, out _);
        }

        public bool TryExpandStorage(S1Inventory payment, int additionalSlots, IEnumerable<S1Amount> cost, out string error)
        {
            error = null;
            if (payment == null || ReferenceEquals(payment, this) || additionalSlots <= 0 ||
                (long)SlotCapacity + additionalSlots > 999)
            { error = "S1_SLOT_CAPACITY_INVALID"; return false; }
            if (!payment.TryExchange(cost, null, out error)) return false;
            slotCapacity += additionalSlots;
            return true;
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
            var candidate = new S1Inventory(config, Capacity, SlotCapacity, enforceWeightCapacity, enforceStackLimit, gridStacks);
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
            testResources.Clear();
            foreach (var entry in candidate.testResources) testResources.Add(entry.Key, entry.Value);
            allowOverCapacityForTest = candidate.allowOverCapacityForTest;
        }

        private S1Inventory CloneCurrent()
        {
            var candidate = new S1Inventory(config, Capacity, SlotCapacity, enforceWeightCapacity, enforceStackLimit, gridStacks) { allowOverCapacityForTest = allowOverCapacityForTest };
            foreach (var entry in items) candidate.items.Add(entry.Key, entry.Value);
            foreach (var entry in testResources) candidate.testResources.Add(entry.Key, entry.Value);
            return candidate;
        }

        public float Weight(string id)
        {
            var definition = config.items?.FirstOrDefault(x => x != null && x.id == id);
            return definition == null ? 0f : definition.weight;
        }
        public List<S1InventoryEntry> ToBackpackSlots()
        {
            var slots = new List<S1InventoryEntry>();
            foreach (var item in items.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                for (var remaining = item.Value; remaining > 0; remaining -= Math.Min(99, remaining))
                    slots.Add(new S1InventoryEntry(item.Key, Math.Min(99, remaining)));
            return slots;
        }

        private bool TryDefinition(string id, out S1ItemDefinition definition)
        {
            definition = string.IsNullOrWhiteSpace(id) ? null : config.items?.FirstOrDefault(x => x != null && x.id == id);
            return definition != null;
        }
    }
}
