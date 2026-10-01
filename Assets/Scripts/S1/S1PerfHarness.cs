using System;
using System.Collections;
using UnityEngine;

namespace Aqua.S1
{
    /// <summary>Opt-in standalone performance scenario; inactive during normal play and tests.</summary>
    public sealed class S1PerfHarness : MonoBehaviour
    {
        [SerializeField] private S1GameManager manager;
        private bool activeScenario;

        private IEnumerator Start()
        {
            if (!HasArgument("-aquaS1PerfScenario")) yield break;
            while (manager == null) { manager = FindFirstObjectByType<S1GameManager>(); yield return null; }
            yield return null;
            BuildScenario();
            activeScenario = true;
            Debug.Log("S1_PERF scenario=base+salvage+facilities+combat+night hp_refill=true mode=synthetic_stress");
        }

        private void Update()
        {
            // Only the explicit stress fixture refills HP: keep enemy attacks and survival systems
            // active throughout sampling instead of silently benchmarking a dead-player idle state.
            if (activeScenario && manager != null && !manager.IsDead)
                manager.Vitals.hp = S1ConfigRuntime.Current.hpMax;
        }

        private void BuildScenario()
        {
            for (var i = 0; i < 40; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "S1_Perf_Float_" + i;
                go.transform.position = new Vector3(-10f + (i % 10) * 2.0f, 0.35f, -5f + (i / 10) * 2.0f);
                go.transform.localScale = Vector3.one * 0.45f;
                // Runtime primitives otherwise use the incompatible built-in Standard shader in URP.
                var body = manager.Player.GetComponentInChildren<Renderer>();
                if (body != null) go.GetComponent<Renderer>().sharedMaterial = body.sharedMaterial;
                Destroy(go.GetComponent<Collider>());
                var target = go.AddComponent<S1SalvageTarget>();
                target.Configure(go.name, Array.Empty<S1Amount>(), false);
            }

            manager.Inventory.Clear();
            manager.TryGrantSalvage(new[]
            {
                new S1Amount { itemId = "wood", quantity = 6 },
                new S1Amount { itemId = "metal", quantity = 2 },
                new S1Amount { itemId = "plastic", quantity = 2 }
            });
            if (!manager.TryBuildNextFacility()) throw new InvalidOperationException(manager.Status);
            manager.AdvanceGameTimeForTest(30f);
            manager.TryGrantSalvage(new[]
            {
                new S1Amount { itemId = "wood", quantity = 4 },
                new S1Amount { itemId = "metal", quantity = 2 }
            });
            if (!manager.TryBuildNextFacility()) throw new InvalidOperationException(manager.Status);
            manager.AdvanceGameTimeForTest(30f);
            manager.TryGrantSalvage(new[]
            {
                new S1Amount { itemId = "wood", quantity = 6 },
                new S1Amount { itemId = "plastic", quantity = 4 }
            });
            if (!manager.TryBuildNextFacility()) throw new InvalidOperationException(manager.Status);
            manager.AdvanceGameTimeForTest(30f);
            manager.TryGrantSalvage(new[]
            {
                new S1Amount { itemId = "wood", quantity = 1 },
                new S1Amount { itemId = "metal", quantity = 1 },
                new S1Amount { itemId = "fiber", quantity = 1 }
            });
            if (!manager.TryCraftTool()) throw new InvalidOperationException(manager.Status);
            manager.AdvanceGameTimeForTest(30f);
            manager.SetGameSecondsForTest(850d);
            manager.SpawnEnemyForTest();
        }

        private static bool HasArgument(string value)
        {
            foreach (var arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, value, StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
