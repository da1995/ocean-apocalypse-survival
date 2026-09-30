using System.Collections.Generic;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>火堆设施标记：位置供体温恢复与视野光圈查询。</summary>
    public sealed class S2Campfire : MonoBehaviour
    {
        public static readonly List<S2Campfire> All = new List<S2Campfire>();

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);
    }
}
