using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.Data
{
    [Serializable]
    public sealed class S0SampleAttribute
    {
        public string statId;
        public float current;
        public float maximum;
    }

    [Serializable]
    public sealed class S0SampleSnapshot
    {
        public Vector3 position;
        public double runtimeSeconds;
        public S0SampleAttribute[] attributes;
        public string testItemId;
        public int testItemQuantity;
    }

    /// <summary>Development-only data examples. No gameplay inventory or live world consumes this package.</summary>
    [Serializable]
    public sealed class S0SampleData
    {
        public int schemaVersion;
        public string buildId;
        public S0ItemDefinition[] items;
        public S0RecipeDefinition[] recipes;
        public S0PlayerStatDefinition[] playerStats;
        public S0EnemyDefinition[] enemies;
        public S0RegionDefinition[] regions;
        public S0DropDefinition[] drops;
        public S0BuildingDefinition[] buildings;
        public S0SampleSnapshot snapshot;
    }

    public static class S0SampleDataValidator
    {
        public static IReadOnlyList<string> Validate(S0SampleData data)
        {
            var errors = new List<string>();
            if (data == null) { errors.Add("sample.null"); return errors; }
            if (data.schemaVersion != 1) errors.Add("sample.version.unsupported");
            if (string.IsNullOrWhiteSpace(data.buildId)) errors.Add("sample.buildId.empty");
            Definitions(data.items, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "item", errors);
            Definitions(data.recipes, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "recipe", errors);
            Definitions(data.playerStats, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "stat", errors);
            Definitions(data.enemies, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "enemy", errors);
            Definitions(data.regions, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "region", errors);
            Definitions(data.drops, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "drop", errors);
            Definitions(data.buildings, x => x.id, x => x.schemaVersion, x => x.source, x => x.purpose, "building", errors);
            var state = data.snapshot;
            if (state == null) { errors.Add("sample.snapshot.missing"); return errors; }
            if (!Finite(state.position.x) || !Finite(state.position.y) || !Finite(state.position.z) ||
                double.IsNaN(state.runtimeSeconds) || double.IsInfinity(state.runtimeSeconds) || state.runtimeSeconds < 0d)
                errors.Add("sample.snapshot.numeric");
            if (string.IsNullOrWhiteSpace(state.testItemId) || state.testItemQuantity <= 0 ||
                data.items == null || !data.items.Any(x => x != null && x.id == state.testItemId))
                errors.Add("sample.snapshot.item.invalid");
            if (state.attributes == null || state.attributes.Length == 0)
                errors.Add("sample.attributes.missing");
            else
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var attribute in state.attributes)
                {
                    if (attribute == null || string.IsNullOrWhiteSpace(attribute.statId) || !ids.Add(attribute.statId) ||
                        data.playerStats == null || !data.playerStats.Any(x => x != null && x.id == attribute.statId))
                    { errors.Add("sample.attribute.reference.invalid"); continue; }
                    if (!Finite(attribute.current) || !Finite(attribute.maximum) || attribute.maximum <= 0f ||
                        attribute.current < 0f || attribute.current > attribute.maximum)
                        errors.Add("sample.attribute.value.invalid:" + attribute.statId);
                }
            }
            return errors;
        }

        private static void Definitions<T>(T[] values, Func<T, string> id, Func<T, int> version,
            Func<T, string> source, Func<T, string> purpose, string kind, List<string> errors) where T : class
        {
            if (values == null || values.Length == 0) { errors.Add("sample." + kind + ".missing"); return; }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                if (value == null) { errors.Add("sample." + kind + ".null"); continue; }
                if (string.IsNullOrWhiteSpace(id(value))) errors.Add("sample." + kind + ".id.empty");
                else if (!ids.Add(id(value))) errors.Add("sample." + kind + ".id.duplicate:" + id(value));
                if (version(value) != 1 || string.IsNullOrWhiteSpace(source(value)) || string.IsNullOrWhiteSpace(purpose(value)))
                    errors.Add("sample." + kind + ".metadata.invalid");
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
