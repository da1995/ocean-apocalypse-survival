using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aqua.S1
{
    public sealed class S1SalvageTarget : MonoBehaviour
    {
        [SerializeField] private string targetId = "salvage";
        [SerializeField] private S1Amount[] drops;
        [SerializeField] private bool guaranteePollutedWater;
        private bool claimed;

        public string TargetId => targetId;
        public bool Claimed => claimed;

        public void Configure(string id, S1Amount[] amounts, bool guarantee)
        {
            targetId = id;
            drops = amounts;
            guaranteePollutedWater = guarantee;
        }

        public bool TryClaim(S1GameManager manager)
        {
            if (claimed || manager == null) return false;
            var amounts = new List<S1Amount>();
            if (drops != null) amounts.AddRange(drops);
            if (guaranteePollutedWater && manager.SalvageCount == 0)
                amounts.Add(new S1Amount { itemId = "polluted_water", quantity = 1 });
            if (!manager.TryGrantSalvage(amounts)) return false;
            claimed = true;
            var renderer = GetComponent<Renderer>();
            if (renderer != null) renderer.enabled = false;
            return true;
        }
    }
}
