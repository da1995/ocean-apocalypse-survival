using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using UnityEngine;

namespace Aqua.S1
{
    public sealed class S1SalvageTarget : MonoBehaviour
    {
        [SerializeField] private string targetId = "salvage";
        [SerializeField] private S1Amount[] drops;
        [SerializeField] private bool guaranteePollutedWater;
        private bool claimed;
        private bool busy;
        private float refreshRemaining;
        private MaterialPropertyBlock originalProperties;
        private MaterialPropertyBlock highlightProperties;
        private bool highlightApplied;

        public string TargetId => targetId;
        public bool Claimed => claimed;
        public bool Busy => busy;
        public bool IsAvailable => !claimed && !busy && isActiveAndEnabled;
        public float RefreshRemaining => refreshRemaining;
        public string ContentsLabel
        {
            get
            {
                var amounts = (drops ?? System.Array.Empty<S1Amount>()).Where(amount => amount != null && amount.quantity > 0)
                    .Select(amount => AquaPlayerText.ItemName(amount.itemId) + "×" + amount.quantity).ToList();
                if (guaranteePollutedWater && !(drops ?? System.Array.Empty<S1Amount>()).Any(amount => amount?.itemId == "polluted_water"))
                    amounts.Add(AquaPlayerText.ItemName("polluted_water") + "×1");
                return amounts.Count == 0 ? "漂浮物" : string.Join(" · ", amounts);
            }
        }

        public S1SalvageState CaptureState() => new S1SalvageState { targetId = targetId, claimed = claimed, refreshRemaining = refreshRemaining };
        public void RestoreState(S1SalvageState state)
        {
            busy = false; claimed = state?.claimed ?? false; refreshRemaining = state?.refreshRemaining ?? 0f;
            SetHighlight(false); SetVisible(!claimed);
        }

        public void Configure(string id, S1Amount[] amounts, bool guarantee)
        {
            targetId = id;
            drops = amounts;
            guaranteePollutedWater = guarantee;
        }

        public bool TryBeginClaim(S1GameManager manager)
        {
            if (claimed || busy || manager == null || !isActiveAndEnabled) return false;
            busy = true;
            SetHighlight(true);
            return true;
        }

        public bool CompleteClaim(S1GameManager manager)
        {
            if (!busy || manager == null) return false;
            var amounts = new List<S1Amount>();
            if (drops != null) amounts.AddRange(drops);
            if (guaranteePollutedWater && !amounts.Exists(x => x.itemId == "polluted_water"))
                amounts.Add(new S1Amount { itemId = "polluted_water", quantity = 1 });
            if (!manager.TryGrantSalvage(amounts))
            {
                busy = false;
                SetHighlight(false);
                return false;
            }
            busy = false;
            claimed = true;
            refreshRemaining = S1ConfigRuntime.Current.salvageCooldown;
            SetHighlight(false);
            SetVisible(false);
            return true;
        }

        public void CancelClaim()
        {
            busy = false;
            SetHighlight(false);
        }

        private void Update() => TickRefresh(Time.deltaTime);

        public void TickRefresh(float seconds)
        {
            if (!claimed || seconds <= 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            refreshRemaining -= seconds;
            if (refreshRemaining > 0f) return;
            claimed = false;
            refreshRemaining = 0f;
            SetVisible(true);
        }

        private void SetVisible(bool visible)
        {
            // A collected crate must hide its child markings as well as its body.
            foreach (var renderer in GetComponentsInChildren<Renderer>(true)) renderer.enabled = visible;
        }

        private void SetHighlight(bool value)
        {
            var renderer = GetComponent<Renderer>();
            if (renderer == null) return;
            if (value && !highlightApplied)
            {
                originalProperties ??= new MaterialPropertyBlock();
                highlightProperties ??= new MaterialPropertyBlock();
                renderer.GetPropertyBlock(originalProperties);
                renderer.GetPropertyBlock(highlightProperties);
                var tint = new Color(0.55f, 0.90f, 0.82f);
                highlightProperties.SetColor("_BaseColor", tint);
                highlightProperties.SetColor("_Color", tint);
                renderer.SetPropertyBlock(highlightProperties);
                highlightApplied = true;
            }
            else if (!value && highlightApplied)
            {
                renderer.SetPropertyBlock(originalProperties);
                highlightApplied = false;
            }
        }
    }
}
