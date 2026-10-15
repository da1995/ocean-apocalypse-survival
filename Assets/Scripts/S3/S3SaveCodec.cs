using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Data;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;

namespace Aqua.S3
{
    public static class S3SaveCodec
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void RegisterValidator()
        {
            S1SaveService.BaseSaveValidator = Validate;
            S1SaveService.BaseSavePayloadValidator = ValidatePayload;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorValidator() => RegisterValidator();
#endif

        public static S2ConfigData S2Config => S2ConfigRuntime.Current ?? ReadS2Config();
        private static S2ConfigData ReadS2Config()
        {
            var asset = Resources.Load<S3ConfigAssets>("S3ConfigAssets")?.s2Config;
            return asset == null ? null : JsonUtility.FromJson<S2ConfigData>(asset.text);
        }

        public static S1RecipeDefinition LookupRecipe(string id)
        {
            var recipe = S1ConfigRuntime.Current?.recipes.FirstOrDefault(candidate => candidate.id == id) ??
                S2Config?.recipes.FirstOrDefault(candidate => candidate.id == id);
            if (recipe == null || (id != "ammo_pack" && id != "raincoat")) return recipe;
            return new S1RecipeDefinition { id = recipe.id, inputs = recipe.inputs, outputs = recipe.outputs,
                requiredFacility = recipe.requiredFacility, productionSeconds = id == "ammo_pack" ? 3f : 8f };
        }

        public static S1BaseWorldData Capture(S3ConstructionRuntime construction, S3ProductionQueue queue,
            S3NpcRuntime npcs, Vector3 position, float health, S3PurifierRuntime purifier = null) => new S1BaseWorldData
        {
            hullPosition = position, hullHealth = health,
            modules = construction.Modules.Select(ToData).ToList(),
            jobs = queue.Jobs.Select(job => JsonUtility.FromJson<S1BaseJobData>(JsonUtility.ToJson(job))).ToList(),
            npcs = npcs.Crew.Select(npc => new S1BaseNpcData { id = npc.id, stationed = npc.stationed }).ToList(),
            purifier = purifier == null ? new S1BasePurifierData() : purifier.Capture()
        };

        public static S1BaseModuleData ToData(S3PlacedModuleRecord module) => new S1BaseModuleData
        {
            id = module.Id, kind = (int)module.Kind, cell = module.AnchorCell, rotation = module.RotationQuarterTurns,
            edge = (int)module.WallEdge, core = module.IsCore, legacy = module.IsLegacy, complete = module.IsComplete,
            powered = module.Powered, health = module.Health,
            inputs = module.ConstructionInputs.Select(input => new S1Amount { itemId = input.itemId, quantity = input.quantity }).ToList()
        };

        public static S3PlacedModuleRecord ToRecord(S1BaseModuleData module) => new S3PlacedModuleRecord(module.id,
            (S3ModuleKind)module.kind, module.cell, module.rotation, (S3WallEdge)module.edge,
            module.inputs.Select(input => new S3MaterialAmount(input.itemId, input.quantity)), module.core, module.legacy, module.complete)
            { Health = module.health, Powered = module.powered };

        public static List<S1FacilityState> Facilities(S1BaseWorldData world) => world.modules
            .Where(module => module.complete && module.powered && module.health > 0 && S3RuntimeConfig.FacilityId((S3ModuleKind)module.kind) != null)
            .Select(module => new S1FacilityState { facilityId = S3RuntimeConfig.FacilityId((S3ModuleKind)module.kind), active = true,
                position = world.hullPosition + S3GridCoordinates.CellCenterLocal(module.cell) }).ToList();

        public static S1SaveData Migrate(S1SaveData source, S3RuntimeConfig config)
        {
            var data = JsonUtility.FromJson<S1SaveData>(JsonUtility.ToJson(source));
            if (data.schemaVersion == S1SaveService.BaseSchemaVersion)
            {
                EnsureLegacyCampfire(data);
                EnsurePurifierState(data);
                return data;
            }
            if (data.schemaVersion != S1SaveService.CurrentSchemaVersion) throw new InvalidOperationException("S3_MIGRATION_REQUIRES_S1_MIGRATION");
            var construction = new S3ConstructionRuntime();
            foreach (var facility in data.facilities.Where(facility => facility.active))
                if (!construction.TrySeedLegacyFacility(facility.facilityId, LegacyCell(facility.facilityId), null, out var error))
                    throw new InvalidOperationException(error);
            var world = new S1BaseWorldData { modules = construction.Modules.Select(ToData).ToList() };
            if (data.campfireBuilt)
                world.modules.Add(new S1BaseModuleData { id = "S3_Legacy_Campfire", kind = (int)S3ModuleKind.Campfire,
                    cell = new Vector2Int(0, 3), complete = true, legacy = true,
                    inputs = new List<S1Amount> { new S1Amount { itemId = "wood", quantity = (int)(S2Config?.campfire.costWood ?? 4) } } });
            if (data.production.active)
            {
                var recipe = LookupRecipe(data.production.productionId) ?? throw new InvalidOperationException("S3_MIGRATION_RECIPE");
                var job = new S1BaseJobData { id = "S3_Job_1", type = "Craft", recipeId = recipe.id, paid = true,
                    remaining = data.production.remainingSeconds, duration = recipe.productionSeconds,
                    inputs = recipe.inputs.Select(input => new S1Amount { itemId = input.itemId, quantity = input.quantity }).ToList() };
                if (recipe.requiredFacility == "raft")
                {
                    var kind = recipe.id == "purifier_basic" ? S3ModuleKind.Purifier : recipe.id == "workbench_basic" ? S3ModuleKind.Workbench : S3ModuleKind.Storage;
                    var module = new S1BaseModuleData { id = "S3_Module_1", kind = (int)kind, cell = LegacyCell(recipe.id), inputs = job.inputs };
                    world.modules.Add(module); job.type = "Construction"; job.moduleId = module.id; job.recipeId = null;
                }
                world.jobs.Add(job);
            }
            data.schemaVersion = S1SaveService.BaseSchemaVersion; data.baseWorld = world;
            data.production = new S1ProductionState(); data.facilities = Facilities(world);
            return data;
        }

        private static void EnsurePurifierState(S1SaveData data)
        {
            if (data?.baseWorld != null && data.baseWorld.purifier == null)
                data.baseWorld.purifier = new S1BasePurifierData();
        }

        private static void EnsureLegacyCampfire(S1SaveData data)
        {
            if (!data.campfireBuilt || data.baseWorld == null || data.baseWorld.modules == null ||
                data.baseWorld.modules.Any(module => module != null && module.kind == (int)S3ModuleKind.Campfire)) return;
            data.baseWorld.modules.Add(new S1BaseModuleData { id = "S3_Legacy_Campfire", kind = (int)S3ModuleKind.Campfire,
                cell = new Vector2Int(0, 3), complete = true, legacy = true,
                inputs = new List<S1Amount> { new S1Amount { itemId = "wood", quantity = (int)(S2Config?.campfire.costWood ?? 4) } } });
        }

        private static Vector2Int LegacyCell(string id) => id switch
        {
            "workbench_basic" => new Vector2Int(1, 2), "purifier_basic" => new Vector2Int(3, 2),
            "storage_basic" => new Vector2Int(3, 3), _ => throw new InvalidOperationException("S3_MIGRATION_FACILITY")
        };

        public static string Validate(S1SaveData data)
        {
            try
            {
                var config = S3RuntimeConfig.Load();
                var world = data.baseWorld;
                if (world == null || world.version != 1 || !Finite(world.hullPosition) || Mathf.Abs(world.hullPosition.y) > 0.0001f ||
                    !Range(world.hullHealth, 100) || world.modules == null || world.modules.Count < 4 || world.modules.Count > 256 ||
                    world.jobs == null || world.jobs.Count > config.queueLimit || world.npcs == null || world.npcs.Count > 4)
                    return "save.base.fields";
                if (world.npcs.Any(npc => npc == null || !S3NpcRuntime.IsKnownPrototype(npc.id)) ||
                    world.npcs.Select(npc => npc.id).Distinct().Count() != world.npcs.Count) return "save.base.npcs";
                var records = new List<S3PlacedModuleRecord>();
                var ids = new HashSet<string>();
                foreach (var module in world.modules)
                {
                    var moduleKind = module == null ? (S3ModuleKind)(-1) : (S3ModuleKind)module.kind;
                    if (module == null || string.IsNullOrWhiteSpace(module.id) || module.id.Length > 80 || !ids.Add(module.id) ||
                        module.kind < 0 || module.kind > 7 || !S3GridCoordinates.IsValidCell(module.cell) ||
                        module.rotation < 0 || module.rotation > 3 || module.edge < 0 || module.edge > 3 || !Range(module.health, 100) ||
                        module.inputs == null || !ValidCosts(module, config) ||
                        (moduleKind != S3ModuleKind.WallSegment && module.edge != (int)S3WallEdge.North) ||
                        (module.core && (moduleKind != S3ModuleKind.DeckPanel || !module.complete || !module.legacy)) ||
                        (module.legacy && !module.core && !IsLegalLegacyId(module.id, moduleKind)) ||
                        (!module.legacy && module.id == "S3_Legacy_Campfire")) return "save.base.module";
                    records.Add(ToRecord(module));
                }
                var core = records.Where(record => record.IsCore).ToArray();
                var seed = new S3ConstructionRuntime();
                if (core.Length != 4 || seed.Modules.Any(expected => !core.Any(record => record.Id == expected.Id &&
                    record.Kind == S3ModuleKind.DeckPanel && record.AnchorCell == expected.AnchorCell && record.RotationQuarterTurns == 0 && record.IsComplete)))
                    return "save.base.core";
                var pending = records.Where(record => !record.IsCore).OrderBy(record => record.Layer == S3ModuleLayer.Deck ? 0 : record.Layer == S3ModuleLayer.Facility ? 1 : 2).ToList();
                var accepted = core.ToList();
                while (pending.Count > 0)
                {
                    var candidate = S3ConstructionRuntime.FromRecords(accepted);
                    var next = pending.FirstOrDefault(record => candidate.ValidatePlacement(record.Kind, record.AnchorCell,
                        record.RotationQuarterTurns, record.WallEdge, default, false).IsValid);
                    if (next == null) return "save.base.layout";
                    accepted.Add(next); pending.Remove(next);
                }
                if (!S3ConstructionRuntime.FromRecords(records).ValidateLayout()) return "save.base.layout";
                var bounds = S0RuntimeConfig.Current;
                if (bounds == null || records.Where(record => record.Layer == S3ModuleLayer.Deck).SelectMany(record => record.OccupiedCells())
                    .Any(cell => { var position = world.hullPosition + S3GridCoordinates.CellCenterLocal(cell);
                        return world.oceanWorld ? !Aqua.Core.AquaOceanWorld.Contains(position, 0.5f) : position.x - 0.5f < bounds.minX || position.x + 0.5f > bounds.maxX ||
                            position.z - 0.5f < bounds.minZ || position.z + 0.5f > bounds.maxZ; })) return "save.base.bounds";
                if (data.production.active || data.production.readyToClaim) return "save.base.duplicate.production";
                var facilities = Facilities(world);
                if (data.facilities.Count != facilities.Count || facilities.Any(expected => !data.facilities.Any(actual =>
                    actual.facilityId == expected.facilityId && actual.active && Vector3.Distance(actual.position, expected.position) < 0.001f)))
                    return "save.base.facilities";
                return ValidateJobs(world, config);
            }
            catch (Exception) { return "save.base.invalid"; }
        }

        public static string ValidatePayload(string payload)
        {
            try
            {
                if (!TryGetObjectMember(payload, "baseWorld", out var world)) return "save.base.payload.world";
                string moduleError = null;
                if (!TryGetObjectMember(world, "modules", out var modules) ||
                    !ValidateObjectArray(modules, ValidateModulePayload, out moduleError))
                    return moduleError ?? "save.base.payload.modules";
                string jobError = null;
                if (!TryGetObjectMember(world, "jobs", out var jobs) ||
                    !ValidateObjectArray(jobs, ValidateJobPayload, out jobError))
                    return jobError ?? "save.base.payload.jobs";
                string npcError = null;
                if (!TryGetObjectMember(world, "npcs", out var npcs) ||
                    !ValidateObjectArray(npcs, ValidateNpcPayload, out npcError))
                    return npcError ?? "save.base.payload.npcs";
                return null;
            }
            catch (Exception)
            {
                return "save.base.payload";
            }
        }

        private static string ValidateModulePayload(string module)
        {
            if (!HasMembers(module, "id", "kind", "cell", "rotation", "edge", "core", "legacy", "complete",
                "powered", "health", "inputs")) return "save.base.payload.module.fields";
            if (!TryGetObjectMember(module, "cell", out var cell) || !HasMembers(cell, "x", "y"))
                return "save.base.payload.module.cell";
            if (!TryGetObjectMember(module, "inputs", out var inputs) || !ValidateAmountArray(inputs))
                return "save.base.payload.module.inputs";
            return null;
        }

        private static string ValidateJobPayload(string job)
        {
            if (!HasMembers(job, "id", "type", "recipeId", "moduleId", "remaining", "duration", "paid", "inputs"))
                return "save.base.payload.job.fields";
            if (!TryGetObjectMember(job, "inputs", out var inputs) || !ValidateAmountArray(inputs))
                return "save.base.payload.job.inputs";
            return null;
        }

        private static string ValidateNpcPayload(string npc)
        {
            return HasMembers(npc, "id", "stationed") ? null : "save.base.payload.npc.fields";
        }

        private static bool ValidateAmountArray(string array)
        {
            return ValidateObjectArray(array, amount => HasMembers(amount, "itemId", "quantity") ? null : "save.base.payload.amount.fields",
                out _);
        }

        private static bool ValidateObjectArray(string array, Func<string, string> validator, out string error)
        {
            error = null;
            if (!TryGetArrayElements(array, out var elements)) return false;
            foreach (var element in elements)
            {
                error = validator(element);
                if (!string.IsNullOrWhiteSpace(error)) return false;
            }
            return true;
        }

        private static bool HasMembers(string json, params string[] names)
        {
            return names.All(name => TryGetObjectMember(json, name, out _));
        }

        private static bool TryGetObjectMember(string json, string memberName, out string value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            var index = SkipWhitespace(json, 0);
            if (index >= json.Length || json[index] != '{') return false;
            index++;
            while (index < json.Length)
            {
                index = SkipWhitespace(json, index);
                if (index >= json.Length || json[index] == '}') return false;
                if (json[index] != '"') return false;
                var keyStart = index + 1;
                index = SkipString(json, index);
                if (index < 0) return false;
                var key = json.Substring(keyStart, index - keyStart);
                index = SkipWhitespace(json, index + 1);
                if (index >= json.Length || json[index] != ':') return false;
                var valueStart = SkipWhitespace(json, index + 1);
                var valueEnd = FindValueEnd(json, valueStart);
                if (valueEnd < 0) return false;
                if (key == memberName)
                {
                    value = json.Substring(valueStart, valueEnd - valueStart);
                    return true;
                }
                index = SkipWhitespace(json, valueEnd);
                if (index < json.Length && json[index] == ',') { index++; continue; }
                if (index < json.Length && json[index] == '}') return false;
                return false;
            }
            return false;
        }

        private static bool TryGetArrayElements(string json, out List<string> elements)
        {
            elements = new List<string>();
            if (string.IsNullOrWhiteSpace(json)) return false;
            var index = SkipWhitespace(json, 0);
            if (index >= json.Length || json[index] != '[') return false;
            index++;
            while (index < json.Length)
            {
                index = SkipWhitespace(json, index);
                if (index >= json.Length) return false;
                if (json[index] == ']') return true;
                if (json[index] != '{') return false;
                var valueEnd = FindContainerEnd(json, index);
                if (valueEnd < 0) return false;
                elements.Add(json.Substring(index, valueEnd - index));
                index = SkipWhitespace(json, valueEnd);
                if (index < json.Length && json[index] == ',') { index++; continue; }
                if (index < json.Length && json[index] == ']') return true;
                return false;
            }
            return false;
        }

        private static int FindValueEnd(string json, int start)
        {
            if (start >= json.Length) return -1;
            if (json[start] == '"')
            {
                var end = SkipString(json, start);
                return end < 0 ? -1 : end + 1;
            }
            if (json[start] == '{' || json[start] == '[') return FindContainerEnd(json, start);
            var index = start;
            while (index < json.Length && json[index] != ',' && json[index] != '}' && json[index] != ']') index++;
            return index == start ? -1 : index;
        }

        private static int FindContainerEnd(string json, int start)
        {
            var depth = 0;
            for (var index = start; index < json.Length; index++)
            {
                if (json[index] == '"')
                {
                    index = SkipString(json, index);
                    if (index < 0) return -1;
                    continue;
                }
                if (json[index] == '{' || json[index] == '[') depth++;
                else if (json[index] == '}' || json[index] == ']')
                {
                    depth--;
                    if (depth == 0) return index + 1;
                    if (depth < 0) return -1;
                }
            }
            return -1;
        }

        private static int SkipString(string json, int start)
        {
            for (var index = start + 1; index < json.Length; index++)
            {
                if (json[index] == '\\') { index++; continue; }
                if (json[index] == '"') return index;
            }
            return -1;
        }

        private static int SkipWhitespace(string json, int index)
        {
            while (index < json.Length && char.IsWhiteSpace(json[index])) index++;
            return index;
        }

        private static string ValidateJobs(S1BaseWorldData world, S3RuntimeConfig config)
        {
            var ids = new HashSet<string>();
            for (var index = 0; index < world.jobs.Count; index++)
            {
                var job = world.jobs[index];
                if (job == null || string.IsNullOrWhiteSpace(job.id) || job.id.Length > 80 || !ids.Add(job.id) ||
                    !Finite(job.duration) || job.duration <= 0 || !Range(job.remaining, job.duration) || job.inputs == null ||
                    (index > 0 && job.paid) || (!job.paid && job.remaining != job.duration)) return "save.base.job";
                var module = world.modules.FirstOrDefault(candidate => candidate.id == job.moduleId);
                if (job.type == "Construction")
                {
                    if (index != 0 || !job.paid || module == null || module.core || module.complete || !string.IsNullOrEmpty(job.recipeId) ||
                        job.duration != config.BuildRecipe((S3ModuleKind)module.kind).productionSeconds || !SameAmounts(job.inputs, module.inputs))
                        return "save.base.construction";
                }
                else if (job.type == "Craft")
                {
                    var recipe = LookupRecipe(job.recipeId);
                    if (recipe == null || recipe.requiredFacility == "raft" || !string.IsNullOrEmpty(job.moduleId) ||
                        job.duration != recipe.productionSeconds || (job.paid ? !SameAmounts(job.inputs, recipe.inputs) : job.inputs.Count != 0) ||
                        !world.modules.Any(candidate => candidate.complete && S3RuntimeConfig.FacilityId((S3ModuleKind)candidate.kind) == recipe.requiredFacility))
                        return "save.base.craft";
                    if ((recipe.outputs.Any(output => output.itemId == "basic_tool" || output.itemId == "raincoat")) &&
                        world.jobs.Count(candidate => candidate.recipeId == job.recipeId) > 1) return "save.base.unique";
                }
                else if (job.type == "Repair")
                {
                    var reduced = config.repairInputs.Select(input => new S1Amount { itemId = input.itemId,
                        quantity = input.itemId == "wood" ? input.quantity - 1 : input.quantity });
                    if (index != 0 || module == null || !module.complete || !string.IsNullOrEmpty(job.recipeId) ||
                        job.duration != config.repairSeconds || (!SameAmounts(job.inputs, config.repairInputs) && !SameAmounts(job.inputs, reduced)) ||
                        !world.modules.Any(candidate => candidate.kind == (int)S3ModuleKind.RepairPoint && candidate.complete)) return "save.base.repair";
                }
                else return "save.base.job.type";
            }
            if (world.modules.Any(module => !module.complete && world.jobs.Count(job => job.type == "Construction" && job.moduleId == module.id) != 1))
                return "save.base.orphan";
            return null;
        }

        private static bool ValidCosts(S1BaseModuleData module, S3RuntimeConfig config)
        {
            var expected = config.BuildRecipe((S3ModuleKind)module.kind).inputs;
            if (module.legacy && module.kind == (int)S3ModuleKind.Campfire)
                expected = new[] { new S1Amount { itemId = "wood", quantity = (int)(S2Config?.campfire.costWood ?? 4) } };
            return SameAmounts(module.inputs, expected);
        }

        private static bool IsLegalLegacyId(string id, S3ModuleKind kind)
        {
            return (id == "storage_basic" && kind == S3ModuleKind.Storage) ||
                (id == "purifier_basic" && kind == S3ModuleKind.Purifier) ||
                (id == "workbench_basic" && kind == S3ModuleKind.Workbench) ||
                (id == "S3_Legacy_Campfire" && kind == S3ModuleKind.Campfire);
        }

        private static bool SameAmounts(IEnumerable<S1Amount> actual, IEnumerable<S1Amount> expected)
        {
            var amounts = actual?.ToArray(); var required = expected?.ToArray();
            return amounts != null && required != null && amounts.Length == required.Length &&
                amounts.All(amount => amount != null && amount.quantity > 0) &&
                amounts.Select(amount => amount.itemId).Distinct().Count() == amounts.Length &&
                required.All(input => amounts.Any(amount => amount.itemId == input.itemId && amount.quantity == input.quantity));
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool Range(float value, float maximum) => Finite(value) && value >= 0 && value <= maximum;
    }
}
