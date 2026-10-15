using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    public sealed class S3NpcRuntime
    {
        private readonly List<S1BaseNpcData> crew = new List<S1BaseNpcData>();
        public IReadOnlyList<S1BaseNpcData> Crew => crew;
        public float FoodRecoveryMultiplier => IsStationed("cook") ? 1.25f : 1f;
        public bool IsStationed(string id) => crew.Any(npc => npc.id == id && npc.stationed);
        private static readonly string[] Prototypes = { "repair_expert", "cook", "scout", "guard" };
        public static bool IsKnownPrototype(string id) => System.Array.IndexOf(Prototypes, id) >= 0;
        public static Vector3 RescuePosition(string id)
        {
            switch (id)
            {
                case "repair_expert": return new Vector3(5, 0.3f, 5);
                case "scout": return new Vector3(7, 0.3f, 9);
                case "guard": return new Vector3(11, 0.3f, 5);
                default: return new Vector3(9, 0.3f, 7); // cook
            }
        }
        public bool Recruit(string id, Vector3 playerPosition)
        {
            if (!Finite(playerPosition.x) || !Finite(playerPosition.y) || !Finite(playerPosition.z) ||
                !IsKnownPrototype(id) || crew.Any(npc => npc.id == id) ||
                Vector2.Distance(new Vector2(playerPosition.x, playerPosition.z), new Vector2(RescuePosition(id).x, RescuePosition(id).z)) > 3f) return false;
            crew.Add(new S1BaseNpcData { id = id, stationed = true });
            return true;
        }
        public void ToggleStation(string id) { var npc = crew.FirstOrDefault(candidate => candidate.id == id); if (npc != null) npc.stationed = !npc.stationed; }
        public void Restore(IEnumerable<S1BaseNpcData> source) { crew.Clear(); crew.AddRange(source.Select(npc => new S1BaseNpcData { id = npc.id, stationed = npc.stationed })); }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
