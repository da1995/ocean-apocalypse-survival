using System.Collections.Generic;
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
        private Color originalColor;
        private bool highlightApplied;

        public string TargetId => targetId;
        public bool Claimed => claimed;
        public bool Busy => busy;
        public bool IsAvailable => !claimed && !busy && isActiveAndEnabled;
        public float RefreshRemaining => refreshRemaining;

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
            if (guaranteePollutedWater && manager.SalvageCount == 0)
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
            var renderer = GetComponent<Renderer>();
            if (renderer != null) renderer.enabled = false;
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
            if (!claimed || seconds <= 0f) return;
            refreshRemaining -= seconds;
            if (refreshRemaining > 0f) return;
            claimed = false;
            refreshRemaining = 0f;
            var renderer = GetComponent<Renderer>();
            if (renderer != null) renderer.enabled = true;
        }

        private void SetHighlight(bool value)
        {
            var renderer = GetComponent<Renderer>();
            if (renderer == null) return;
            if (value && !highlightApplied)
            {
                originalColor = renderer.material.color;
                renderer.material.color = new Color(0.55f, 0.90f, 0.82f);
                highlightApplied = true;
            }
            else if (!value && highlightApplied)
            {
                renderer.material.color = originalColor;
                highlightApplied = false;
            }
        }
    }
}
