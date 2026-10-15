using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S1
{
    public interface IS1StorageContainerProvider
    {
        bool TryResolveStorageContainer(string requestedId, Vector3 position, out string id);
    }

    [Serializable]
    public sealed class S1StorageContainerData
    {
        public string id;
        public int slotCapacity = 25;
        public List<S1InventoryEntry> items = new List<S1InventoryEntry>();
    }

    public sealed partial class S1GameManager
    {
        private Dictionary<string, S1Inventory> containerStorages = new Dictionary<string, S1Inventory>(StringComparer.Ordinal);
        private string selectedStorageContainerId;
        public string StorageContainerId => selectedStorageContainerId;

        public void SynchronizeStorageContainers(IEnumerable<string> ids)
        {
            var live = ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            foreach (var id in live)
            {
                if (containerStorages.ContainsKey(id)) continue;
                // An old shared warehouse migrates once into the first stable box ID.
                var first = containerStorages.Count == 0;
                containerStorages[id] = first && storage != null ? storage :
                    new S1Inventory(Config, Config.storageCapacity, Config.storageSlotCapacity, false, false, true);
                if (first) selectedStorageContainerId = id;
            }
            foreach (var id in containerStorages.Keys.Where(id => !live.Contains(id) &&
                containerStorages[id].UsedSlots == 0).ToArray()) containerStorages.Remove(id);
            if (selectedStorageContainerId != null && !containerStorages.ContainsKey(selectedStorageContainerId))
                selectedStorageContainerId = containerStorages.Keys.OrderBy(id => id, StringComparer.Ordinal).FirstOrDefault();
            if (selectedStorageContainerId != null)
                storage = containerStorages[selectedStorageContainerId];
            else if (live.Length == 0 && storage?.UsedSlots == 0)
                storage = new S1Inventory(Config, Config.storageCapacity, Config.storageSlotCapacity, false, false, true);
            storageSlotCapacity = storage?.SlotCapacity ?? Config.storageSlotCapacity;
        }

        public long StoredItemCountForContainer(string id) => containerStorages.TryGetValue(id, out var contents)
            ? contents.ToEntries().Sum(item => (long)item.quantity) : 0;
        public int StorageLevelForContainer(string id)
        {
            var capacity = containerStorages.TryGetValue(id, out var contents) ? contents.SlotCapacity : Config.storageSlotCapacity;
            return capacity < 50 ? 1 : capacity < 100 ? 2 : 3;
        }

        private bool SelectStorageContainer(string requestedId)
        {
            if (BaseExtension is not IS1StorageContainerProvider provider) return IsNearFacility("storage_basic");
            if (!provider.TryResolveStorageContainer(requestedId, player.Position, out var id) ||
                !containerStorages.TryGetValue(id, out var contents)) return false;
            selectedStorageContainerId = id;
            storage = contents;
            storageSlotCapacity = storage.SlotCapacity;
            return true;
        }

        private bool EnsureStorageAccess()
        {
            if (BaseExtension is not IS1StorageContainerProvider provider) return IsNearFacility("storage_basic");
            if (selectedStorageContainerId == null) return SelectStorageContainer(null);
            return provider.TryResolveStorageContainer(selectedStorageContainerId, player.Position, out _);
        }

        private List<S1StorageContainerData> CaptureStorageContainers() => containerStorages.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new S1StorageContainerData { id = pair.Key, slotCapacity = pair.Value.SlotCapacity,
                items = pair.Value.ToPersistentEntries() }).ToList();
    }
}
