using System.Collections.Generic;
using Aqua.Core;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using UnityEngine;
using System.Linq;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

namespace Aqua.Presentation
{
    /// <summary>
    /// Self-installing presentation layer. Scans each loaded scene and attaches billboard sprite
    /// skins / tiled ground textures to the graybox gameplay objects without touching gameplay,
    /// numbers, input, saves, collision or stage gates. Pure visual: colliders, transforms, ids and
    /// logic stay as-is; meshes are hidden via Renderer.forceRenderingOff (not .enabled) so gameplay
    /// visibility toggles keep working on the sprite.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class AquaScenePresenter : MonoBehaviour
    {
        private const float ScanInterval = 0.1f;
        private static AquaScenePresenter instance;
        private float nextScan;
        private readonly HashSet<MeshRenderer> preparedMeshes = new();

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
            RenderPipelineManager.beginCameraRendering += PrepareForCamera;
            Camera.onPreCull += PrepareForCamera;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= PrepareForCamera;
            Camera.onPreCull -= PrepareForCamera;
            if (instance == this) instance = null;
        }

        private void LateUpdate() => PrepareScene();

        private void PrepareForCamera(ScriptableRenderContext context, Camera camera) => PrepareForCamera(camera);

        private void PrepareForCamera(Camera camera)
        {
            if (camera == Camera.main) PrepareScene();
        }

        private void PrepareScene()
        {
            var renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var refresh = Time.unscaledTime >= nextScan;
            if (!refresh)
                foreach (var renderer in renderers)
                    if (!preparedMeshes.Contains(renderer)) { refresh = true; break; }
            if (!refresh) return;
            nextScan = Time.unscaledTime + ScanInterval;
            Scan();
            preparedMeshes.RemoveWhere(renderer => renderer == null);
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                preparedMeshes.Add(renderer);
        }

        private void Scan()
        {
            UpdateMarketTraderVisual();
            UpdateS4ChestVisuals();
            SkinS3Npcs();
            SkinPlayer();
            SkinEnemies();
            SkinAmbushers();
            SkinFacilities();
            SkinSalvage();
            SkinCampfires();
            SkinModules();
            SkinNamed();
            SkinGround();
            SkinRegions();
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
            if (player == null) return;
            var skin = player.GetComponent<AquaEntitySkin>();
            if (skin == null)
            {
                if (!Mark(player.gameObject)) return;
                skin = player.gameObject.AddComponent<AquaEntitySkin>();
                skin.Configure("player_idle", 1.7f, 0f, false);
            }
            var manager = FindFirstObjectByType<S1GameManager>(FindObjectsInactive.Include);
            var presentation = player.GetComponent<AquaPlayerPresentation>();
            if (presentation == null) presentation = player.gameObject.AddComponent<AquaPlayerPresentation>();
            presentation.Configure(manager, skin);
            var moving = player.GetComponent<CharacterController>()?.velocity.sqrMagnitude > 0.04f;
            var key = moving
                ? (Mathf.FloorToInt(Time.time / 0.22f) % 2 == 0 ? "player_walk_a" : "player_walk_b")
                : "player_idle";
            skin.SetSpriteKey(key);
        }

        private void SkinS3Npcs()
        {
            foreach (var transform in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                const string prefix = "S3_TECH_GRAYBOX_NPC_";
                if (!transform.name.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
                var id = transform.name.Substring(prefix.Length);
                var owner = FindFirstObjectByType<S3BuildController>(FindObjectsInactive.Include);
                var crew = owner?.Npcs?.Crew
                    .FirstOrDefault(npc => npc.id == id);
                var pose = crew != null && crew.stationed ? "work" : "idle";
                var key = id == "market_trader" ? "npc_market_trader_idle" : "npc_" + id + "_" + pose;
                var skin = transform.GetComponent<AquaEntitySkin>();
                if (skin == null)
                {
                    if (!Mark(transform.gameObject)) continue;
                    skin = transform.gameObject.AddComponent<AquaEntitySkin>();
                    skin.Configure(key, 1.4f, -0.5f, false);
                }
                else skin.SetSpriteKey(key);
            }
        }

        private void SkinEnemies()
        {
            foreach (var enemy in FindObjectsByType<S1Enemy>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var probe = enemy;
                var skin = enemy.GetComponent<AquaEntitySkin>();
                var key = enemy.IsDead ? "enemy_shark_hurt" : enemy.IsAttacking ? "enemy_shark_anticipation" : "enemy_shark_idle";
                if (skin == null && Mark(enemy.gameObject))
                {
                    skin = enemy.gameObject.AddComponent<AquaEntitySkin>();
                    skin.Configure(key, 1.1f, 0.2f, false, () => probe.Health);
                }
                else if (skin != null) skin.SetSpriteKey(key);
                var parentRegion = FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>();
                if (parentRegion != null && parentRegion.InExpedition && parentRegion.ActiveRegionId != null)
                    SkinNamedEncounter("S4_TECH_GRAYBOX_MUTANT_SHARK_" + parentRegion.ActiveRegionId,
                        parentRegion.EnemyAttackTelegraphed ? "enemy_shark_anticipation" :
                        parentRegion.EnemyAlive ? "enemy_shark_idle" : "enemy_shark_hurt", 1.45f, -0.3f);
            }
        }

        private void SkinAmbushers()
        {
            foreach (var ambusher in FindObjectsByType<S2Ambusher>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var probe = ambusher;
                var skin = ambusher.GetComponent<AquaEntitySkin>();
                if (skin == null && Mark(ambusher.gameObject))
                {
                    skin = ambusher.gameObject.AddComponent<AquaEntitySkin>();
                    skin.Configure("enemy_ambusher_idle", 1.2f, 0.2f, false, () => probe.Health);
                }
                else if (skin != null) skin.SetSpriteKey(ambusher.IsDead ? "enemy_ambusher_hurt" : ambusher.IsWindingUp ? "enemy_ambusher_anticipation" : "enemy_ambusher_idle");
            }
        }

        private void SkinFacilities()
        {
            var manager = FindFirstObjectByType<S1GameManager>(FindObjectsInactive.Include);
            foreach (var facility in FindObjectsByType<S1Facility>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var key = AquaFacilitySpriteKeyMap.ForS1(facility.FacilityId,
                    manager != null && manager.HasFacility(facility.FacilityId));
                var skin = facility.GetComponent<AquaEntitySkin>();
                if (skin == null)
                {
                    if (!Mark(facility.gameObject)) continue;
                    skin = facility.gameObject.AddComponent<AquaEntitySkin>();
                    skin.Configure(key, 1.3f, 0f, false);
                }
                else skin.SetSpriteKey(key);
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
                var label = AquaWorldLabel.Attach(target.gameObject, target.ContentsLabel, new Color(0.95f, 0.90f, 0.72f), 1.25f);
                label.SetHoverOnly(true);
                label.GetComponent<Renderer>().enabled = !target.Claimed;
            }
        }

        private void SkinS4ChestStates()
        {
            var region = FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>(FindObjectsInactive.Include);
            if (region == null) return;
            foreach (var definition in region.ChestDefinitions)
            {
                if (definition == null) continue;
                var chest = FindInactiveByName("S4_GRAYBOX_CHEST_" + definition.id);
                if (chest == null) continue;
                var state = region.GetChestProgress(definition.id);
                var tier = definition.tier ?? "iron";
                var key = "chest_" + tier + "_" + (state != null && state.generated ? "open" : "closed");
                var skin = chest.GetComponent<AquaEntitySkin>();
                if (skin == null)
                {
                    if (Mark(chest)) chest.AddComponent<AquaEntitySkin>().Configure(key, 0.9f, -0.3f, false);
                }
                else skin.SetSpriteKey(key);
                skin = chest.GetComponent<AquaEntitySkin>();
                skin?.ConfigureChestAnimation(region, definition.id, tier);
            }
        }

        private void UpdateS4ChestVisuals()
        {
            var region = FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>(FindObjectsInactive.Include);
            if (region == null) return;
            foreach (var definition in region.ChestDefinitions)
            {
                if (definition == null) continue;
                var chest = FindInactiveByName("S4_GRAYBOX_CHEST_" + definition.id);
                if (chest == null) continue;
                var skin = chest.GetComponent<AquaEntitySkin>();
                var state = region.GetChestProgress(definition.id);
                var tier = definition.tier ?? "iron";
                var key = "chest_" + tier + "_" + (state != null && state.generated ? "open" : "closed");
                if (skin != null) skin.SetSpriteKey(key);
                else if (Mark(chest)) chest.AddComponent<AquaEntitySkin>().Configure(key, 0.9f, -0.3f, false);
                skin = chest.GetComponent<AquaEntitySkin>();
                skin?.ConfigureChestAnimation(region, definition.id, tier);
            }
        }

        private void UpdateMarketTraderVisual()
        {
            var trader = FindInactiveByName("S5_MARKET_TRADER");
            if (trader == null) return;
            var skin = trader.GetComponent<AquaEntitySkin>();
            if (skin != null) skin.SetSpriteKey("npc_market_trader_idle");
        }

        private void SkinS4Encounters()
        {
            var region = FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>(FindObjectsInactive.Include);
            if (region == null) return;
            SkinNamedEncounter("S4_TECH_GRAYBOX_ELITE_GUARD", region.EliteAlive ? "elite_guard_idle" : "elite_guard_hurt", 1.55f, -0.35f);
            SkinNamedEncounter("S4_TECH_GRAYBOX_WRECK_SHARK_BOSS",
                region.BossDefeated ? "boss_wreck_shark_hurt" : region.BossAttackTelegraphed ? "boss_wreck_shark_anticipation" : "boss_wreck_shark_idle", 2.1f, -0.45f);
            SkinNamedEncounter("S4_TECH_GRAYBOX_MUTANT_SHARK_" + region.ActiveRegionId,
                region.EnemyAlive ? region.EnemyAttackTelegraphed ? "enemy_shark_anticipation" : "enemy_shark_idle" : "enemy_shark_hurt", 1.45f, -0.3f);
        }

        private static void SkinNamedEncounter(string objectName, string spriteKey, float height, float footOffset)
        {
            var target = FindInactiveByName(objectName);
            if (target == null) return;
            var skin = target.GetComponent<AquaEntitySkin>();
            if (skin == null)
            {
                if (!Mark(target)) return;
                skin = target.AddComponent<AquaEntitySkin>();
                skin.Configure(spriteKey, height, footOffset, false);
            }
            else skin.SetSpriteKey(spriteKey);
        }

        private static string SalvageKey(S1SalvageTarget target)
        {
            var id = target.TargetId ?? string.Empty;
            var name = target.name;
            var amounts = (target.ContentsLabel ?? string.Empty).ToLowerInvariant();
            if (id.Contains("Ammo") || name.Contains("Ammo") || amounts.Contains("弹药")) return "ammo";
            if (id.Contains("Medkit") || id.Contains("Medical") || name.Contains("Medkit") || name.Contains("Medical") || amounts.Contains("急救") || amounts.Contains("药草"))
                return "medkit_basic";
            if (amounts.Contains("木料") || amounts.Contains("木材")) return "wood";
            if (amounts.Contains("塑料")) return "plastic";
            if (amounts.Contains("金属") || amounts.Contains("合金")) return amounts.Contains("合金") ? "alloy_plate" : "metal";
            if (amounts.Contains("电池")) return "battery_cell";
            if (amounts.Contains("铜线")) return "copper_wire";
            if (amounts.Contains("污染水")) return "polluted_water";
            if (amounts.Contains("净水")) return "clean_water";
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
            var manager = FindFirstObjectByType<S1GameManager>();
            AquaWorldLabel.Attach(FindInactiveByName("S1_RecoveryCrate"), "回收宝箱 · " + (manager != null ? manager.RecoveryContents : string.Empty) +
                "\n靠近后按 E / 左键拾取到随身背包", AquaArt.Interact, 1.7f);
            SkinByName("S1_HalfSunkRepairBoat", "danger_boat", 2.4f, 0f);
            AquaWorldLabel.Attach(FindInactiveByName("S1_HalfSunkRepairBoat"), "半沉废船 · 危险打捞点\n救援 / 打捞（此沉船不可修复）",
                new Color(1f, 0.76f, 0.42f), 2.9f)?.SetHoverOnly(true);
            SkinByName("S0_Blocker", "blocker", 1f, 0f);
            var ship = FindFirstObjectByType<S3BuildController>(FindObjectsInactive.Include);
            if (ship != null && ship.RaftRoot != null && ship.Hull != null)
                AquaWorldLabel.Attach(ship.RaftRoot.gameObject,
                    "船体 · HP " + ship.Hull.Health.ToString("0") + "/100",
                    ship.Hull.Health <= 0 ? AquaArt.Danger : AquaArt.Text, 1.7f).SetHoverOnly(true);
            if (ship?.Construction != null)
                foreach (var deck in ship.Construction.Modules.Where(module => module.IsCore && module.View != null))
                    AquaWorldLabel.Attach(deck.View, "甲板 · HP " + deck.Health.ToString("0"),
                        deck.Health <= 0 ? AquaArt.Danger : AquaArt.Text, 1.45f).SetHoverOnly(true);
            var npcOwner = FindFirstObjectByType<S3BuildController>(FindObjectsInactive.Include);
            if (npcOwner?.Npcs != null)
            {
                foreach (var npc in npcOwner.Npcs.Crew)
                    AquaWorldLabel.Attach(FindInactiveByName("S3_TECH_GRAYBOX_NPC_" + npc.id),
                        S3BuildController.NpcDisplayName(npc.id) + (npc.stationed ? " · 驻场" : " · 待命"), AquaArt.Interact, 1.25f)?.SetHoverOnly(true);
            }
            SkinPistol();
            foreach (var transform in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (transform.name == "S2_CampfireVisual")
                    foreach (var renderer in transform.GetComponentsInChildren<MeshRenderer>()) renderer.forceRenderingOff = true;
            }
        }

        private void SkinModules()
        {
            var build = FindFirstObjectByType<S3BuildController>(FindObjectsInactive.Include);
            foreach (var marker in FindObjectsByType<S3ModuleMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var placed = marker.GetComponentInParent<S3PlacedModule>();
                var record = build != null && placed != null ? build.Construction?.FindById(placed.ModuleId) : null;
                var key = marker.Kind switch
                {
                    S3ModuleKind.DeckPanel => "build_deck_complete",
                    S3ModuleKind.WallSegment => "build_wall_complete",
                    S3ModuleKind.Storage => "facility_storage_basic_idle",
                    S3ModuleKind.Purifier => "facility_purifier_basic_idle",
                    S3ModuleKind.Campfire => "campfire_cooking_idle",
                    S3ModuleKind.Workbench => "facility_workbench_basic_idle",
                    S3ModuleKind.Lighting => "lighting_lamp_world",
                    S3ModuleKind.RepairPoint => "repair_station",
                    _ => "blocker"
                };
                if (record != null && marker.Kind == S3ModuleKind.DeckPanel)
                {
                    var buildState = record.Health < 100f ? "damaged" :
                        record.IsComplete ? "complete" : "construction";
                    key = "build_deck_" + buildState;
                }
                else if (record != null && marker.Kind == S3ModuleKind.WallSegment)
                {
                    var buildState = record.Health < 100f ? "damaged" :
                        record.IsComplete ? "complete" : "construction";
                    key = "build_wall_" + buildState;
                }
                else if (record != null && marker.Kind == S3ModuleKind.Campfire)
                {
                    key = record.IsComplete && record.Powered ? "campfire_cooking_active" : "campfire_cooking_idle";
                }
                if (record != null && AquaFacilitySpriteKeyMap.TryForS3(record.Kind, record.IsComplete,
                        record.Health, record.Powered, out var stateKey))
                    key = stateKey;
                var dedicatedSpriteApplied = !marker.IsTechnicalGraybox &&
                    ApplyDedicatedModuleSprite(marker, key, marker.Kind == S3ModuleKind.DeckPanel ? 2f : 1f,
                        marker.Kind == S3ModuleKind.DeckPanel ? 0f : 0.02f);
                if (!dedicatedSpriteApplied && marker.Kind == S3ModuleKind.DeckPanel)
                {
                    // A deck is a solid surface. Preserve its mesh and depth buffer instead of
                    // replacing it with a transparent flat sprite that lets rocks/water show through.
                    foreach (var mesh in marker.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        // The hover label hangs under this marker as a TextMesh renderer. Skinning it
                        // with the wood ground texture overwrites the shared font-atlas material, so the
                        // glyphs sample wood and render as solid "tofu" boxes a scan after the label first
                        // appears — the "甲板 · HP 100 → 豆腐块" bug on newly-built decks. Skip text renderers.
                        if (mesh.GetComponent<TextMesh>() != null) continue;
                        if (Mark(mesh.gameObject)) mesh.gameObject.AddComponent<AquaGroundSkin>().Configure("wood", 1f, Color.white);
                    }
                }
                if (!dedicatedSpriteApplied && marker.Kind == S3ModuleKind.WallSegment)
                {
                    var buildState = record == null ? "complete" : record.Health < 100f ? "damaged" :
                        record.IsComplete ? "complete" : "construction";
                    var wallKey = "build_wall_" + buildState;
                    var wallSkin = marker.GetComponent<AquaEntitySkin>();
                    if (wallSkin == null && Mark(marker.gameObject))
                    {
                        wallSkin = marker.gameObject.AddComponent<AquaEntitySkin>();
                        wallSkin.Configure(wallKey, 1f, 0.02f, false);
                    }
                    else wallSkin?.SetSpriteKey(wallKey);
                }
                else if (!dedicatedSpriteApplied && marker.IsTechnicalGraybox)
                {
                    var skin = marker.GetComponent<AquaEntitySkin>();
                    if (skin == null)
                    {
                        if (Mark(marker.gameObject))
                        {
                            skin = marker.gameObject.AddComponent<AquaEntitySkin>();
                            skin.Configure(key, 1f, 0.02f, false);
                        }
                    }
                    else skin.SetSpriteKey(key);
                }
                else if (record != null && (record.Kind == S3ModuleKind.Lighting || record.Kind == S3ModuleKind.RepairPoint))
                {
                    var tint = !record.IsComplete ? new Color(0.82f, 0.67f, 0.37f) :
                        record.Health < 100f ? new Color(0.82f, 0.48f, 0.4f) :
                        record.Powered ? Color.white : new Color(0.46f, 0.5f, 0.52f);
                    foreach (var sprite in marker.GetComponentsInChildren<SpriteRenderer>(true))
                        sprite.color = tint;
                }
                if (record != null)
                    AquaWorldLabel.Attach(marker.gameObject,
                        ModuleName(record.Kind) + (record.Kind == S3ModuleKind.Storage ?
                            " · 等级 " + FindFirstObjectByType<S1GameManager>().StorageLevelForContainer(record.Id) : "") +
                            " · HP " + record.Health.ToString("0"),
                        record.Health <= 0 ? AquaArt.Danger : AquaArt.Text, 1.45f).SetHoverOnly(true);
                var preview = marker.GetComponentInParent<S3PlacementPreview>();
                if (preview == null) continue;
                foreach (var billboard in marker.GetComponentsInChildren<AquaBillboardSprite>(true))
                {
                    billboard.enabled = true;
                    billboard.Synchronize();
                }
                foreach (var sprite in marker.GetComponentsInChildren<SpriteRenderer>(true))
                    sprite.color = preview.IsLegal ? new Color(0.2f, 1f, 0.4f, 0.72f) : new Color(1f, 0.25f, 0.2f, 0.72f);
            }
        }

        private static bool ApplyDedicatedModuleSprite(S3ModuleMarker marker, string key,
            float worldHeight, float footOffset)
        {
            var renderer = marker.GetComponentsInChildren<SpriteRenderer>(true)
                .FirstOrDefault(candidate => candidate.GetComponent<AquaBillboardSprite>() != null);
            if (renderer == null) return false;

            renderer.sprite = AquaSpriteFactory.Get(key);
            var bounds = renderer.sprite.bounds;
            var scale = worldHeight / Mathf.Max(0.0001f, bounds.size.y);
            renderer.transform.localScale = new Vector3(scale, scale, scale);
            renderer.transform.localPosition = new Vector3(0f, -bounds.min.y * scale + footOffset, 0f);
            renderer.color = Color.white;
            return true;
        }

        private static string ModuleName(S3ModuleKind kind) => kind switch
        {
            S3ModuleKind.RepairPoint => "维修点",
            S3ModuleKind.Workbench => "工作台",
            S3ModuleKind.Purifier => "净水器",
            S3ModuleKind.Storage => "储物箱",
            S3ModuleKind.Campfire => "火堆",
            S3ModuleKind.Lighting => "照明",
            S3ModuleKind.DeckPanel => "甲板",
            _ => "设施"
        };

        private static void SkinObject(GameObject go, string key, float height, float foot, bool flat = false)
        {
            if (go == null || !Mark(go)) return;
            go.AddComponent<AquaEntitySkin>().Configure(key, height, foot, flat);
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

        private void SkinRegions()
        {
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var go = renderer.gameObject; var name = go.name;
                if (name == "S4_REGION_WATER_SPACE")
                {
                    if (!Mark(go)) continue;
                    renderer.forceRenderingOff = true;
                    var water = new GameObject("AquaRegionWater"); water.transform.SetParent(go.transform, false);
                    water.transform.localScale = new Vector3(1f / go.transform.lossyScale.x, 1f / go.transform.lossyScale.y, 1f / go.transform.lossyScale.z);
                    water.transform.position = go.transform.position + Vector3.up * 0.22f;
                    var holder = new GameObject("WaterTransition"); holder.transform.SetParent(water.transform,false);
                    var sprite = holder.AddComponent<SpriteRenderer>(); sprite.sprite = RegionWater(go.transform.parent.name);
                    holder.transform.localScale = new Vector3(32f / sprite.sprite.bounds.size.x, 24f / sprite.sprite.bounds.size.y, 1f);
                    holder.AddComponent<AquaBillboardSprite>().SetFlat(true);
                }
                else if (name.StartsWith("S4_SCENERY_"))
                {
                    var key = name.Substring("S4_SCENERY_".Length).Split('_')[0];
                    SkinObject(go,"region_" + key, key == "ruin" ? 6f : key == "mangrove" ? 4.5f : key == "wreck" ? 5.5f : 3.5f,0f);
                }
                else if (name.StartsWith("S4_GRAYBOX_CHEST_")) { /* mapped from chest data after discovery */ }
                else if (name.StartsWith("S4_TECH_GRAYBOX_RESOURCE_NODE_"))
                    SkinObject(go,go.transform.parent.name.Contains("mangrove") ? "region_mangrove" : "region_debris",1.2f,-0.25f);
                else if (name.StartsWith("S4_FORMAL_ENTRY_") || name == "S4_REGION_ENTRY")
                    SkinObject(go, "poi_entrance", 0.75f, -0.05f, true);
                else if (name == "S4_REGION_EXIT")
                    SkinObject(go, "poi_exit", 0.75f, -0.05f, true);
                else if (name == "S4_REGION_COLLISION_REEF") SkinObject(go,"region_reef",2.4f,-0.3f);
                else if (name == "S4_TECH_GRAYBOX_WRECK_SHARK_BOSS" || name == "S4_TECH_GRAYBOX_ELITE_GUARD" || name.StartsWith("S4_TECH_GRAYBOX_MUTANT_SHARK_")) { /* mapped from encounter identity below */ }
                else if (name == "S4_TECH_GRAYBOX_COLLAPSING_BRIDGE_ANCHOR") SkinObject(go,"region_bridge",1.5f,-0.1f);
                else if (name.StartsWith("S4_GRAYBOX_WARNING_"))
                {
                    if (Mark(go)) go.AddComponent<AquaRegionWarningSkin>().Configure(
                        name.Contains("tidal_grounding") ? "hazard_tide" :
                        name.Contains("toxic_mud") ? "hazard_toxic_mud" :
                        name.Contains("cross_current") ? "hazard_cross_current" : "hazard_collapse");
                }
            }
            SkinS4ChestStates();
            SkinS4Encounters();
        }

        private static readonly Dictionary<string, Sprite> regionWater = new();
        private static Sprite RegionWater(string regionName)
        {
            if (regionWater.TryGetValue(regionName,out var cached)) return cached;
            var color = regionName.Contains("mangrove") ? AquaArt.Hex(0x476F62) : regionName.Contains("garbage") ? AquaArt.Hex(0x547E79) : regionName.Contains("skyline") ? AquaArt.Hex(0x325B72) : AquaArt.Hex(0x479999);
            var texture = AquaArt.Paint(512,384,(u,v) =>
            {
                var n = Mathf.PerlinNoise(u*7f,v*6f);
                var c = AquaArt.Shade(color,0.86f+n*0.3f);
                var edge = Mathf.Min(Mathf.Min(u,1f-u),Mathf.Min(v,1f-v));
                c.a = Mathf.SmoothStep(0f,0.85f,Mathf.Clamp01(edge*8f));
                return c;
            });
            var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(0.5f,0.5f),64f,0,SpriteMeshType.FullRect);
            regionWater[regionName]=sprite; return sprite;
        }

        private void SkinHud()
        {
            var s5 = FindFirstObjectByType<Aqua.S5.S5BaseRuntimeBridge>();
            if (s5 != null && s5.GetComponent<AquaS5HudCanvas>() == null) s5.gameObject.AddComponent<AquaS5HudCanvas>();
            var region = FindFirstObjectByType<Aqua.S4.S4RegionExpeditionController>();
            if (region != null && region.GetComponent<AquaS4HudCanvas>() == null)
                region.gameObject.AddComponent<AquaS4HudCanvas>();
            var build = FindFirstObjectByType<S3BuildController>(FindObjectsInactive.Include);
            if (build != null && build.isActiveAndEnabled && build.GetComponent<AquaS3BuildHudCanvas>() == null)
                build.gameObject.AddComponent<AquaS3BuildHudCanvas>();
            var s1Hud = FindFirstObjectByType<S1HudController>(FindObjectsInactive.Include);
            if (s1Hud != null && s1Hud.GetComponent<AquaHudCanvas>() == null)
            {
                s1Hud.gameObject.AddComponent<AquaHudCanvas>();
                Debug.Log("AQUA_PRESENT skinned_hud=S1");
            }

            var s2 = FindFirstObjectByType<Aqua.S2.S2GameplayController>(FindObjectsInactive.Include);
            if (s2 != null && s2.GetComponent<AquaS2HudCanvas>() == null)
            {
                s2.gameObject.AddComponent<AquaS2HudCanvas>();
                Debug.Log("AQUA_PRESENT skinned_hud=S2");
            }
            if (s2 != null && s2.GetComponent<AquaEnvironmentTestPanel>() == null)
                s2.gameObject.AddComponent<AquaEnvironmentTestPanel>();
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

    public static class AquaFacilitySpriteKeyMap
    {
        public static string ForS1(string facilityId, bool active) =>
            string.IsNullOrWhiteSpace(facilityId) ? null :
            "facility_" + facilityId + (active ? "_active" : "_inactive");

        public static bool TryForS3(S3ModuleKind kind, bool complete, float health, bool powered, out string key)
        {
            var facilityId = S3RuntimeConfig.FacilityId(kind);
            if (string.IsNullOrWhiteSpace(facilityId))
            {
                key = null;
                return false;
            }

            var state = health < 100f ? "damaged" : !complete ? "idle" : powered ? "active" : "inactive";
            key = "facility_" + facilityId + "_" + state;
            return true;
        }
    }

    /// <summary>Marker so each object is skinned exactly once across repeated scans.</summary>
    public sealed class AquaSkinMark : MonoBehaviour { }
}
