using Aqua.Core;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Aqua.Presentation
{
    /// <summary>
    /// Self-installing presentation layer. Scans each loaded scene and attaches billboard sprite
    /// skins / tiled ground textures to the graybox gameplay objects without touching gameplay,
    /// numbers, input, saves, collision or stage gates. Pure visual: colliders, transforms, ids and
    /// logic stay as-is; meshes are hidden via Renderer.forceRenderingOff (not .enabled) so gameplay
    /// visibility toggles keep working on the sprite.
    /// </summary>
    public sealed class AquaScenePresenter : MonoBehaviour
    {
        private const float ScanInterval = 0.3f;
        private static AquaScenePresenter instance;
        private float nextScan;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureInstance();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureInstance();

        private static void EnsureInstance()
        {
            if (instance != null) return;
            var go = new GameObject("~AquaScenePresenter");
            go.hideFlags = HideFlags.DontSave;
            instance = go.AddComponent<AquaScenePresenter>();
        }

        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private void Start() => Scan();

        private void Update()
        {
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + ScanInterval;
            Scan();
        }

        private void Scan()
        {
            SkinPlayer();
            SkinEnemies();
            SkinAmbushers();
            SkinFacilities();
            SkinSalvage();
            SkinCampfires();
            SkinNamed();
            SkinGround();
            SkinHud();
            SkinVision();
        }

        private static bool Mark(GameObject go)
        {
            if (go.GetComponent<AquaSkinMark>() != null) return false;
            go.AddComponent<AquaSkinMark>();
            return true;
        }

        private void SkinPlayer()
        {
            var player = FindFirstObjectByType<S0PlayerController>(FindObjectsInactive.Include);
            if (player == null || !Mark(player.gameObject)) return;
            player.gameObject.AddComponent<AquaEntitySkin>()
                .Configure("player", 1.7f, 0f, false);
        }

        private void SkinEnemies()
        {
            foreach (var enemy in FindObjectsByType<S1Enemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!Mark(enemy.gameObject)) continue;
                var probe = enemy;
                enemy.gameObject.AddComponent<AquaEntitySkin>()
                    .Configure("enemy_shark", 1.1f, 0.2f, false, () => probe.Health);
            }
        }

        private void SkinAmbushers()
        {
            foreach (var ambusher in FindObjectsByType<S2Ambusher>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!Mark(ambusher.gameObject)) continue;
                var probe = ambusher;
                ambusher.gameObject.AddComponent<AquaEntitySkin>()
                    .Configure("enemy_ambusher", 1.2f, 0.2f, false, () => probe.Health);
            }
        }

        private void SkinFacilities()
        {
            foreach (var facility in FindObjectsByType<S1Facility>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!Mark(facility.gameObject)) continue;
                facility.gameObject.AddComponent<AquaEntitySkin>()
                    .Configure("facility_" + facility.FacilityId, 1.3f, 0f, false);
            }
        }

        private void SkinSalvage()
        {
            foreach (var target in FindObjectsByType<S1SalvageTarget>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!Mark(target.gameObject)) continue;
                var probe = target;
                target.gameObject.AddComponent<AquaEntitySkin>()
                    .Configure(SalvageKey(target), 0.8f, 0f, false,
                        null, () => probe.Busy, AquaArt.Interact);
            }
        }

        private static string SalvageKey(S1SalvageTarget target)
        {
            var id = target.TargetId ?? string.Empty;
            var name = target.name;
            if (id.Contains("Ammo") || name.Contains("Ammo")) return "salvage_ammo";
            if (id.Contains("Medkit") || id.Contains("Medical") || name.Contains("Medkit") || name.Contains("Medical"))
                return "salvage_medkit";
            return "salvage";
        }

        private void SkinCampfires()
        {
            foreach (var fire in FindObjectsByType<S2Campfire>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!Mark(fire.gameObject)) continue;
                fire.gameObject.AddComponent<AquaEntitySkin>()
                    .Configure("campfire", 0.8f, 0f, false);
            }
        }

        private void SkinNamed()
        {
            SkinByName("S1_RecoveryCrate", "recovery_crate", 0.7f, 0f);
            SkinByName("S1_HalfSunkRepairBoat", "danger_boat", 2.4f, 0f);
            SkinByName("S0_Blocker", "blocker", 1f, 0f);
            SkinByName("S0_TestInteraction", "interaction", 1.2f, 0f);
            SkinPistol();
        }

        private static void SkinByName(string objectName, string spriteKey, float height, float foot)
        {
            var go = FindInactiveByName(objectName);
            if (go == null || !Mark(go)) return;
            go.AddComponent<AquaEntitySkin>().Configure(spriteKey, height, foot, false);
        }

        private void SkinPistol()
        {
            var player = FindFirstObjectByType<S0PlayerController>(FindObjectsInactive.Include);
            if (player == null) return;
            foreach (var child in player.GetComponentsInChildren<Transform>(true))
            {
                if (!child.name.Contains("Pistol")) continue;
                if (!Mark(child.gameObject)) continue;
                child.gameObject.AddComponent<AquaEntitySkin>().Configure("pistol", 0.35f, 0f, false);
            }
        }

        private void SkinGround()
        {
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var go = renderer.gameObject;
                var name = go.name;
                if (name.StartsWith("S1_Water") || name.StartsWith("S0_Water"))
                {
                    if (Mark(go)) go.AddComponent<AquaGroundSkin>().Configure("sea", 6f, Color.white);
                }
                else if (name.StartsWith("S1_RaftModule") || name.StartsWith("S1_Raft") ||
                         name.StartsWith("S0_RaftModule") || name.StartsWith("S0_Raft"))
                {
                    if (Mark(go)) go.AddComponent<AquaGroundSkin>().Configure("wood", 1f, Color.white);
                }
                else if (name.StartsWith("S1_Boundary") || name.StartsWith("S0_Boundary"))
                {
                    if (Mark(go)) renderer.forceRenderingOff = true;
                }
            }
        }

        private void SkinHud()
        {
            var s1Hud = FindFirstObjectByType<S1HudController>(FindObjectsInactive.Include);
            if (s1Hud != null && s1Hud.GetComponent<AquaHudCanvas>() == null)
            {
                s1Hud.gameObject.AddComponent<AquaHudCanvas>();
                Debug.Log("AQUA_PRESENT skinned_hud=S1");
            }

            var s0Hud = FindFirstObjectByType<Aqua.UI.S0HudController>(FindObjectsInactive.Include);
            if (s0Hud != null && s0Hud.GetComponent<AquaS0HudCanvas>() == null)
            {
                s0Hud.gameObject.AddComponent<AquaS0HudCanvas>();
                Debug.Log("AQUA_PRESENT skinned_hud=S0");
            }

            var s2 = FindFirstObjectByType<Aqua.S2.S2GameplayController>(FindObjectsInactive.Include);
            if (s2 != null && s2.GetComponent<AquaS2HudCanvas>() == null)
            {
                s2.gameObject.AddComponent<AquaS2HudCanvas>();
                Debug.Log("AQUA_PRESENT skinned_hud=S2");
            }
        }

        private void SkinVision()
        {
            var vision = FindFirstObjectByType<Aqua.S2.S2VisionController>(FindObjectsInactive.Include);
            if (vision != null && vision.GetComponent<AquaVisionCanvas>() == null)
            {
                vision.gameObject.AddComponent<AquaVisionCanvas>();
                Debug.Log("AQUA_PRESENT skinned_vision=S2");
            }
        }

        private static GameObject FindInactiveByName(string objectName)
        {
            foreach (var transform in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (transform.name == objectName) return transform.gameObject;
            return null;
        }
    }

    /// <summary>Marker so each object is skinned exactly once across repeated scans.</summary>
    public sealed class AquaSkinMark : MonoBehaviour { }
}
