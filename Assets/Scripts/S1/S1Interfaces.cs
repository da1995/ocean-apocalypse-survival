using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S1
{
    public interface IS1Inventory
    {
        float CurrentWeight { get; }
        float Capacity { get; }
        bool TryAdd(string itemId, int quantity, out string error);
        bool TryRemove(string itemId, int quantity, out string error);
        int Count(string itemId);
    }

    public interface IS1SurvivalState
    {
        S1VitalsSnapshot Vitals { get; }
        void Tick(float gameSeconds);
        bool TryConsume(string itemId, out string error);
        void ApplyDamage(float amount, string sourceId);
    }

    public interface IS1SalvageService
    {
        bool TryStartSalvage(string targetId, Vector3 origin, Vector3 facing, out string error);
        bool IsBusy { get; }
        event Action<S1SalvageResult> Completed;
    }

    public interface IS1ProductionService
    {
        bool TryBuild(string recipeId, Vector3 anchor, out string error);
        bool TryStartPurification(string purifierId, out string error);
        event Action<S1ProductionResult> Completed;
    }

    public interface IS1Clock
    {
        double GameSeconds { get; }
        bool IsNight { get; }
        float DayProgress { get; }
    }

    public interface IS1SaveService
    {
        S1SaveResult Save(S1SaveData data, string path = null);
        S1SaveResult Load(string path = null);
        S1SaveResult Delete(string path = null);
    }

    public readonly struct S1VitalsSnapshot
    {
        public readonly float Hp, Hunger, Thirst, Stamina, Temperature;
        public S1VitalsSnapshot(float hp, float hunger, float thirst, float stamina, float temperature)
        { Hp = hp; Hunger = hunger; Thirst = thirst; Stamina = stamina; Temperature = temperature; }
        public S1VitalsSnapshot(S1VitalsData data)
            : this(data.hp, data.hunger, data.thirst, data.stamina, data.temperature) { }
    }

    public readonly struct S1SalvageResult
    {
        public readonly bool Succeeded;
        public readonly string Code, SceneId, TargetId;
        public readonly double GameSeconds;
        public readonly IReadOnlyList<S1InventoryEntry> Granted;
        public S1SalvageResult(bool succeeded, string code, string sceneId, string targetId,
            double gameSeconds, IReadOnlyList<S1InventoryEntry> granted)
        {
            Succeeded = succeeded; Code = code; SceneId = sceneId; TargetId = targetId; GameSeconds = gameSeconds;
            Granted = Copy(granted);
        }
        internal static IReadOnlyList<S1InventoryEntry> Copy(IReadOnlyList<S1InventoryEntry> source)
        {
            var result = new List<S1InventoryEntry>();
            if (source != null)
                foreach (var entry in source)
                    if (entry != null) result.Add(new S1InventoryEntry(entry.itemId, entry.quantity));
            return result.AsReadOnly();
        }
    }

    public readonly struct S1ProductionResult
    {
        public readonly bool Succeeded;
        public readonly string Code, SceneId, RecipeId, FacilityId;
        public readonly double GameSeconds;
        public readonly IReadOnlyList<S1InventoryEntry> Produced;
        public S1ProductionResult(bool succeeded, string code, string sceneId, string recipeId,
            string facilityId, double gameSeconds, IReadOnlyList<S1InventoryEntry> produced)
        {
            Succeeded = succeeded; Code = code; SceneId = sceneId; RecipeId = recipeId;
            FacilityId = facilityId; GameSeconds = gameSeconds; Produced = S1SalvageResult.Copy(produced);
        }
    }
}
