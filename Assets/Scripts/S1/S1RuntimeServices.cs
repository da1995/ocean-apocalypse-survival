using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using UnityEngine;

namespace Aqua.S1
{
    public sealed class S1ClockRuntime : IS1Clock
    {
        private readonly S1ConfigData config;
        public double GameSeconds { get; private set; }
        /// <summary>Manual environment inspection only. Not serialized and never changes Unity's time scale.</summary>
        public float InspectionRate { get; private set; } = 1f;
        public bool IsNight => GameSeconds % config.gameDaySeconds >= config.daySeconds;
        public float DayProgress => (float)(GameSeconds % config.gameDaySeconds / config.gameDaySeconds);
        public S1ClockRuntime(S1ConfigData config) { this.config = config; }
        public void Tick(float seconds) { if (seconds > 0 && !float.IsInfinity(seconds)) GameSeconds += (double)seconds * InspectionRate; }
        public void SetInspectionRate(float rate)
        {
            if (rate != 0f && rate != 1f && rate != 5f && rate != 20f)
                throw new ArgumentOutOfRangeException(nameof(rate));
            InspectionRate = rate;
        }
        public void Restore(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            GameSeconds = seconds;
            InspectionRate = 1f;
        }
    }

    public sealed class S1SurvivalRuntime : IS1SurvivalState
    {
        private readonly S1ConfigData config;
        private readonly S1Inventory inventory;
        private readonly Action<float, string> damaged;
        private readonly Func<bool> canAct;
        public Func<float> FoodRecoveryMultiplier { get; set; }
        public S1VitalsData Data { get; private set; }
        public S1VitalsSnapshot Vitals => new S1VitalsSnapshot(Data);
        public S1SurvivalRuntime(S1ConfigData config, S1Inventory inventory, Action<float, string> damaged, Func<bool> canAct = null)
        {
            this.config = config; this.inventory = inventory; this.damaged = damaged; this.canAct = canAct;
            Data = new S1VitalsData { hp = config.hpMax, hunger = config.hungerMax, thirst = config.thirstMax, stamina = config.staminaMax };
        }
        public void Restore(S1VitalsData data) => Data = new S1VitalsData
        { hp = data.hp, hunger = data.hunger, thirst = data.thirst, stamina = data.stamina, temperature = data.temperature };
        public void Tick(float seconds)
        {
            if (seconds <= 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            var drain = config.dailyDrain / config.gameDaySeconds * seconds;
            Data.hunger = Mathf.Max(0, Data.hunger - drain); Data.thirst = Mathf.Max(0, Data.thirst - drain);
            if (Data.hunger <= config.severeThreshold || Data.thirst <= config.severeThreshold)
                ApplyDamage(config.severeDamagePerMinute / 60f * seconds, "survival");
            if (S1StageOptions.OnlyS1)
            {
                var multiplier = Data.hunger <= config.dangerThreshold || Data.thirst <= config.dangerThreshold ? config.dangerStaminaMultiplier : 1f;
                Data.stamina = Mathf.Min(config.staminaMax, Data.stamina + config.recoveryPerSecond * multiplier * seconds);
            }
        }
        public bool TryConsume(string id, out string error)
        {
            error = null;
            if (canAct != null && !canAct()) { error = "INPUT_IGNORED_STATE"; return false; }
            var item = config.items.FirstOrDefault(x => x.id == id);
            if (item == null) { error = "S1_ITEM_UNKNOWN"; return false; }
            if (item.polluted) { error = "S1_POLLUTED_WATER_UNSAFE"; return false; }
            if (item.hpRestore <= 0 && item.hungerRestore <= 0 && item.thirstRestore <= 0) { error = "S1_ITEM_NOT_USABLE"; return false; }
            if (!inventory.TryRemove(id, 1, out error)) return false;
            Data.hp = Mathf.Min(config.hpMax, Data.hp + item.hpRestore);
            Data.hunger = Mathf.Min(config.hungerMax, Data.hunger + item.hungerRestore * (FoodRecoveryMultiplier?.Invoke() ?? 1f));
            Data.thirst = Mathf.Min(config.thirstMax, Data.thirst + item.thirstRestore);
            return true;
        }
        public void ApplyDamage(float amount, string sourceId)
        {
            if (amount <= 0 || float.IsNaN(amount) || float.IsInfinity(amount)) return;
            Data.hp = Mathf.Max(0, Data.hp - amount); damaged?.Invoke(amount, sourceId);
        }
    }

    public sealed class S1ProductionRuntime : IS1ProductionService
    {
        private readonly S1GameManager owner;
        private readonly S1ConfigData config;
        private readonly S1Inventory inventory;
        private S1ProductionState state = new S1ProductionState();
        public S1ProductionState State { get => owner.BaseExtension?.ProductionState ?? state; private set => state = value; }
        public event Action<S1ProductionResult> Completed;
        public event Action<S1ProductionResult> Processed;
        public S1ProductionRuntime(S1GameManager owner, S1ConfigData config, S1Inventory inventory)
        { this.owner = owner; this.config = config; this.inventory = inventory; }

        public bool TryBuild(string recipeId, Vector3 anchor, out string error)
        {
            if (owner.BaseExtension != null) return owner.BaseExtension.TryProduce(recipeId, out error);
            error = null;
            if (!owner.CanAct) { error = "INPUT_IGNORED_STATE"; return false; }
            if (State.active) { error = "S1_PRODUCTION_BUSY"; return false; }
            var recipe = config.recipes.FirstOrDefault(x => x.id == recipeId);
            if (recipe == null) { error = "S1_RECIPE_MISSING"; return false; }
            var facility = config.facilities.FirstOrDefault(x => x.recipeId == recipeId);
            if (facility != null)
            {
                if (owner.HasFacility(facility.id)) { error = "S1_FACILITY_EXISTS"; return false; }
                if (!Finite(anchor) || (anchor - facility.localAnchor).sqrMagnitude > 0.0001f ||
                    FlatDistance(owner.Player.Position, anchor) > config.buildInteractionRadius)
                { error = "S1_INVALID_ANCHOR"; return false; }
                anchor = facility.localAnchor;
            }
            else
            {
                if (!owner.IsNearFacility(recipe.requiredFacility)) { error = "S1_FACILITY_OUT_OF_RANGE"; return false; }
                anchor = config.facilities.First(x => x.id == recipe.requiredFacility).localAnchor;
                if (recipeId == "basic_tool" && inventory.Count("basic_tool") > 0) { error = "S1_TOOL_EXISTS"; return false; }
            }
            if (!inventory.TryExchange(recipe.inputs, null, out error)) return false;
            State = new S1ProductionState
            {
                active = true, productionId = recipe.id, remainingSeconds = recipe.productionSeconds,
                facilityId = recipe.requiredFacility, anchor = anchor, readyToClaim = false
            };
            if (recipe.productionSeconds <= 0) Tick(0);
            return true;
        }
        public bool TryStartPurification(string purifierId, out string error)
        {
            if (purifierId != "purifier_basic") { error = "S1_RECIPE_MISSING"; return false; }
            return TryBuild("clean_water_batch", Vector3.zero, out error);
        }
        public void Tick(float seconds)
        {
            if (owner.BaseExtension != null) { owner.BaseExtension.TickProduction(seconds); return; }
            if (!State.active || !owner.CanAct || seconds < 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            var wasReady = State.readyToClaim;
            State.remainingSeconds = Mathf.Max(0, State.remainingSeconds - seconds);
            State.readyToClaim = State.remainingSeconds <= 0;
            if (!State.readyToClaim) return;
            var recipe = config.recipes.First(x => x.id == State.productionId);
            var facility = config.facilities.FirstOrDefault(x => x.recipeId == recipe.id);
            if (!wasReady) Processed?.Invoke(new S1ProductionResult(true, "S1_PRODUCTION_READY", "S1Gameplay", recipe.id,
                facility?.id ?? recipe.requiredFacility, owner.GameSeconds, Array.Empty<S1InventoryEntry>()));
            if (facility != null ? FlatDistance(owner.Player.Position, State.anchor) > config.buildInteractionRadius : !owner.IsNearFacility(recipe.requiredFacility)) return;
            if (!inventory.TryExchange(null, recipe.outputs, out _)) return;
            var finished = State;
            if (facility != null) owner.CompleteFacility(facility.id, finished.anchor);
            State = new S1ProductionState();
            Completed?.Invoke(new S1ProductionResult(true, "OK", "S1Gameplay", recipe.id, facility?.id ?? recipe.requiredFacility,
                owner.GameSeconds, recipe.outputs.Select(x => new S1InventoryEntry(x.itemId, x.quantity)).ToList()));
        }
        public void Restore(S1ProductionState state) => State = new S1ProductionState
        { active = state.active, productionId = state.productionId, remainingSeconds = state.remainingSeconds,
          facilityId = state.facilityId, anchor = state.anchor, readyToClaim = state.readyToClaim };
        internal static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        internal static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsInfinity(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.y) && !float.IsNaN(p.z) && !float.IsInfinity(p.z);
    }

    public sealed class S1SalvageRuntime : IS1SalvageService
    {
        private readonly S1GameManager owner;
        private readonly S1ConfigData config;
        private S1SalvageTarget target;
        public float Remaining { get; private set; } = -1f;
        public string TargetId => target != null ? target.TargetId : string.Empty;
        public bool IsBusy => target != null;
        public event Action<S1SalvageResult> Completed;
        public S1SalvageRuntime(S1GameManager owner, S1ConfigData config) { this.owner = owner; this.config = config; }
        public static IEnumerable<S1SalvageTarget> Targets => Resources.FindObjectsOfTypeAll<S1SalvageTarget>()
            .Where(x => x != null && x.gameObject.scene.IsValid());
        public bool TryStartSalvage(string targetId, Vector3 origin, Vector3 facing, out string error)
        {
            error = null;
            if (!owner.CanAct) { error = "INPUT_IGNORED_STATE"; return false; }
            if (IsBusy) { error = "S1_TARGET_BUSY"; return false; }
            if (!S1ProductionRuntime.Finite(origin)) { error = "S1_ORIGIN_INVALID"; return false; }
            if (!S1ProductionRuntime.Finite(facing) || new Vector2(facing.x, facing.z).sqrMagnitude < 0.01f) { error = "S1_INVALID_DIRECTION"; return false; }
            if ((origin - owner.Player.Position).sqrMagnitude > 0.01f) { error = "S1_ORIGIN_INVALID"; return false; }
            var candidates = Targets.Where(x => string.IsNullOrEmpty(targetId) || x.TargetId == targetId)
                .Where(x => x.IsAvailable && InSight(x, origin, facing)).OrderBy(x => PlanarAngle(facing, x.transform.position - origin))
                .ThenBy(x => S1ProductionRuntime.FlatDistance(origin, x.transform.position)).ToArray();
            if (candidates.Length == 0) { error = "S1_TARGET_OUT_OF_RANGE"; return false; }
            target = candidates[0];
            if (!target.TryBeginClaim(owner)) { target = null; error = "S1_TARGET_BUSY"; return false; }
            Remaining = config.salvageDuration; return true;
        }
        private bool InSight(S1SalvageTarget candidate, Vector3 origin, Vector3 facing)
        {
            var delta = candidate.transform.position - origin; delta.y = 0; facing.y = 0;
            if (delta.magnitude > config.salvageRange || facing.sqrMagnitude < 0.01f ||
                Vector3.Angle(facing, delta) > config.salvageAimHalfAngle) return false;
            var start = origin + Vector3.up * 0.8f;
            var end = candidate.transform.position + Vector3.up * 0.8f;
            foreach (var hit in Physics.RaycastAll(start, (end - start).normalized, Vector3.Distance(start, end), ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            {
                if (hit.transform == owner.Player.transform || hit.transform.IsChildOf(owner.Player.transform)) continue;
                return hit.transform == candidate.transform || hit.transform.IsChildOf(candidate.transform);
            }
            return true;
        }
        private static float PlanarAngle(Vector3 facing, Vector3 delta)
        { facing.y = 0; delta.y = 0; return Vector3.Angle(facing, delta); }
        public void Tick(float seconds)
        {
            if (!IsBusy || seconds < 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            if (!owner.CanAct || S1ProductionRuntime.FlatDistance(owner.Player.Position, target.transform.position) > config.salvageRange)
            { Cancel(); return; }
            Remaining -= seconds;
            if (Remaining > 0) return;
            var completed = target; var before = owner.Inventory.ToEntries(); target = null; Remaining = -1;
            var success = completed.CompleteClaim(owner);
            var granted = owner.Inventory.ToEntries().Select(x => new S1InventoryEntry(x.itemId,
                x.quantity - (before.FirstOrDefault(y => y.itemId == x.itemId)?.quantity ?? 0))).Where(x => x.quantity > 0).ToList();
            Completed?.Invoke(new S1SalvageResult(success, success ? "OK" : "S1_INVENTORY_FULL", "S1Gameplay", completed.TargetId, owner.GameSeconds, granted));
        }
        public void Cancel() { if (target != null) target.CancelClaim(); target = null; Remaining = -1; }
    }

    public static class S1StageOptions
    {
        public static bool OnlyS1 => Environment.GetCommandLineArgs().Contains("-aquaStageS1");
    }
}
