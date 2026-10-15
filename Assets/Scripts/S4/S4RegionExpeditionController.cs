using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using Aqua.S3;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Aqua.S4
{
    [Serializable]
    public sealed class S4ExpeditionPoiSave
    {
        public string poiId;
        public bool discovered;
        public bool marked;
        public bool dangerous;
        public bool known;
    }

    [Serializable]
    public sealed class S4ExpeditionSavePayload
    {
        public int version = 1;
        public string contractVersion = S4ContractVersion.InterfaceVersion;
        public bool inExpedition;
        public string activeRegionId;
        public string activeRouteId;
        public S4ExpeditionPoiSave[] poiStates = Array.Empty<S4ExpeditionPoiSave>();
        public S4RegionProgress[] regionProgress = Array.Empty<S4RegionProgress>();
        public bool hasDeathLocation;
        public Vector3 deathLocation;
        public S4HullTideSnapshot hullTide;
        public Vector3 hullPosition;
        public Vector3 playerPosition;
        public Vector3 playerFacing;
        public double sessionSeconds;
    }

    public enum S4HazardWarningLevel { None, Normal, Warning, Penalty }

    /// <summary>
    /// Production S4 bridge for the real S3 hull. It keeps region entry/exit,
    /// spatial validation, session ticking, and S4 state in one transaction participant.
    /// The world remains finite and single-player, but no longer relies on the isolated
    /// technical hull or a second save file.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class S4RegionExpeditionController : MonoBehaviour, IS1SaveParticipant
    {
        private sealed class RegionSlot
        {
            public string id;
            public Vector3 origin;
            public Vector2 halfExtents;
            public Vector2 entryOffset;
            public Vector2 exitOffset;
            public string poiId;
        }

        private static readonly Dictionary<string, RegionSlot> Slots = new Dictionary<string, RegionSlot>(StringComparer.Ordinal)
        {
            // Region volumes and spacing were enlarged so each expedition is a real
            // voyage, not a 1-2 minute hop: origins are pushed further from the base
            // (longer open-water approach) and the playable rectangles are bigger.
            // entry/exit offsets stay in region-local space, so the portal/boundary
            // logic is unchanged; rectangles are verified non-overlapping.
            { S4RegionIds.Shallows, new RegionSlot { id = S4RegionIds.Shallows, origin = new Vector3(52f, 0f, 0f), halfExtents = new Vector2(32f, 24f), entryOffset = new Vector2(-13f, 0f), exitOffset = new Vector2(20f, 14f), poiId = S4PoiIds.ShallowsSalvage } },
            { S4RegionIds.Mangrove, new RegionSlot { id = S4RegionIds.Mangrove, origin = new Vector3(-52f, 0f, 0f), halfExtents = new Vector2(32f, 24f), entryOffset = new Vector2(18f, 0f), exitOffset = new Vector2(-20f, 14f), poiId = S4PoiIds.MangroveCamp } },
            { S4RegionIds.GarbageCurrent, new RegionSlot { id = S4RegionIds.GarbageCurrent, origin = new Vector3(0f, 0f, 52f), halfExtents = new Vector2(32f, 24f), entryOffset = new Vector2(0f, -14f), exitOffset = new Vector2(18f, 14f), poiId = S4PoiIds.GarbageCurrentWreck } },
            { S4RegionIds.SkylineRuins, new RegionSlot { id = S4RegionIds.SkylineRuins, origin = new Vector3(0f, 0f, -52f), halfExtents = new Vector2(26f, 20f), entryOffset = new Vector2(0f, 9f), exitOffset = new Vector2(14f, -10f), poiId = S4PoiIds.SkylineRuinsLandmark } }
        };

        private S1GameManager manager;
        private S3BuildController s3;
        private S0PlayerController player;
        private S4RegionContentDatabase content;
        private S4TideHazardDefinition shallowsHazard;
        private S4LootDatabase lootDatabase;
        private S4HazardDatabase hazardDatabase;
        private S4ResourceNodeDatabase resourceNodeDatabase;
        private S4BalanceDatabase balanceDatabase;
        private S4BalanceRuntime balanceRuntime;
        private S4ChestSystem chests;
        private S4ResourceNodeSystem resourceNodes;
        private readonly Dictionary<string, S4RegionProgress> regionProgress = new Dictionary<string, S4RegionProgress>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> hazardWarningRemaining = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> hazardTickRemaining = new Dictionary<string, float>(StringComparer.Ordinal);
        private S4HazardDefinition activeHazard;
        private S4BossEncounterState bossState;
        private S4DamageTarget bossTarget;
        private S4DamageTarget eliteTarget;
        private S4DamageTarget enemyTarget;
        private bool enemyAttackTelegraphed;
        private float enemyAttackRemaining;
        // The player's attack cadence is tracked separately from the shark's bite timer above.
        // They used to share enemyAttackRemaining, so while the player stood in attack range the
        // shark's own cadence kept the field positive and silently swallowed every player press —
        // the "怪物能打我，我打不到怪物" bug. Keep the two cooldowns independent.
        private float playerAttackCooldown;
        // Live world position of the region shark so it can chase the player instead of standing
        // on a fixed point. Falls back to the authored EnemyPosition until an encounter is prepared.
        private Vector3 enemyPosition;
        private bool enemyPositionReady;
        private float eliteAbilityRemaining;
        private float bossAttackRemaining;
        private float bossAttackWindup;
        private float bossWeakpointRemaining;
        private bool bossAttackTelegraphed;
        private bool bossEnvironmentalAnchorUsed;
        private bool eliteRewardSettled;
        private double regionEnteredAt;
        private bool hasDeathLocation;
        private Vector3 deathLocation;
        private S4MapDiscoveryState map;
        private S4RegionLifecycle regionLifecycle;
        private S4HullTideSession tideSession;
        private S4RegionSpatialAdapter spatial;
        private sealed class PreparedExpedition
        {
            public S4MapDiscoveryState map;
            public S4RegionLifecycle regions;
            public S4HullTideSession tide;
            public GameObject view;
            public string regionId;
            public string routeId;
            public Dictionary<string, S4RegionProgress> progress;
            public S4ChestSystem chests;
            public S4ResourceNodeSystem resourceNodes;
            public bool hasDeathLocation;
            public Vector3 deathLocation;
        }
        private PreparedExpedition preparedRestore;
        private Func<bool> previousInteract;
        private Func<bool> previousNavigationInteract;
        private Func<bool> previousPrimary;
        private bool interactHooked;
        private bool navigationHooked;
        private bool primaryHooked;
        private S4NightWaveDirector nightWaves;
        private readonly Dictionary<string, GameObject> portalViews = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> worldViews = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private string recentlyExitedRegion;
        public Vector3 RegionWorldOrigin(string regionId) => Slots[regionId].origin;
        public string RegionNameAt(Vector3 position)
        {
            var slot = Slots.Values.FirstOrDefault(candidate => InsideRegion(candidate, position));
            return slot == null ? "木筏海域" : DescribeRegion(slot.id);
        }
        private GameObject activeRegionView;
        private Renderer hazardWarningRenderer;
        private AudioSource alertSource;
        private AudioClip alertClip;
        private S4TidePhase lastTidePhase = S4TidePhase.Dormant;
        private double lastContactWarning;
        private bool hazardWarningAnnounced;
        private string status = "S4 区域调度器等待 S3 船体";
        private float statusRemaining;
        private string gatePromptRegion;
        private float gatePromptCooldown;

        public static S4RegionExpeditionController Current { get; private set; }
        public bool IsReadyToSave => EnsureBound() && s3.IsReadyToSave && (tideSession == null || tideSession.TryValidate(tideSession.Capture(), out _));
        public bool InExpedition { get; private set; }
        public string ActiveRegionId { get; private set; }
        public S4MapDiscoveryState Map => map;
        public S4HullTideSession TideSession => tideSession;
        public string Status => status;
        public bool StatusVisible => statusRemaining > 0f && !string.IsNullOrWhiteSpace(status);
        public string SpatialStatus => spatial?.LastStatus;
        public string EncounterStatus { get; private set; } = "";
        public string MapSummary => BuildMapSummary();
        public bool ImguiSuppressed { get; set; }
        public string NavigationHint => InExpedition ? DescribeRegion(ActiveRegionId) + " · E 采集 / 开箱 · 驶出边界继续航行" :
            "连续海域 · 东：浅滩 · 西：红树林 · 北：垃圾洋流带 · 南：摩天楼废墟";
        public string HazardHint
        {
            get
            {
                if (!InExpedition) return "驾驶木筏驶入海域 · 浅滩需抓钩，红树林需雨衣，洋流带需基础工具";
                var prefix = HazardWarningLevel == S4HazardWarningLevel.Penalty ? "危险：" : HazardWarningLevel == S4HazardWarningLevel.Warning ? "预警：" : "";
                if (tideSession != null)
                {
                    var tide = tideSession.Tide;
                    var phase = DescribeTidePhase(tide.Phase);
                    var remaining = Mathf.CeilToInt((float)tide.SecondsUntilPhaseChange);
                    if (tide.Phase == S4TidePhase.Normal)
                        return "潮汐：正常 · 橙色预警将在 " + remaining + " 秒后开始 · 避开礁石";
                    if (tide.Phase == S4TidePhase.Warning)
                        return "橙色预警：潮位下降 · 低潮将在 " + remaining + " 秒后开始 · 立即驶向开阔水道";
                    if (tide.Phase == S4TidePhase.LowTide)
                        return (tide.ContactWarningSeconds > 0d ? "橙色危险：接触宽限 " + Mathf.CeilToInt((float)tide.ContactWarningSeconds) + " 秒 · " : "危险：低潮搁浅 · ") + "船体减速并持续受损，立即驶离礁区";
                    return prefix + "潮汐：" + phase + " · 避开礁石，沿开阔水道航行";
                }
                return prefix + (activeHazard == null ? "沿开阔水道航行" : activeHazard.warning + " · " + activeHazard.retreatHint);
            }
        }
        /// <summary>Player-readable hazard warning state: Normal / Warning / Penalty.</summary>
        public S4HazardWarningLevel HazardWarningLevel => CurrentHazardWarningLevel();
        public int AlertCount { get; private set; }
        public float ActiveHazardWarningRemaining => activeHazard != null && hazardWarningRemaining.TryGetValue(activeHazard.id, out var value) ? value : 0f;
        public bool BossRetreatWindowOpen => bossState != null && bossState.RetreatWindowOpen;
        public int BossPhase => bossState?.Phase ?? 0;
        public bool BossDefeated => bossState?.Defeated ?? false;
        public float BossHealth => bossTarget?.Health ?? 0f;
        public double ActiveRegionElapsedSeconds => InExpedition ? Math.Max(0d, manager.GameSeconds - regionEnteredAt) : 0d;
        public IReadOnlyList<S4RegionProgress> RegionProgress => regionProgress.Values.OrderBy(x => x.regionId, StringComparer.Ordinal).ToArray();
        public S4ChestProgress GetChestProgress(string chestId) => chests?.GetProgress(chestId);
        public IReadOnlyList<S4ChestDefinition> ChestDefinitions => chests?.Definitions ?? Array.Empty<S4ChestDefinition>();
        public event Action<string> ChestInteractionStarted;
        public S4ResourceNodeProgress GetResourceNodeProgress(string nodeId) => resourceNodes?.GetProgress(nodeId);
        public IReadOnlyList<S4ResourceNodeDefinition> ResourceNodeDefinitions => resourceNodes?.Definitions ?? Array.Empty<S4ResourceNodeDefinition>();
        public S4BalanceRuntime Balance => balanceRuntime;
        public float ActiveRouteExpectedGrossValue => balanceRuntime?.ExpectedGrossValue(ActiveRouteId) ?? 0f;
        public float ActiveRouteExpectedCostValue => balanceRuntime?.ExpectedCostValue(ActiveRouteId) ?? 0f;
        public string ActiveRouteId { get; private set; }
        public bool HasDeathLocation => hasDeathLocation;
        public Vector3 DeathLocation => deathLocation;
        public bool EliteAlive => eliteTarget != null && !eliteTarget.IsDead;
        public float EliteHealth => eliteTarget?.Health ?? 0f;
        public bool EnemyAlive => enemyTarget != null && !enemyTarget.IsDead;
        public bool EnemyAttackTelegraphed => enemyAttackTelegraphed;
        public float EnemyHealth => enemyTarget?.Health ?? 0f;
        public Vector3 EnemyWorldPosition => CurrentEnemyPosition();
        public bool BossAttackTelegraphed => bossAttackTelegraphed;
        public Vector3 ChestWorldPosition(string chestId)
        {
            var definition = ChestDefinitions.FirstOrDefault(x => x.id == chestId);
            return definition == null ? Vector3.zero : ChestPosition(definition);
        }
        public Vector3 ResourceNodeWorldPosition(string nodeId)
        {
            var definition = ResourceNodeDefinitions.FirstOrDefault(x => x.id == nodeId);
            return definition == null ? Vector3.zero : ResourceNodePosition(definition);
        }
        public Vector3 HazardWorldPosition(string regionId)
        {
            var hazard = (hazardDatabase?.hazards ?? Array.Empty<S4HazardDefinition>()).FirstOrDefault(x => x != null && x.regionId == regionId);
            return hazard == null ? Vector3.zero : HazardPosition(hazard);
        }
        public Vector3 EliteWorldPosition(string regionId) => Slots.ContainsKey(regionId ?? "") ? ElitePosition(regionId) : Vector3.zero;
        public Vector3 BossWorldPosition(string regionId) => Slots.ContainsKey(regionId ?? "") ? BossPosition(regionId) : Vector3.zero;
        public Vector3 BossEnvironmentWorldPosition(string regionId) => Slots.ContainsKey(regionId ?? "") ? BossEnvironmentPosition(regionId) : Vector3.zero;
        public Vector3 RegionExitWorldPosition(string regionId) => Slots.TryGetValue(regionId ?? "", out var slot) ? slot.origin + new Vector3(slot.exitOffset.x, 0f, slot.exitOffset.y) : Vector3.zero;
        public Vector3 BaseEntryWorldPosition(string regionId) => BaseEntry(regionId);
        public S4RegionState GetRegionState(string regionId) =>
            regionLifecycle?.GetState(regionId) ?? S4RegionState.Unloaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterSceneHook()
        {
            SceneManager.sceneLoaded -= InstallForScene;
            SceneManager.sceneLoaded += InstallForScene;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallAfterSceneLoad()
        {
            InstallForScene(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void InstallForScene(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "S1Gameplay") return;
            if (FindFirstObjectByType<S4RegionExpeditionController>() != null) return;
            var host = GameObject.Find("S3_Root") ?? GameObject.Find("S1_GameManager");
            if (host != null) host.AddComponent<S4RegionExpeditionController>();
        }

        private void Awake()
        {
            if (Current != null && Current != this) { Destroy(gameObject.GetComponent<S4RegionExpeditionController>()); return; }
            Current = this;
            manager = FindFirstObjectByType<S1GameManager>();
            map = new S4MapDiscoveryState();
            regionLifecycle = new S4RegionLifecycle();
            LoadDefinitions();
            if (lootDatabase != null && S4AdventureContentValidator.ValidateLoot(lootDatabase).Count == 0)
                chests = new S4ChestSystem(lootDatabase, S1ConfigRuntime.Current?.gameDaySeconds ?? 1440d);
            resourceNodeDatabase = LoadJson<S4ResourceNodeDatabase>("S4ResourceNodes");
            if (resourceNodeDatabase != null && ValidateResourceNodeConfiguration().Count == 0)
                resourceNodes = new S4ResourceNodeSystem(resourceNodeDatabase);
            else SetStatus("区域资源点配置无效 · 固定采集点暂不可用");
            foreach (var id in S4RegionIds.All) regionProgress[id] = new S4RegionProgress
            {
                regionId = id,
                chests = (lootDatabase?.chests ?? Array.Empty<S4ChestDefinition>()).Where(x => x != null && x.regionId == id)
                    .Select(x => new S4ChestProgress { chestId = x.id }).ToArray(),
                resourceNodes = (resourceNodeDatabase?.nodes ?? Array.Empty<S4ResourceNodeDefinition>()).Where(x => x != null && x.regionId == id)
                    .Select(x => new S4ResourceNodeProgress { nodeId = x.id }).ToArray()
            };
            if (manager != null) S1GameManager.SaveParticipant = this;
        }

        private void Start()
        {
            previousInteract = S1GameManager.InteractOverride;
            S1GameManager.InteractOverride = HandleInteract;
            interactHooked = true;
            previousNavigationInteract = S1GameManager.NavigationInteractOverride;
            S1GameManager.NavigationInteractOverride = HandleNavigationInteract;
            navigationHooked = true;
            previousPrimary = S1GameManager.PrimaryActionOverride;
            S1GameManager.PrimaryActionOverride = HandlePrimary;
            primaryHooked = true;
            S1GameManager.PlayerDied += HandlePlayerDied;
            EnsureBound();
            BuildPortalViews();
            nightWaves = new S4NightWaveDirector(manager, this, transform);
        }

        /// <summary>
        /// S1 respawns within Die(), so a frame poll on IsDead never observes the
        /// death. Record the in-region death position from the event instead.
        /// </summary>
        private void HandlePlayerDied(Vector3 position)
        {
            if (!InExpedition || string.IsNullOrEmpty(ActiveRegionId)) return;
            hasDeathLocation = true;
            deathLocation = position;
            if (Slots.TryGetValue(ActiveRegionId, out var slot))
            {
                var poi = map.GetState(slot.poiId);
                if (poi != null && poi.Discovered && !poi.Marked) map.SetMarked(poi.PoiId, true);
            }
            SetStatus("已在" + DescribeRegion(ActiveRegionId) + "死亡 · 死亡位置已记录在地图，返回基地复活");
        }

        private void Update()
        {
            if (!EnsureBound()) return;
            UpdateWorldRegion();
            if (statusRemaining > 0f) statusRemaining -= Time.unscaledDeltaTime;
            gatePromptCooldown = Mathf.Max(0f, gatePromptCooldown - Time.unscaledDeltaTime);
            if (InExpedition && manager.CanAct && !manager.IsPaused && tideSession != null)
            {
                var seconds = Mathf.Min(Time.deltaTime, 1f);
                var exposed = IsShallowsDangerous();
                if (!tideSession.TryAdvance(seconds, exposed, false, out var error) && !string.IsNullOrWhiteSpace(error)) SetStatus("环境威胁错误 · " + error);
            }
            if (InExpedition && manager.CanAct && !manager.IsPaused && ActiveRegionId != S4RegionIds.Shallows)
                TickAdventure(Time.deltaTime);
            // Shallows: the tide session owns hull damage and movement; the configured
            // hazard adds the player-facing warning/penalty on the reef gap.
            if (InExpedition && manager.CanAct && !manager.IsPaused && ActiveRegionId == S4RegionIds.Shallows)
            { UpdateExplorationProgress(); TickConfiguredHazard(Time.deltaTime); }
            if (InExpedition) playerAttackCooldown = Mathf.Max(0f, playerAttackCooldown - Time.deltaTime);
            if (InExpedition) UpdateWarningPresentation();
            nightWaves?.Tick(Time.deltaTime);
        }

        private static bool InsideRegion(RegionSlot slot, Vector3 position) =>
            Mathf.Abs(position.x - slot.origin.x) < slot.halfExtents.x && Mathf.Abs(position.z - slot.origin.z) < slot.halfExtents.y;

        // The authored portal is the practical boundary of the playable route:
        // steering back through it leaves the expedition before the hull reaches
        // the far decorative perimeter. This keeps the route reversible after a
        // save/restore while preserving the larger exploration volume inward.
        private static bool AtOuterEntryBoundary(RegionSlot slot, Vector3 position)
        {
            var local = position - slot.origin;
            var entry = slot.entryOffset;
            if (Mathf.Abs(entry.x) >= Mathf.Abs(entry.y))
                return Mathf.Sign(entry.x) * (local.x - entry.x) >= 4f && Mathf.Abs(local.z - entry.y) < 6f;
            return Mathf.Sign(entry.y) * (local.z - entry.y) >= 4f && Mathf.Abs(local.x - entry.x) < 6f;
        }

        private void UpdateWorldRegion()
        {
            if (!manager.CanAct || !s3.IsSteering || manager.InventoryPanelOpen || s3.IsBasePanelOpen || s3.IsBuildMode || s3.IsMovingModule || s3.IsSelectionMenuOpen) return;
            if (InExpedition)
            {
                var slot = Slots[ActiveRegionId];
                if (!InsideRegion(slot, s3.RaftRoot.position) || AtOuterEntryBoundary(slot, s3.RaftRoot.position)) TryExitRegion(out _);
                return;
            }
            if (recentlyExitedRegion != null && !InsideRegion(Slots[recentlyExitedRegion], s3.RaftRoot.position)) recentlyExitedRegion = null;
            var entered = Slots.Values.FirstOrDefault(slot => slot.id != recentlyExitedRegion && InsideRegion(slot, s3.RaftRoot.position));
            if (entered != null && !TryEnterRegion(entered.id, out var error) && gatePromptCooldown <= 0f)
            {
                gatePromptRegion = entered.id;
                gatePromptCooldown = 2.5f;
                SetStatus(DescribeEntryFailure(entered.id, error));
            }
        }

        private S4HazardWarningLevel CurrentHazardWarningLevel()
        {
            if (!InExpedition) return S4HazardWarningLevel.None;
            var level = S4HazardWarningLevel.Normal;
            if (tideSession != null)
            {
                var tide = tideSession.Tide;
                if (tide.Phase == S4TidePhase.LowTide && IsShallowsDangerous())
                    level = tide.ContactWarningSeconds > 0d ? S4HazardWarningLevel.Warning : S4HazardWarningLevel.Penalty;
                else if (tide.Phase == S4TidePhase.Warning || tide.Phase == S4TidePhase.LowTide)
                    level = S4HazardWarningLevel.Warning;
            }
            // The configured hazard (reef gap in the shallows, root/mud/current in the
            // other regions) contributes independently of the tide cycle.
            if (activeHazard != null && FlatDistance(player.Position, HazardPosition(activeHazard)) <= activeHazard.radius)
            {
                var hazardLevel = ActiveHazardWarningRemaining > 0f ? S4HazardWarningLevel.Warning : S4HazardWarningLevel.Penalty;
                if (hazardLevel > level) level = hazardLevel;
            }
            return level;
        }

        /// <summary>
        /// Visible + audible foreshadowing. The danger disc turns from amber to red
        /// as the warning expires, and an alert tone plays on each escalation. These
        /// are technical cues; final art/audio follows the art specification.
        /// </summary>
        private void UpdateWarningPresentation()
        {
            var level = CurrentHazardWarningLevel();
            if (hazardWarningRenderer != null)
            {
                var color = level switch
                {
                    S4HazardWarningLevel.Penalty => new Color(0.92f, 0.12f, 0.08f, 0.8f),
                    S4HazardWarningLevel.Warning => new Color(0.95f, 0.55f, 0.1f, 0.7f),
                    _ => new Color(0.85f, 0.22f, 0.12f, 0.35f)
                };
                if (hazardWarningRenderer.material.color != color) hazardWarningRenderer.material.color = color;
            }
            if (tideSession != null)
            {
                var tide = tideSession.Tide;
                var escalated = tide.Phase != lastTidePhase && tide.Phase != S4TidePhase.Normal && tide.Phase != S4TidePhase.Dormant;
                var contactStarted = lastContactWarning <= 0d && tide.ContactWarningSeconds > 0d;
                if (escalated || contactStarted) PlayAlert();
                if (escalated && tide.Phase == S4TidePhase.Warning)
                    SetStatus("橙色预警：潮位下降，低潮将在 " + Mathf.CeilToInt((float)tide.SecondsUntilPhaseChange) + " 秒后开始");
                else if (escalated && tide.Phase == S4TidePhase.LowTide)
                    SetStatus("危险：低潮已开始，驶离礁区后船体才会恢复正常速度");
                else if (contactStarted)
                    SetStatus("橙色危险：浅滩接触宽限 " + Mathf.CeilToInt((float)tide.ContactWarningSeconds) + " 秒，立即转向驶离");
                lastTidePhase = tide.Phase; lastContactWarning = tide.ContactWarningSeconds;
            }
            else if (activeHazard != null)
            {
                if (level == S4HazardWarningLevel.Penalty && !hazardWarningAnnounced) { hazardWarningAnnounced = true; PlayAlert(); }
                else if (level != S4HazardWarningLevel.Penalty) hazardWarningAnnounced = false;
            }
        }

        private void PlayAlert()
        {
            AlertCount++;
            if (alertSource == null)
            {
                alertSource = gameObject.AddComponent<AudioSource>();
                alertSource.playOnAwake = false; alertSource.spatialBlend = 0f; alertSource.volume = 0.25f;
                alertClip = BuildTechnicalAlert(); alertSource.clip = alertClip;
            }
            if (alertClip != null) alertSource.PlayOneShot(alertClip);
        }

        private static AudioClip BuildTechnicalAlert()
        {
            const int sampleRate = 8000;
            var samples = new float[1600];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = 0.2f * Mathf.Sin(2f * Mathf.PI * 660f * i / sampleRate) * Mathf.Sin(Mathf.PI * i / samples.Length);
            var clip = AudioClip.Create("S4_TECH_WARNING_not_final_audio", samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private bool EnsureBound()
        {
            manager ??= FindFirstObjectByType<S1GameManager>();
            s3 ??= FindFirstObjectByType<S3BuildController>();
            player ??= manager != null ? manager.Player : FindFirstObjectByType<S0PlayerController>();
            if (s3 == null || player == null || manager == null || !s3.IsInitialized) return false;
            if (!AquaOceanWorld.Enabled)
            {
                AquaOceanWorld.Enabled = true;
                foreach (var boundary in FindObjectsByType<Collider>(FindObjectsSortMode.None))
                    if (boundary.name.StartsWith("S1_Boundary_", StringComparison.Ordinal)) boundary.enabled = false;
            }
            if (spatial == null || spatial.Owner != s3) { spatial = new S4RegionSpatialAdapter(this, s3); s3.HullSpatialAdapter = spatial; }
            player.WorldPositionValidator = ValidatePlayerWorldPosition;
            BuildPortalViews();
            return true;
        }

        private bool ValidatePlayerWorldPosition(Vector3 proposed)
        {
            if (!AquaOceanWorld.Enabled || !AquaOceanWorld.Contains(proposed, 0.35f)) return false;
            if (!InExpedition || !Slots.TryGetValue(ActiveRegionId ?? string.Empty, out var slot)) return true;
            // Keep the character inside the active water volume. The margin leaves
            // enough room for the CharacterController capsule without allowing a
            // click destination to cross the regional boundary.
            return Mathf.Abs(proposed.x - slot.origin.x) <= slot.halfExtents.x - 0.45f &&
                Mathf.Abs(proposed.z - slot.origin.z) <= slot.halfExtents.y - 0.45f;
        }

        private void LoadDefinitions()
        {
            content = null;
            var asset = Resources.Load<TextAsset>("S4RegionContent");
            if (asset != null) content = JsonUtility.FromJson<S4RegionContentDatabase>(asset.text);
            if (content == null || S4RegionContentValidator.Validate(content).Count != 0)
            {
                // The authoritative JSON is also assigned by the editor harness when present.
                // Keep a validated ID-only fallback so a player build cannot lose the gates.
                content = new S4RegionContentDatabase { schemaVersion = 1, contractVersion = S4ContractVersion.InterfaceVersion, regions = Array.Empty<S4RegionContentDefinition>(), gates = Array.Empty<S4RegionGateDefinition>() };
            }
            var hazardAsset = Resources.Load<TextAsset>("S4ShallowsHazard");
            shallowsHazard = hazardAsset == null ? new S4TideHazardDefinition
            {
                schemaVersion = 1, contractVersion = S4ContractVersion.InterfaceVersion,
                profileId = "s4.tide.baseline.1", hazardId = "tidal_grounding", regionId = S4RegionIds.Shallows,
                dangerNodeId = "s4.shallows.reef_gap", highValueNodeId = "s4.shallows.barge_hold",
                escapeNodeId = "s4.shallows.exit_channel", escapeRouteId = "s4.shallows.route_safe",
                normalSeconds = 40f, warningSeconds = 20f, lowTideSeconds = 45f,
                contactGraceSeconds = 6f, damageIntervalSeconds = 2f, damagePerTick = 4f,
                groundedMoveMultiplier = 0.45f, dangerRadius = 5.0f, baseMoveSpeed = 3f, testHullHealth = 100f
            } : JsonUtility.FromJson<S4TideHazardDefinition>(hazardAsset.text);
            lootDatabase = LoadJson<S4LootDatabase>("S4LootTables");
            hazardDatabase = LoadJson<S4HazardDatabase>("S4Hazards");
            balanceDatabase = LoadJson<S4BalanceDatabase>("S4Balance");
            balanceRuntime = balanceDatabase == null ? null : new S4BalanceRuntime(balanceDatabase, content);
            if (balanceRuntime == null || !balanceRuntime.IsValid)
                SetStatus("S4 数值配置无效 · 经济审计已停用");
            if (lootDatabase == null || S4AdventureContentValidator.ValidateLoot(lootDatabase).Count != 0) SetStatus("宝箱配置无效 · 奖励系统已停用");
            if (hazardDatabase == null || S4AdventureContentValidator.ValidateHazards(hazardDatabase).Count != 0) SetStatus("环境威胁配置无效 · 危险区域暂不可用");
        }

        private IReadOnlyList<string> ValidateResourceNodeConfiguration() =>
            S4AdventureContentValidator.ValidateResourceNodes(resourceNodeDatabase, content);

        private S4RegionProgress NewRegionProgress(string regionId) => new S4RegionProgress
        {
            regionId = regionId,
            chests = (lootDatabase?.chests ?? Array.Empty<S4ChestDefinition>()).Where(x => x != null && x.regionId == regionId)
                .Select(x => new S4ChestProgress { chestId = x.id }).ToArray(),
            resourceNodes = (resourceNodeDatabase?.nodes ?? Array.Empty<S4ResourceNodeDefinition>()).Where(x => x != null && x.regionId == regionId)
                .Select(x => new S4ResourceNodeProgress { nodeId = x.id }).ToArray()
        };

        private static T LoadJson<T>(string resourceId) where T : class
        {
            var asset = Resources.Load<TextAsset>(resourceId);
            if (asset == null) return null;
            try { return JsonUtility.FromJson<T>(asset.text); }
            catch (Exception) { return null; }
        }

        public bool EnterRegion(string regionId, out string error)
        {
            var entered = TryEnterRegion(regionId, out error);
            if (!entered) SetStatus(DescribeEntryFailure(regionId, error));
            return entered;
        }

        /// <summary>Chooses the authored route used for the current expedition forecast.</summary>
        public bool SelectRoute(string routeId, out string error)
        {
            error = null;
            if (!InExpedition || string.IsNullOrWhiteSpace(ActiveRegionId)) { error = "S4_ROUTE_NO_EXPEDITION"; return false; }
            var route = content?.routes?.FirstOrDefault(x => x != null && x.id == routeId);
            if (route == null || route.regionId != ActiveRegionId) { error = "S4_ROUTE_UNKNOWN"; return false; }
            if (balanceRuntime == null || !balanceRuntime.IsValid || balanceRuntime.FindRoute(routeId) == null) { error = "S4_ROUTE_BALANCE_MISSING"; return false; }
            ActiveRouteId = routeId;
            var plan = balanceRuntime.FindRoute(routeId);
            SetStatus("路线已选择 · " + route.label + " · 建议准备 " +
                string.Join("、", plan.entryCost.Concat(plan.returnCost).Concat(plan.combatCost)
                    .GroupBy(x => x.itemId).Select(x => AquaPlayerText.ItemName(x.Key) + " ×" + x.Sum(y => y.quantity))));
            return true;
        }

        private bool TryEnterRegion(string regionId, out string error)
        {
            error = null;
            if (!EnsureBound()) { error = "S4_SESSION_NOT_READY"; return false; }
            if (InExpedition) { error = "S4_REGION_ALREADY_ACTIVE"; return false; }
            if (!Slots.TryGetValue(regionId ?? string.Empty, out var slot)) { error = S4ErrorCodes.RegionUnknown; return false; }
            if (!manager.CanAct || manager.IsDead) { error = "S4_REGION_PLAYER_UNAVAILABLE"; return false; }
            if (FlatDistance(s3.RaftRoot.position, BaseEntry(regionId)) > 3f && !InsideRegion(slot, s3.RaftRoot.position)) { error = "S4_REGION_ENTRY_REQUIRES_PORTAL"; return false; }
            if (!HasGateItems(regionId, out error)) return false;
            // Reserve clearance on every side before changing any live session
            // state. An asymmetric extension moves the bounds centre off the root.
            var bounds = HullBounds(s3.RaftRoot);
            const float entryClearance = 0.3f;
            // Keep a practical clearance lane for the authored region routes.
            // Ordinary expanded rafts fit comfortably; an injected 40x30 hull
            // must be rejected before changing lifecycle/session state.
            var maxHalfWidth = Mathf.Min(slot.halfExtents.x - entryClearance, 12f);
            var maxHalfDepth = Mathf.Min(slot.halfExtents.y - entryClearance, 9f);
            if (bounds.extents.x > maxHalfWidth || bounds.extents.z > maxHalfDepth)
            { error = "S4_REGION_HULL_TOO_LARGE"; return false; }
            var begin = regionLifecycle.BeginLoad(regionId);
            if (!begin.Succeeded) { error = begin.Code; return false; }
            var complete = regionLifecycle.CompleteLoad(regionId);
            if (!complete.Succeeded) { error = complete.Code; return false; }
            var activate = regionLifecycle.Activate(regionId);
            if (!activate.Succeeded) { error = activate.Code; return false; }
            if (!s3.SetSteering(true)) { regionLifecycle.Hibernate(regionId); regionLifecycle.BeginUnload(regionId); regionLifecycle.CompleteUnload(regionId); error = "S4_REGION_STEERING_REQUIRED"; return false; }
            if (regionId == S4RegionIds.Shallows)
            {
                if (shallowsHazard == null || shallowsHazard.Validate().Count != 0) { regionLifecycle.Hibernate(regionId); regionLifecycle.BeginUnload(regionId); regionLifecycle.CompleteUnload(regionId); error = "S4_REGION_HAZARD_CONFIG_INVALID"; s3.SetSteering(false); return false; }
                tideSession?.Dispose();
                tideSession = new S4HullTideSession(s3.Hull, shallowsHazard, "s3.player.hull", regionLifecycle);
                if (!tideSession.TryEnter(out error)) { tideSession.Dispose(); tideSession = null; regionLifecycle.BeginUnload(regionId); regionLifecycle.CompleteUnload(regionId); s3.SetSteering(false); return false; }
            }
            else tideSession?.Dispose();
            ActiveRegionId = regionId; InExpedition = true;
            ActiveRouteId = content?.regions?.FirstOrDefault(x => x != null && x.id == regionId)?.safeRouteId;
            ResetHazardMovement();
            map.TrySetActiveRegion(regionId, out _);
            map.Discover(slot.poiId);
            map.SetMarked(slot.poiId, true);
            regionProgress[regionId].discovered = true;
            regionEnteredAt = manager.GameSeconds - regionProgress[regionId].explorationSeconds;
            activeHazard = (hazardDatabase?.hazards ?? Array.Empty<S4HazardDefinition>()).FirstOrDefault(x => x != null && x.regionId == regionId);
            if (activeHazard != null)
            {
                hazardWarningRemaining[activeHazard.id] = activeHazard.warningSeconds;
                hazardTickRemaining[activeHazard.id] = activeHazard.damageInterval;
            }
            PrepareRegionEncounters(regionId);
            ActivateRegionView(regionId);
            Physics.SyncTransforms();
            SetStatus("已驶入" + DescribeRegion(regionId) + " · 航行探索，沿原航道驶出或靠近返航浮标按 E");
            return true;
        }

        public bool ExitRegion(out string error)
        {
            var exited = TryExitRegion(out error);
            if (!exited) SetStatus(DescribeFailure(error));
            return exited;
        }

        private bool TryExitRegion(out string error)
        {
            error = null;
            if (!EnsureBound() || !InExpedition || !Slots.TryGetValue(ActiveRegionId ?? string.Empty, out var slot)) { error = "S4_REGION_EXIT_UNAVAILABLE"; return false; }
            var exit = slot.origin + new Vector3(slot.exitOffset.x, 0f, slot.exitOffset.y);
            if (InsideRegion(slot, s3.RaftRoot.position) && !AtOuterEntryBoundary(slot, s3.RaftRoot.position) &&
                FlatDistance(player.Position, exit) > 2.2f) { error = "S4_REGION_EXIT_TOO_FAR"; return false; }
            UpdateExplorationProgress();
            if (tideSession != null && !tideSession.TryHibernate(out error)) return false;
            if (tideSession == null)
            {
                var hibernate = regionLifecycle.Hibernate(ActiveRegionId);
                if (!hibernate.Succeeded) { error = hibernate.Code; return false; }
            }
            var unload = regionLifecycle.BeginUnload(ActiveRegionId);
            if (!unload.Succeeded) { error = unload.Code; return false; }
            var completeUnload = regionLifecycle.CompleteUnload(ActiveRegionId);
            if (!completeUnload.Succeeded) { error = completeUnload.Code; return false; }
            if (tideSession != null) { tideSession.Dispose(); tideSession = null; }
            ResetHazardMovement();
            recentlyExitedRegion = ActiveRegionId;
            map.TrySetActiveRegion(null, out _);
            // Scout crew keeps surveyed POIs flagged on the map after leaving the region;
            // without a scout the marker clears on exit, so this only widens map awareness
            // (a convenience) and never unlocks or skips a region gate.
            if (!s3.IsNpcSkillActive("scout") && Slots.TryGetValue(ActiveRegionId, out var visited)) map.SetMarked(visited.poiId, false);
            InExpedition = false; ActiveRegionId = null;
            if (player != null) player.WorldPositionValidator = null;
            activeHazard = null; bossState = null; bossTarget = null; eliteTarget = null;
            ActiveRouteId = null;
            hazardWarningRenderer = null;
            activeRegionView = null;
            RefreshEnemyAvatars();
            Physics.SyncTransforms(); SetStatus("已驶出区域 · 沿连续海面返航，船体与位置已保留");
            return true;
        }

        private bool IsNearActiveExit()
        {
            if (!InExpedition || player == null || !Slots.TryGetValue(ActiveRegionId ?? string.Empty, out var slot)) return false;
            var exit = slot.origin + new Vector3(slot.exitOffset.x, 0f, slot.exitOffset.y);
            return FlatDistance(player.Position, exit) <= 2.2f;
        }

        /// <summary>
        /// Deterministic hazard/encounter advance for engine acceptance fixtures.
        /// Uses the same tick paths as Update, without wall-clock waiting.
        /// </summary>
        public void AdvanceExpeditionForTest(float seconds)
        {
            if (!EnsureBound() || !InExpedition || seconds <= 0f) return;
            var remaining = seconds;
            while (remaining > 0f)
            {
                var step = Mathf.Min(remaining, 0.25f);
                remaining -= step;
                if (tideSession != null) tideSession.TryAdvance(step, IsShallowsDangerous(), false, out _);
                if (ActiveRegionId != S4RegionIds.Shallows) TickAdventure(step);
                else { UpdateExplorationProgress(); TickConfiguredHazard(step); }
                playerAttackCooldown = Mathf.Max(0f, playerAttackCooldown - step);
                UpdateWarningPresentation();
            }
        }

        public bool TryEnterNearest(out string error)
        {
            error = "S4_REGION_ENTRY_REQUIRES_PORTAL";
            if (!EnsureBound()) { error = "S4_SESSION_NOT_READY"; return false; }
            var nearest = Slots.Values
                .OrderBy(slot => FlatDistance(s3.RaftRoot.position, BaseEntry(slot.id)))
                .FirstOrDefault(slot => FlatDistance(s3.RaftRoot.position, BaseEntry(slot.id)) <= 3f);
            return nearest != null && EnterRegion(nearest.id, out error);
        }

        private bool HandleInteract()
        {
            if (InExpedition)
            {
                if (IsNearActiveExit()) { ExitRegion(out _); return true; }
                // Resolve an actual boss-lair press first (the lair is close to
                // the low-tier parking chest), then let a chest own all other
                // nearby presses. This keeps both hotspots deterministic.
                if (IsNearBossHotspot() && TryInteractEncounterEnvironment()) return true;
                if (TryInteractChest() || TryInteractResourceNode() || TryInteractEncounterEnvironment()) return true;
                if (TryExitRegion(out var error)) return true;
                SetStatus(DescribeFailure(error)); return true;
            }
            if (EnsureBound() && Slots.Values.Any(slot => FlatDistance(s3.RaftRoot.position, BaseEntry(slot.id)) <= 3f))
            { TryEnterNearest(out _); return true; }
            return previousInteract?.Invoke() == true;
        }

        /// <summary>
        /// E while steering. The base blocks world actions during navigation, so
        /// region entry/exit, chests and encounter hotspots take this route instead.
        /// Nothing else from the base (salvage, facilities, build) is reachable here.
        /// </summary>
        private bool HandleNavigationInteract()
        {
            if (!EnsureBound() || !s3.IsSteering) return previousNavigationInteract?.Invoke() == true;
            if (InExpedition)
            {
                if (IsNearActiveExit()) { ExitRegion(out _); return true; }
                // Keep the same deterministic priority while steering.
                if (IsNearBossHotspot() && TryInteractEncounterEnvironment()) return true;
                if (TryInteractChest() || TryInteractResourceNode() || TryInteractEncounterEnvironment()) return true;
                if (TryExitRegion(out var error)) return true;
                SetStatus(DescribeFailure(error)); return true;
            }
            if (Slots.Values.Any(slot => FlatDistance(s3.RaftRoot.position, BaseEntry(slot.id)) <= 3f))
            { TryEnterNearest(out _); return true; }
            return previousNavigationInteract?.Invoke() == true;
        }

        private bool HandlePrimary()
        {
            if (InExpedition && (bossTarget != null && !bossState.Defeated || eliteTarget != null && !eliteTarget.IsDead || enemyTarget != null && !enemyTarget.IsDead))
            {
                if (manager.Inventory.Count("basic_tool") == 0)
                { manager.SetCombatStatus("缺少基础工具 · 靠近基地工作台制作后再挑战"); return true; }
                if (playerAttackCooldown > 0f) return true;
                var target = bossTarget != null && !bossState.Defeated ? bossTarget : eliteTarget != null && !eliteTarget.IsDead ? eliteTarget : enemyTarget;
                var targetPosition = target == bossTarget ? BossPosition(ActiveRegionId) : target == eliteTarget ? ElitePosition(ActiveRegionId) : CurrentEnemyPosition();
                if (FlatDistance(player.Position, targetPosition) > 3f)
                { manager.SetCombatStatus("目标超出攻击范围 · 靠近至 3 米内或按 E 撤退"); return true; }
                var amount = Mathf.Max(5f, S1ConfigRuntime.Current.weaponDamage);
                if (target == bossTarget && bossAttackTelegraphed)
                {
                    if (bossWeakpointRemaining <= 0f)
                    { manager.SetCombatStatus("沉船巨鲨正在攻击前摇 · 闪避，等待暴露弱点再攻击"); return true; }
                    amount *= 2.5f;
                    bossWeakpointRemaining = 0f;
                    bossAttackTelegraphed = false;
                    bossAttackWindup = 0f;
                }
                var before = target.Health;
                target.ApplyDamage(new S4DamagePacket("player:basic_tool", target.TargetId,
                    S4DamageType.Melee, amount));
                playerAttackCooldown = 0.45f;
                if (target == bossTarget)
                {
                    bossState.Advance(target.Health, target.MaxHealth, 0f);
                    var phaseText = bossState.Phase == 2 ? "二阶段" : "一阶段";
                    if (bossState.Defeated) SettleBossReward();
                    else manager.SetCombatStatus("沉船巨鲨" + phaseText + " · " + target.Health.ToString("0") + "/" + target.MaxHealth.ToString("0") + " · 弱点" + (bossWeakpointRemaining > 0f ? "暴露" : "关闭"));
                }
                else
                {
                    if (target == eliteTarget)
                    {
                        if (target.IsDead) SettleEliteReward();
                        else manager.SetCombatStatus("精英护卫受击 · " + target.Health.ToString("0") + "/" + target.MaxHealth.ToString("0") + " · 冲撞倒计时 " + eliteAbilityRemaining.ToString("0.0") + " 秒");
                    }
                    else
                    {
                        enemyAttackTelegraphed = false;
                        if (target.IsDead) SetStatus(GrantSharkDrop());
                        else manager.SetCombatStatus("变异鲨鱼受击 · " + target.Health.ToString("0") + "/" + target.MaxHealth.ToString("0"));
                    }
                }
                RefreshEnemyAvatars();
                return true;
            }
            // 夜潮灰盒体就是 S2 伏击型，交回标准武器管线处理（手枪无需基础工具、近战需工具），
            // 不再由夜潮调度单开一条会吞掉点击的攻击路径。
            return previousPrimary?.Invoke() == true;
        }

        // 变异鲨鱼击退奖励：必掉废料，另有较高概率额外爆出一个战利品宝箱（打捞物 + 金属/弹药）。
        private const float SharkChestDropChance = 0.55f;

        private string GrantSharkDrop()
        {
            var service = manager.InventoryService;
            if (service == null) return "变异鲨鱼已击退 · 航道暂时安全";
            var port = new S4InventoryPortAdapter(service);
            var dropped = new List<string>();
            var scrap = UnityEngine.Random.Range(1, 3); // 1~2
            if (port.TryAdd("enemy_scrap", scrap, out _)) dropped.Add(AquaPlayerText.ItemName("enemy_scrap") + " ×" + scrap);
            var chest = UnityEngine.Random.value <= SharkChestDropChance;
            if (chest)
            {
                var metal = UnityEngine.Random.Range(1, 3); // 1~2
                if (port.TryAdd("metal", metal, out _)) dropped.Add(AquaPlayerText.ItemName("metal") + " ×" + metal);
                var bonusItem = UnityEngine.Random.value < 0.5f ? "plastic" : "ammo";
                var bonusQty = UnityEngine.Random.Range(1, 3); // 1~2
                if (port.TryAdd(bonusItem, bonusQty, out _)) dropped.Add(AquaPlayerText.ItemName(bonusItem) + " ×" + bonusQty);
            }
            if (dropped.Count == 0) return "变异鲨鱼已击退 · 背包已满，未能拾取掉落";
            return (chest ? "变异鲨鱼已击退 · 掉落宝箱：" : "变异鲨鱼已击退 · 掉落：") + string.Join("、", dropped);
        }

        private void PrepareRegionEncounters(string regionId)
        {
            enemyAttackRemaining = 0f; playerAttackCooldown = 0f; eliteAbilityRemaining = 5f; bossAttackRemaining = 6f;
            bossAttackWindup = 0f; bossWeakpointRemaining = 0f; bossAttackTelegraphed = false;
            bossEnvironmentalAnchorUsed = false;
            enemyAttackTelegraphed = false;
            EncounterStatus = string.Empty;
            // A base session (no active region) has no encounter to prepare.
            if (string.IsNullOrEmpty(regionId) || !regionProgress.TryGetValue(regionId, out var progress))
            { eliteTarget = null; bossTarget = null; enemyTarget = null; bossState = null; eliteRewardSettled = false; enemyPositionReady = false; return; }
            enemyTarget = new S4DamageTarget("s4." + regionId + ".mutant_shark", 42f);
            enemyPosition = EnemyPosition(regionId);
            enemyPositionReady = true;
            eliteRewardSettled = progress.eliteDefeated;
            if (regionId == S4RegionIds.SkylineRuins && !progress.eliteDefeated)
            {
                eliteTarget = new S4DamageTarget("s4.elite.archive_guard", 75f);
                EncounterStatus = "废墟精英 · 装甲冲撞 · 可拉开距离撤退";
            }
            else eliteTarget = null;
            if (regionId == S4RegionIds.SkylineRuins && progress.eliteDefeated && !progress.bossDefeated)
            {
                // Once the elite is settled, the boss encounter is armed for the
                // current expedition. A wounded boss resumes with its saved phase;
                // a fresh boss is visible and readable before the player reaches
                // the lair, while E at the lair remains a harmless re-interaction.
                bossTarget = null; bossState = null;
                PrepareBossEncounter();
            }
            else { bossTarget = null; bossState = null; }
        }

        private void TickAdventure(float seconds)
        {
            if (seconds <= 0f) return;
            UpdateExplorationProgress();
            TickConfiguredHazard(seconds);
            enemyAttackRemaining = Mathf.Max(0f, enemyAttackRemaining - seconds);
            if (eliteTarget != null && !eliteTarget.IsDead)
            {
                eliteAbilityRemaining -= seconds;
                if (eliteAbilityRemaining <= 0f)
                {
                    eliteAbilityRemaining = 7f;
                    SetStatus("精英护卫冲撞前摇 · 拉开 2.5 米，雨衣/工具不会阻止冲撞");
                    if (FlatDistance(player.Position, ElitePosition(ActiveRegionId)) <= 2.5f)
                    {
                        manager.SurvivalService.ApplyDamage(8f, "S4_elite_charge");
                        SetStatus("被精英冲撞 · 失去 8 点生命，请立刻撤离或反击");
                    }
                }
            }
            if (enemyTarget != null && !enemyTarget.IsDead)
            {
                AdvanceEnemyChase(seconds);
                var distance = FlatDistance(player.Position, enemyPosition);
                if (distance <= 3.6f)
                {
                    if (!enemyAttackTelegraphed)
                    {
                        enemyAttackRemaining -= seconds;
                        if (enemyAttackRemaining <= 0f)
                        {
                            enemyAttackTelegraphed = true;
                            enemyAttackRemaining = 1.25f;
                            SetStatus("变异鲨鱼攻击前摇 · 1.25 秒接触宽限，转向或按攻击键");
                        }
                    }
                    else
                    {
                        enemyAttackRemaining -= seconds;
                        if (enemyAttackRemaining <= 0f)
                        {
                            manager.SurvivalService.ApplyDamage(7f, "S4_mutant_shark");
                            enemyAttackTelegraphed = false;
                            enemyAttackRemaining = 4f;
                            SetStatus("变异鲨鱼咬击 · 受到 7 点伤害");
                        }
                    }
                }
                else if (distance > 4.4f)
                {
                    enemyAttackTelegraphed = false;
                    enemyAttackRemaining = Mathf.Max(0f, enemyAttackRemaining);
                }
            }
            if (bossTarget != null && !bossState.Defeated)
            {
                bossState.Advance(bossTarget.Health, bossTarget.MaxHealth, seconds);
                if (bossAttackTelegraphed)
                {
                    bossAttackWindup -= seconds;
                    bossWeakpointRemaining = Mathf.Max(0f, bossAttackWindup);
                    if (bossAttackWindup <= 0f)
                    {
                        if (FlatDistance(player.Position, BossPosition(ActiveRegionId)) <= 3.2f)
                            manager.SurvivalService.ApplyDamage(bossState.Phase == 1 ? 10f : 16f, "S4_wreck_shark_charge");
                        bossAttackTelegraphed = false; bossAttackRemaining = bossState.Phase == 1 ? 6f : 4.5f;
                        bossWeakpointRemaining = 0f;
                        SetStatus("沉船巨鲨冲锋结束 · 等待下一次明显前摇");
                    }
                }
                else
                {
                    bossAttackRemaining -= seconds;
                    if (bossAttackRemaining <= 0f)
                    {
                        bossAttackTelegraphed = true; bossAttackWindup = 2f; bossWeakpointRemaining = 2f;
                        SetStatus("沉船巨鲨蓄力 2 秒 · 正面弱点暴露，可攻击或撤退");
                    }
                }
            }
            PersistEncounterProgress();
        }

        private const float EnemyAggroRange = 7f;
        private const float EnemyChaseSpeed = 1.7f;
        private const float EnemyContactRange = 1.8f;

        private Vector3 CurrentEnemyPosition() =>
            enemyPositionReady ? enemyPosition :
            !string.IsNullOrEmpty(ActiveRegionId) && Slots.ContainsKey(ActiveRegionId) ? EnemyPosition(ActiveRegionId) : Vector3.zero;

        // The region shark used to stand on a fixed point and only drain HP when the player
        // wandered into range — a "monster standing in a painting". Give it a simple aggro-gated
        // chase: it closes on and faces the player once inside the aggro radius, stops at contact
        // range, and stays inside the region. It is slower than the character (1.7 vs 4), so the
        // player can still kite and disengage.
        private void AdvanceEnemyChase(float seconds)
        {
            if (!enemyPositionReady || seconds <= 0f || player == null) return;
            if (string.IsNullOrEmpty(ActiveRegionId) || !Slots.TryGetValue(ActiveRegionId, out var slot)) return;
            var toPlayer = player.Position - enemyPosition; toPlayer.y = 0f;
            var distance = toPlayer.magnitude;
            if (distance <= EnemyAggroRange && distance > EnemyContactRange)
            {
                var stepLength = Mathf.Min(EnemyChaseSpeed * seconds, distance - EnemyContactRange);
                enemyPosition += toPlayer / Mathf.Max(0.0001f, distance) * stepLength;
                enemyPosition.x = Mathf.Clamp(enemyPosition.x, slot.origin.x - slot.halfExtents.x + 0.5f, slot.origin.x + slot.halfExtents.x - 0.5f);
                enemyPosition.z = Mathf.Clamp(enemyPosition.z, slot.origin.z - slot.halfExtents.y + 0.5f, slot.origin.z + slot.halfExtents.y - 0.5f);
            }
            SyncEnemyAvatarTransform();
        }

        private void SyncEnemyAvatarTransform()
        {
            if (!enemyPositionReady || string.IsNullOrEmpty(ActiveRegionId)) return;
            if (!worldViews.TryGetValue(ActiveRegionId, out var view) || view == null) return;
            var child = view.transform.Find("S4_TECH_GRAYBOX_MUTANT_SHARK_" + ActiveRegionId);
            if (child == null) return;
            child.position = enemyPosition + Vector3.up * 0.38f;
            var face = player != null ? player.Position - enemyPosition : Vector3.zero; face.y = 0f;
            if (face.sqrMagnitude > 0.0001f) child.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
        }

        private void TickConfiguredHazard(float seconds)
        {
            if (activeHazard == null || !InExpedition || ActiveRegionId != activeHazard.regionId) return;
            var position = HazardPosition(activeHazard);
            var inside = FlatDistance(player.Position, position) <= activeHazard.radius;
            var warned = hazardWarningRemaining.TryGetValue(activeHazard.id, out var warning) ? warning : activeHazard.warningSeconds;
            if (!inside)
            {
                hazardWarningRemaining[activeHazard.id] = activeHazard.warningSeconds;
                hazardTickRemaining[activeHazard.id] = activeHazard.damageInterval;
                ApplyHazardMovement(false);
                return;
            }
            if (warned > 0f)
            {
                warned = Mathf.Max(0f, warned - seconds); hazardWarningRemaining[activeHazard.id] = warned;
                if (warned <= 0f) SetStatus(activeHazard.warning + " " + activeHazard.retreatHint);
                ApplyHazardMovement(false);
                return;
            }
            // Warning expired while still inside: the penalty phase is active.
            ApplyHazardMovement(true);
            var remaining = hazardTickRemaining.TryGetValue(activeHazard.id, out var tick) ? tick - seconds : activeHazard.damageInterval - seconds;
            if (remaining <= 0f)
            {
                var multiplier = !string.IsNullOrEmpty(activeHazard.counterItemId) && manager.Inventory.Count(activeHazard.counterItemId) > 0
                    ? activeHazard.protectedDamageMultiplier : 1f;
                manager.SurvivalService.ApplyDamage(activeHazard.damage * multiplier, activeHazard.id);
                remaining = activeHazard.damageInterval;
                SetStatus("环境伤害 · " + activeHazard.retreatHint);
            }
            hazardTickRemaining[activeHazard.id] = remaining;
        }

        /// <summary>
        /// Movement disruption for configured hazards (mangrove root snare, garbage
        /// cross-current, ...). The shallows tide session owns its own multiplier, so
        /// this only drives the hull when no tide session is bound.
        /// </summary>
        private void ApplyHazardMovement(bool penalised)
        {
            if (tideSession != null || s3?.Hull == null) return;
            var target = penalised && activeHazard != null && activeHazard.movementDisruption ? HazardMoveMultiplier : 1f;
            if (Mathf.Abs(hazardMoveMultiplier - target) < 0.0001f) return;
            if (s3.Hull.TrySetEnvironmentMovementMultiplier(target)) hazardMoveMultiplier = target;
        }
        public bool HazardMovementPenaltyActive => tideSession == null && hazardMoveMultiplier < 0.999f;
        private const float HazardMoveMultiplier = 0.5f;
        private float hazardMoveMultiplier = 1f;

        private void ResetHazardMovement()
        {
            if (hazardMoveMultiplier >= 0.999f) return;
            if (s3?.Hull != null) s3.Hull.TrySetEnvironmentMovementMultiplier(1f);
            hazardMoveMultiplier = 1f;
        }

        private bool TryInteractChest()
        {
            if (chests == null) return false;
            var nearby = chests.Definitions.Where(x => x.regionId == ActiveRegionId)
                .Select(x => new { Definition = x, Position = ChestPosition(x) })
                .OrderBy(x => FlatDistance(player.Position, x.Position)).FirstOrDefault();
            if (nearby == null || FlatDistance(player.Position, nearby.Position) > 2f) return false;
            if (nearby.Definition.id == "s4.skyline_ruins.gold_archive" && !regionProgress[S4RegionIds.SkylineRuins].bossDefeated)
            { SetStatus("金箱被沉船巨鲨守卫 · 击败巨鲨后开启"); return true; }
            if (nearby.Definition.id == "s4.skyline_ruins.elite_cache" && !regionProgress[S4RegionIds.SkylineRuins].eliteDefeated)
            { SetStatus("银箱由废墟精英守卫 · 击败精英后开启"); return true; }
            // TryOpen can generate the authoritative drop before inventory insertion
            // succeeds.  In that case it returns PickupNoSpace/PickupPartial, while
            // the player has still started the chest opening interaction.  Drive the
            // presentation from the persisted generated transition so the opening
            // sequence cannot be skipped when the bag is full.
            var before = chests.GetProgress(nearby.Definition.id);
            var result = chests.TryOpen(nearby.Definition.id, manager.GameSeconds, new S4InventoryPortAdapter(manager.InventoryService));
            var after = chests.GetProgress(nearby.Definition.id);
            if (result.Succeeded || (before != null && after != null && !before.generated && after.generated))
                ChestInteractionStarted?.Invoke(nearby.Definition.id);
            if (result.Code == S4ErrorCodes.PickupConsumed) SetStatus("该宝箱已搜索完毕");
            else if (result.Succeeded && result.FullyConsumed)
            {
                var details = string.Join("、", result.Granted.Select(x => AquaPlayerText.ItemName(x.ItemId) + " ×" + x.Quantity));
                SetStatus(DescribeTier(nearby.Definition.tier) + "宝箱开启 · " + (string.IsNullOrEmpty(details) ? "奖励已领取" : details));
            }
            else if (result.Code == S4ErrorCodes.PickupPartial)
                SetStatus("背包空间不足 · 已领取部分物资，保留的 " + string.Join("、", result.Remaining.Select(x => AquaPlayerText.ItemName(x.ItemId) + " ×" + x.Quantity)) + " 仍在箱中");
            else if (result.Code == S4ErrorCodes.PickupNoSpace)
                SetStatus("背包空间不足 · 宝箱物资仍保留，整理背包后再按 E");
            else SetStatus("宝箱交互 · " + result.Code);
            return true;
        }

        private bool TryInteractResourceNode()
        {
            if (resourceNodes == null) return false;
            var nearby = resourceNodes.Definitions.Where(x => x.regionId == ActiveRegionId)
                .Select(x => new { Definition = x, Position = ResourceNodePosition(x) })
                .OrderBy(x => FlatDistance(player.Position, x.Position)).FirstOrDefault();
            if (nearby == null || FlatDistance(player.Position, nearby.Position) > 1.9f) return false;
            var result = resourceNodes.TryGather(nearby.Definition.id, new S4InventoryPortAdapter(manager.InventoryService));
            if (result.Code == S4ErrorCodes.PickupConsumed) SetStatus(nearby.Definition.label + "已采集完毕 · 本存档不会刷新");
            else if (result.Succeeded && result.FullyConsumed)
            {
                var details = string.Join("、", result.Granted.Select(x => AquaPlayerText.ItemName(x.ItemId) + " ×" + x.Quantity));
                SetStatus("采集" + nearby.Definition.label + " · " + details);
            }
            else if (result.Code == S4ErrorCodes.PickupPartial)
                SetStatus("背包空间不足 · 已领取部分物资，剩余资源仍在采集点");
            else if (result.Code == S4ErrorCodes.PickupNoSpace)
                SetStatus("背包空间不足 · " + nearby.Definition.label + "仍在原地，整理背包后按 E");
            else SetStatus("采集" + nearby.Definition.label + " · " + result.Code);
            SyncResourceNodeViews(activeRegionView);
            return true;
        }

        private static string DescribeTier(string tier) => tier switch
        {
            "iron" => "铁", "copper" => "铜", "silver" => "银", "gold" => "金", _ => tier
        };

        private bool TryInteractEncounterEnvironment()
        {
            if (ActiveRegionId == S4RegionIds.SkylineRuins && eliteTarget != null && eliteTarget.IsDead)
                SettleEliteReward();
            if (ActiveRegionId == S4RegionIds.SkylineRuins && bossTarget != null && bossState != null &&
                !bossState.Defeated && FlatDistance(player.Position, BossPosition(ActiveRegionId)) <= 2.2f &&
                !IsNearBossEnvironmentHotspot())
            {
                SetStatus("沉船巨鲨已锁定 · 两阶段前摇可读，按攻击键命中弱点或沿出口撤退");
                return true;
            }
            if (ActiveRegionId == S4RegionIds.SkylineRuins && bossTarget == null &&
                regionProgress[S4RegionIds.SkylineRuins].eliteDefeated && !regionProgress[S4RegionIds.SkylineRuins].bossDefeated &&
                FlatDistance(player.Position, BossPosition(ActiveRegionId)) <= 2.2f)
            {
                PrepareBossEncounter();
                SetStatus("沉船巨鲨现身 · 阶段 " + BossPhase + " · 观察前摇，攻击弱点或撤离");
                return true;
            }
            if (bossState == null || bossTarget == null || bossState.Defeated || !bossState.RetreatWindowOpen ||
                FlatDistance(player.Position, BossEnvironmentPosition(ActiveRegionId)) > 2.1f) return false;
            if (bossEnvironmentalAnchorUsed || !bossState.TryUseEnvironment()) { SetStatus("环境锚点本次已使用"); return true; }
            bossEnvironmentalAnchorUsed = true;
            bossTarget.ApplyDamage(new S4DamagePacket("environment:falling_bridge", bossTarget.TargetId,
                S4DamageType.Environment, 18f));
            SetStatus("放下断裂桥架 · 沉船巨鲨受创，撤退窗口延长");
            PersistEncounterProgress();
            return true;
        }

        private bool IsNearBossHotspot()
        {
            return InExpedition && ActiveRegionId == S4RegionIds.SkylineRuins &&
                   FlatDistance(player.Position, BossPosition(ActiveRegionId)) <= 2.2f;
        }

        private bool IsNearBossEnvironmentHotspot()
        {
            if (!InExpedition || ActiveRegionId != S4RegionIds.SkylineRuins ||
                bossState == null || !bossState.RetreatWindowOpen) return false;
            var environmentDistance = FlatDistance(player.Position, BossEnvironmentPosition(ActiveRegionId));
            var bossDistance = FlatDistance(player.Position, BossPosition(ActiveRegionId));
            return environmentDistance <= 2.1f && environmentDistance < bossDistance;
        }

        private void PrepareBossEncounter()
        {
            if (!InExpedition || ActiveRegionId != S4RegionIds.SkylineRuins) return;
            bossState = new S4BossEncounterState();
            var savedHealth = regionProgress[ActiveRegionId].bossHealth;
            bossTarget = new S4DamageTarget("s4.boss.wreck_shark", 180f);
            if (savedHealth > 0f && savedHealth < bossTarget.MaxHealth)
            {
                bossTarget.ApplyDamage(new S4DamagePacket("restore", bossTarget.TargetId,
                    S4DamageType.Environment, bossTarget.MaxHealth - savedHealth));
                if (regionProgress[ActiveRegionId].bossPhase > 0)
                    bossState.Restore(regionProgress[ActiveRegionId].bossPhase,
                        regionProgress[ActiveRegionId].bossRetreatWindowRemaining, false, false);
            }
            bossTarget.Died += _ => { bossState?.Advance(0f, 180f, 0f); SettleBossReward(); };
            EncounterStatus = "沉船巨鲨 · 两阶段 · 冲锋前摇时击中弱点，保留撤退窗口";
        }

        private void SettleEliteReward()
        {
            if (eliteRewardSettled) return;
            eliteRewardSettled = true;
            regionProgress[S4RegionIds.SkylineRuins].eliteDefeated = true;
            SetStatus("精英护卫已击败 · 银箱已解锁 · 按 E 搜寻专属奖励");
            RefreshEnemyAvatars();
        }

        private void SettleBossReward()
        {
            if (bossState == null || !bossState.TrySettleReward()) return;
            regionProgress[S4RegionIds.SkylineRuins].bossDefeated = true;
            // The gold cache is unlocked by the boss, while the configured chest still owns the one-time reward.
            SetStatus("沉船巨鲨已击败 · 金箱路线已解锁，奖励仅结算一次" + (bossEnvironmentalAnchorUsed ? " · 利用过断桥环境" : ""));
            RefreshEnemyAvatars();
        }

        private void PersistEncounterProgress()
        {
            if (!InExpedition || ActiveRegionId != S4RegionIds.SkylineRuins) return;
            var progress = regionProgress[ActiveRegionId];
            if (bossState != null && bossTarget != null)
            {
                progress.bossHealth = bossTarget.Health; progress.bossPhase = bossState.Phase;
                progress.bossRetreatWindowRemaining = bossState.RetreatSecondsRemaining;
                progress.bossDefeated = bossState.Defeated;
            }
        }

        private void UpdateExplorationProgress()
        {
            if (!InExpedition || !regionProgress.TryGetValue(ActiveRegionId ?? string.Empty, out var progress)) return;
            progress.explorationSeconds = Math.Max(progress.explorationSeconds, manager.GameSeconds - regionEnteredAt);
        }

        private string BuildMapSummary()
        {
            var explored = S4RegionIds.All.Where(id => regionProgress.TryGetValue(id, out var value) && value.discovered)
                .Select(DescribeRegion).ToArray();
            var poiText = map?.Capture().PoiStates.Where(x => x.Discovered && x.Marked).Select(x => x.PoiId).ToArray() ?? Array.Empty<string>();
            var result = "已探索区域：" + (explored.Length == 0 ? "暂无" : string.Join("、", explored)) + " · 已标记地标：" + (poiText.Length == 0 ? "暂无" : string.Join("、", poiText));
            if (activeHazard != null && InExpedition) result += " · 危险点：" + activeHazard.nodeId;
            if (hasDeathLocation) result += " · 最近死亡位置已记录 (" + deathLocation.x.ToString("0.0") + "," + deathLocation.z.ToString("0.0") + ")";
            if (InExpedition && Slots.TryGetValue(ActiveRegionId ?? string.Empty, out var slot) && player != null)
            {
                var exit = slot.origin + new Vector3(slot.exitOffset.x, 0f, slot.exitOffset.y);
                result += " · 返航出口距离 " + FlatDistance(player.Position, exit).ToString("0.0") + " 米";
            }
            return result;
        }

        private static string DescribeRegion(string regionId) => regionId switch
        {
            S4RegionIds.Shallows => "浅滩",
            S4RegionIds.Mangrove => "红树林",
            S4RegionIds.GarbageCurrent => "垃圾洋流带",
            S4RegionIds.SkylineRuins => "摩天楼废墟",
            _ => regionId
        };

        private static Vector3 ChestPosition(S4ChestDefinition chest)
        {
            var origin = Slots[chest.regionId].origin;
            // Each chest sits on a different route leg. Positions deliberately use
            // the expanded outer lanes so the player must traverse the region to
            // discover the reward instead of seeing every marker at entry.
            switch (chest.id)
            {
                case "s4.shallows.iron_supply": return origin + new Vector3(-12f, 0f, 7f);
                case "s4.shallows.copper_barge": return origin + new Vector3(11f, 0f, -6f);
                case "s4.mangrove.iron_supply": return origin + new Vector3(-12f, 0f, -7f);
                case "s4.mangrove.silver_camp": return origin + new Vector3(10f, 0f, 7f);
                case "s4.garbage_current.copper_supply": return origin + new Vector3(-11f, 0f, 7f);
                case "s4.garbage_current.silver_wreck": return origin + new Vector3(12f, 0f, -7f);
                case "s4.skyline_ruins.silver_parking": return origin + new Vector3(-8f, 0f, -6f);
                // Keep the elite cache outside the boss lair's 2 m interaction
                // radius. The two hotspots are on separate route legs.
                case "s4.skyline_ruins.elite_cache": return origin + new Vector3(-5f, 0f, 4f);
                case "s4.skyline_ruins.gold_archive": return origin + new Vector3(8f, 0f, -5f);
            }
            switch (chest.regionId)
            {
                case S4RegionIds.Shallows: return origin + (chest.tier == "copper" ? new Vector3(11f, 0f, -6f) : new Vector3(-12f, 0f, 7f));
                case S4RegionIds.Mangrove: return origin + (chest.tier == "silver" ? new Vector3(10f, 0f, 7f) : new Vector3(-12f, 0f, -7f));
                case S4RegionIds.GarbageCurrent: return origin + (chest.tier == "silver" ? new Vector3(12f, 0f, -7f) : new Vector3(-11f, 0f, 7f));
                default: return origin + (chest.tier == "gold" ? new Vector3(8f, 0f, -5f) : new Vector3(-8f, 0f, -6f));
            }
        }

        private static Vector3 ResourceNodePosition(S4ResourceNodeDefinition node)
        {
            var origin = Slots[node.regionId].origin;
            var primary = node.id != null && (node.id.EndsWith("01", StringComparison.Ordinal) || node.id.Contains("salvage") || node.id.Contains("root"));
            var local = primary ? new Vector2(-8.5f, 5.2f) : new Vector2(8.5f, -5.2f);
            return origin + new Vector3(local.x + node.offset.x * 0.35f, 0f, local.y + node.offset.y * 0.35f);
        }

        private static Vector3 HazardPosition(S4HazardDefinition hazard)
        {
            var local = hazard.regionId switch
            {
                S4RegionIds.Shallows => new Vector2(6.5f, -4.5f),
                S4RegionIds.Mangrove => new Vector2(5.5f, 5.5f),
                S4RegionIds.GarbageCurrent => new Vector2(-6.5f, 5.5f),
                S4RegionIds.SkylineRuins => new Vector2(-5.5f, -4.5f),
                _ => Vector2.zero
            };
            return Slots[hazard.regionId].origin + new Vector3(local.x, 0f, local.y);
        }
        private static Vector3 HazardPosition(S4TideHazardDefinition hazard) =>
            hazard == null || !Slots.TryGetValue(hazard.regionId ?? string.Empty, out var slot)
                ? Vector3.zero : slot.origin + new Vector3(6.5f, 0f, -4.5f);
        private static Vector3 EnemyPosition(string regionId)
        {
            var local = regionId switch
            {
                S4RegionIds.Shallows => new Vector2(8.5f, 7.2f),
                S4RegionIds.Mangrove => new Vector2(-8.5f, 7.2f),
                S4RegionIds.GarbageCurrent => new Vector2(8.5f, 6.8f),
                S4RegionIds.SkylineRuins => new Vector2(-9.5f, 7.5f),
                _ => Vector2.zero
            };
            return Slots[regionId].origin + new Vector3(local.x, 0f, local.y);
        }
        private static Vector3 ElitePosition(string regionId) => Slots[regionId].origin + new Vector3(2f, 0f, 5.5f);
        // Keep the lair and collapsing-bridge anchor away from the blue exit
        // radius so an E press at the boss hotspot cannot silently evacuate.
        private static Vector3 BossPosition(string regionId) => Slots[regionId].origin + new Vector3(5f, 0f, 5.5f);
        private static Vector3 BossEnvironmentPosition(string regionId) => Slots[regionId].origin + new Vector3(2.8f, 0f, 6.7f);

        private static Vector3 BaseEntry(string regionId)
        {
            return Slots.TryGetValue(regionId ?? "", out var slot) ? slot.origin + new Vector3(slot.entryOffset.x, 0f, slot.entryOffset.y) : Vector3.zero;
        }

        private void BuildPortalViews()
        {
            if (worldViews.Count > 0) return;
            foreach (var slot in Slots.Values)
            {
                var regionView = CreateRegionView(slot.id);
                worldViews[slot.id] = regionView;
                regionView.SetActive(true);
                var portal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                portal.name = "S4_FORMAL_ENTRY_" + slot.id;
                portal.transform.position = BaseEntry(slot.id) + Vector3.up * 0.08f;
                portal.transform.localScale = new Vector3(1.3f, 0.08f, 1.3f);
                var renderer = portal.GetComponent<Renderer>();
                if (renderer != null) renderer.material.color = new Color(0.12f, 0.65f, 0.75f);
                ApplyCompatibleMaterials(portal);
                RemoveMarkerCollider(portal);
                portalViews[slot.id] = portal;
            }
            RefreshEnemyAvatars();
        }

        private void ActivateRegionView(string regionId)
        {
            activeRegionView = worldViews[regionId];
            activeRegionView.SetActive(true);
            SyncResourceNodeViews(activeRegionView);
            RefreshEnemyAvatars();
            // The region views persist between visits, so snap the shark avatar back to its
            // freshly-reset encounter position instead of leaving it wherever it last chased.
            SyncEnemyAvatarTransform();
            BindWarningRenderer();
        }

        // The graybox enemy avatars are placed in every region view, but a combat body only
        // makes sense while the player is inside that region and the logical target is alive.
        // Showing them everywhere, all the time, is what reads as "monsters standing in a
        // painting" during open-sea navigation; gate them to the active expedition instead.
        private void RefreshEnemyAvatars()
        {
            foreach (var slot in Slots.Values)
            {
                if (!worldViews.TryGetValue(slot.id, out var view) || view == null) continue;
                var inThisRegion = InExpedition && ActiveRegionId == slot.id;
                SetAvatarVisible(view, "S4_TECH_GRAYBOX_MUTANT_SHARK_" + slot.id,
                    inThisRegion && enemyTarget != null && !enemyTarget.IsDead);
                if (slot.id == S4RegionIds.SkylineRuins)
                {
                    SetAvatarVisible(view, "S4_TECH_GRAYBOX_ELITE_GUARD",
                        inThisRegion && eliteTarget != null && !eliteTarget.IsDead);
                    // The boss body is a region landmark that is present from first
                    // entry; only the live fight spawns later (after the elite falls).
                    // Gate it on being in-region and not yet defeated, independent of
                    // whether the combat target exists, so it is visible on entry but
                    // still hidden during open-sea navigation and once beaten.
                    SetAvatarVisible(view, "S4_TECH_GRAYBOX_WRECK_SHARK_BOSS",
                        inThisRegion && !BossDefeated);
                }
            }
        }

        private static void SetAvatarVisible(GameObject view, string childName, bool visible)
        {
            var child = view.transform.Find(childName);
            if (child != null && child.gameObject.activeSelf != visible) child.gameObject.SetActive(visible);
        }

        private void SyncResourceNodeViews(GameObject view)
        {
            if (view == null || resourceNodes == null) return;
            foreach (var definition in resourceNodes.Definitions)
            {
                if (definition.regionId != ActiveRegionId) continue;
                var marker = view.transform.Find("S4_TECH_GRAYBOX_RESOURCE_NODE_" + definition.id);
                if (marker != null) marker.gameObject.SetActive(!resourceNodes.GetProgress(definition.id).depleted);
            }
        }

        private void BindWarningRenderer()
        {
            hazardWarningRenderer = null;
            lastTidePhase = S4TidePhase.Dormant; lastContactWarning = 0d; hazardWarningAnnounced = false;
            if (activeRegionView == null) return;
            foreach (var renderer in activeRegionView.GetComponentsInChildren<Renderer>(true))
                if (renderer.gameObject.name.StartsWith("S4_GRAYBOX_WARNING_", StringComparison.Ordinal)) { hazardWarningRenderer = renderer; break; }
        }

        private static GameObject CreateRegionView(string regionId)
        {
            var slot = Slots[regionId];
            var view = new GameObject("S4_FORMAL_REGION_" + regionId);
            view.SetActive(false);
            try
            {
                var water = GameObject.CreatePrimitive(PrimitiveType.Cube);
                water.name = "S4_REGION_WATER_SPACE"; water.transform.SetParent(view.transform, false);
                water.transform.position = slot.origin + Vector3.down * 0.18f;
                water.transform.localScale = new Vector3(slot.halfExtents.x * 2f, 0.2f, slot.halfExtents.y * 2f);
                var waterRenderer = water.GetComponent<Renderer>();
                if (waterRenderer != null) waterRenderer.material.color = new Color(0.08f, 0.36f, 0.47f, 0.9f);
                RemoveMarkerCollider(water);
                CreateRegionMarker(view.transform, "S4_REGION_ENTRY", slot.origin + new Vector3(slot.entryOffset.x, 0.12f, slot.entryOffset.y), new Color(0.25f, 0.85f, 0.75f));
                CreateRegionMarker(view.transform, "S4_REGION_EXIT", slot.origin + new Vector3(slot.exitOffset.x, 0.12f, slot.exitOffset.y), new Color(0.35f, 0.85f, 1f));
                var chestDb = LoadJson<S4LootDatabase>("S4LootTables");
                foreach (var chest in (chestDb?.chests ?? Array.Empty<S4ChestDefinition>()).Where(x => x != null && x.regionId == regionId))
                {
                    var color = chest.tier switch
                    {
                        "iron" => new Color(0.42f, 0.36f, 0.29f), "copper" => new Color(0.68f, 0.34f, 0.19f),
                        "silver" => new Color(0.63f, 0.72f, 0.78f), _ => new Color(0.92f, 0.66f, 0.13f)
                    };
                    var chestObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    chestObject.name = "S4_GRAYBOX_CHEST_" + chest.id;
                    chestObject.transform.SetParent(view.transform, false);
                    chestObject.transform.position = ChestPosition(chest) + Vector3.up * 0.35f;
                    chestObject.transform.localScale = new Vector3(0.78f, 0.62f, 0.62f);
                    var chestRenderer = chestObject.GetComponent<Renderer>(); if (chestRenderer != null) chestRenderer.material.color = color;
                    RemoveMarkerCollider(chestObject);
                }
                var resourceDb = LoadJson<S4ResourceNodeDatabase>("S4ResourceNodes");
                foreach (var node in (resourceDb?.nodes ?? Array.Empty<S4ResourceNodeDefinition>()).Where(x => x != null && x.regionId == regionId))
                {
                    var resource = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    resource.name = "S4_TECH_GRAYBOX_RESOURCE_NODE_" + node.id;
                    resource.transform.SetParent(view.transform, false);
                    resource.transform.position = ResourceNodePosition(node) + Vector3.up * 0.3f;
                    resource.transform.localScale = new Vector3(0.48f, 0.42f, 0.48f);
                    var resourceRenderer = resource.GetComponent<Renderer>();
                    if (resourceRenderer != null) resourceRenderer.material.color = new Color(0.3f, 0.68f, 0.42f);
                    // The node is skinned as a solid rock/reef, so keep its collider: a visible
                    // reef that stops you is intuitive, not the invisible "air wall" the earlier
                    // report was about. The raft's region adapter treats any solid collider as an
                    // obstacle (IsObstacle), and the on-foot character sweeps against it too, so
                    // both actors are blocked by the same rocks — consistent, which is what the
                    // raft/character air-wall parity actually requires. Harvest stays proximity-
                    // based, so a solid node is still gathered from the adjacent tile.
                }
                var hazard = (LoadJson<S4HazardDatabase>("S4Hazards")?.hazards ?? Array.Empty<S4HazardDefinition>()).FirstOrDefault(x => x != null && x.regionId == regionId);
                if (hazard != null)
                {
                    var warning = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    warning.name = "S4_GRAYBOX_WARNING_" + hazard.id;
                    warning.transform.SetParent(view.transform, false);
                    warning.transform.position = HazardPosition(hazard) + Vector3.up * 0.035f;
                    warning.transform.localScale = new Vector3(hazard.radius * 2f, 0.035f, hazard.radius * 2f);
                    var warningRenderer = warning.GetComponent<Renderer>(); if (warningRenderer != null) warningRenderer.material.color = new Color(0.85f, 0.22f, 0.12f, 0.65f);
                    RemoveMarkerCollider(warning);
                }
                if (regionId == S4RegionIds.SkylineRuins)
                {
                    var elite = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    elite.name = "S4_TECH_GRAYBOX_ELITE_GUARD";
                    elite.transform.SetParent(view.transform, false); elite.transform.position = ElitePosition(regionId) + Vector3.up * 0.35f;
                    elite.transform.localScale = new Vector3(0.8f, 0.48f, 0.8f);
                    var eliteRenderer = elite.GetComponent<Renderer>(); if (eliteRenderer != null) eliteRenderer.material.color = new Color(0.55f, 0.28f, 0.18f);
                    RemoveMarkerCollider(elite);
                    var boss = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    boss.name = "S4_TECH_GRAYBOX_WRECK_SHARK_BOSS";
                    boss.transform.SetParent(view.transform, false); boss.transform.position = BossPosition(regionId) + Vector3.up * 0.45f;
                    boss.transform.localScale = new Vector3(1.25f, 0.72f, 1.85f);
                    var bossRenderer = boss.GetComponent<Renderer>(); if (bossRenderer != null) bossRenderer.material.color = new Color(0.22f, 0.32f, 0.38f);
                    RemoveMarkerCollider(boss);
                    var anchor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    anchor.name = "S4_TECH_GRAYBOX_COLLAPSING_BRIDGE_ANCHOR";
                    anchor.transform.SetParent(view.transform, false); anchor.transform.position = BossEnvironmentPosition(regionId) + Vector3.up * 0.18f;
                    anchor.transform.localScale = new Vector3(0.55f, 0.3f, 0.55f);
                    var anchorRenderer = anchor.GetComponent<Renderer>(); if (anchorRenderer != null) anchorRenderer.material.color = new Color(0.82f, 0.42f, 0.12f);
                    RemoveMarkerCollider(anchor);
                }
                var enemy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                enemy.name = "S4_TECH_GRAYBOX_MUTANT_SHARK_" + regionId;
                enemy.transform.SetParent(view.transform, false);
                enemy.transform.position = EnemyPosition(regionId) + Vector3.up * 0.38f;
                enemy.transform.localScale = new Vector3(1.4f, 0.45f, 2.1f);
                var enemyRenderer = enemy.GetComponent<Renderer>();
                if (enemyRenderer != null) enemyRenderer.material.color = new Color(0.34f, 0.44f, 0.46f);
                RemoveMarkerCollider(enemy);
                var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
                obstacle.name = "S4_REGION_COLLISION_REEF"; obstacle.transform.SetParent(view.transform, false);
                // Keep the reef in the outer shallows lane so a full S3 hull can
                // leave the entry volume, navigate around it, and reach the exit.
                obstacle.transform.position = slot.origin + new Vector3(1.5f, 0.3f, -3.35f); obstacle.transform.localScale = new Vector3(2.2f, 0.6f, 0.2f);
                var obstacleRenderer = obstacle.GetComponent<Renderer>();
                if (obstacleRenderer != null) obstacleRenderer.material.color = new Color(0.27f, 0.24f, 0.2f);
                BuildRegionEnvironment(view.transform, regionId, slot.origin);
                ApplyCompatibleMaterials(view);
                return view;
            }
            catch { Destroy(view); throw; }
        }

        private static void ApplyCompatibleMaterials(GameObject root)
        {
            var template = CompatibleMaterialTemplate();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var color = renderer.sharedMaterial != null ? renderer.sharedMaterial.color : Color.white;
                var material = template != null ? new Material(template) : null;
                if (material == null) continue; // Leave the primitive's own material rather than risk a null-shader (magenta) swap.
                material.name = "S4_Compatible_" + renderer.name;
                ApplyTint(material, color);
                renderer.sharedMaterial = material;
            }
        }

        // The active render pipeline's shaders are always included in the build, so sourcing the template
        // from it avoids the magenta error shader that Shader.Find produces when a URP shader was stripped.
        private static Material CompatibleMaterialTemplate()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline != null)
            {
                if (pipeline.defaultShader != null) return new Material(pipeline.defaultShader);
                if (pipeline.defaultMaterial != null) return new Material(pipeline.defaultMaterial);
            }
            var shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Unlit/Color");
            return shader != null ? new Material(shader) : null;
        }

        // Built-in shaders tint through _Color while URP shaders tint through _BaseColor; set whichever exists.
        private static void ApplyTint(Material material, Color color)
        {
            if (material == null) return;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        }

        private static void BuildRegionEnvironment(Transform parent, string regionId, Vector3 origin)
        {
            var random = new System.Random(regionId == S4RegionIds.Shallows ? 41 : regionId == S4RegionIds.Mangrove ? 73 : regionId == S4RegionIds.GarbageCurrent ? 107 : 139);
            var key = regionId == S4RegionIds.Shallows ? "reef" : regionId == S4RegionIds.Mangrove ? "mangrove" : regionId == S4RegionIds.GarbageCurrent ? "debris" : "ruin";
            var extents = Slots[regionId].halfExtents;
            var edgeX = extents.x - 2.5f;
            var edgeZ = extents.y - 2.5f;
            var entryLocal = Slots[regionId].entryOffset;
            var propScale = key == "ruin" ? new Vector3(2.2f, 1.4f, 1.8f) : new Vector3(1.8f, 0.7f, 1.5f);
            for (var i = 0; i < 40; i++)
            {
                var side = i % 4;
                var x = side < 2 ? (side == 0 ? -edgeX : edgeX) + (float)random.NextDouble() * 2f - 1f : (float)random.NextDouble() * (edgeX * 2f) - edgeX;
                var z = side >= 2 ? (side == 2 ? -edgeZ : edgeZ) + (float)random.NextDouble() * 1.5f - 0.75f : (float)random.NextDouble() * (edgeZ * 2f) - edgeZ;
                if (InProtectedLane(x, z, edgeX, edgeZ, entryLocal)) continue;
                if (side < 2 && Mathf.Abs(x - entryLocal.x) < 6f && Mathf.Abs(z - entryLocal.y) < 10f) continue;
                SpawnScenery(parent, "S4_SCENERY_" + key + "_" + i, origin + new Vector3(x, 0f, z), propScale, key);
            }
            // A signature "land" feature per region: a scaled central mass flanked by a
            // cluster of props so each enlarged rectangle reads as a real island/complex
            // instead of empty water with a lone marker. Each feature anchor is placed in
            // the quadrant opposite the entry lane and clear of the +x,+z encounter cluster,
            // so it never seals the entry approach, the escape corridor or the lair.
            var featureLocal = regionId switch
            {
                S4RegionIds.Shallows => new Vector3(-4f, 0f, -9f),
                S4RegionIds.Mangrove => new Vector3(6f, 0f, -9f),
                S4RegionIds.GarbageCurrent => new Vector3(-9f, 0f, 2f),
                _ => new Vector3(-10f, 0f, -7f)
            };
            BuildLandFeature(parent, regionId, origin, key, featureLocal, extents, random);
        }

        // Shore lanes, the entry approach and the authored escape corridor must stay clear
        // for hull steering and post-restore egress; shared by every scenery placement pass.
        private static bool InProtectedLane(float x, float z, float edgeX, float edgeZ, Vector2 entryLocal)
        {
            if (Mathf.Abs(x) < 3f && Mathf.Abs(z) > edgeZ - 2f || Mathf.Abs(z) < 6f && Mathf.Abs(x) > edgeX - 2f) return true;
            if (new Vector2(x - entryLocal.x, z - entryLocal.y).sqrMagnitude < 64f) return true;
            var horizontalEntry = Mathf.Abs(entryLocal.x) >= Mathf.Abs(entryLocal.y);
            return horizontalEntry
                ? Mathf.Sign(entryLocal.x) * (x - (entryLocal.x + 6f)) >= 0f && Mathf.Abs(z - entryLocal.y) < 5.5f
                : Mathf.Sign(entryLocal.y) * (z - (entryLocal.y + 6f)) >= 0f && Mathf.Abs(x - entryLocal.x) < 5.5f;
        }

        private static void SpawnScenery(Transform parent, string name, Vector3 position, Vector3 scale, string key)
        {
            var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prop.name = name;
            prop.transform.SetParent(parent, true);
            prop.transform.position = position;
            prop.transform.localScale = scale;
            var propCollider = prop.GetComponent<BoxCollider>();
            if (propCollider != null) propCollider.center = new Vector3(0f, key == "ruin" ? 0.7f : 0.35f, 0f);
        }

        private static void BuildLandFeature(Transform parent, string regionId, Vector3 origin, string key,
            Vector3 featureLocal, Vector2 extents, System.Random random)
        {
            var edgeX = extents.x - 2.5f;
            var edgeZ = extents.y - 2.5f;
            var entryLocal = Slots[regionId].entryOffset;
            var landmark = GameObject.CreatePrimitive(PrimitiveType.Cube);
            landmark.name = "S4_SCENERY_" + (regionId == S4RegionIds.Shallows ? "wreck" : regionId == S4RegionIds.Mangrove ? "mangrove" : regionId == S4RegionIds.GarbageCurrent ? "container" : "bridge") + "_LANDMARK";
            landmark.transform.SetParent(parent, true);
            landmark.transform.position = origin + featureLocal;
            // Enlarged so the central mass is a legible island/building/wreck, not a chip.
            landmark.transform.localScale = key == "ruin" ? new Vector3(6f, 3.2f, 4.5f) : new Vector3(5.5f, 2.2f, 4.5f);
            var landmarkCollider = landmark.GetComponent<BoxCollider>();
            if (landmarkCollider != null) landmarkCollider.center = new Vector3(0f, 0.5f, 0f);
            // Ring the central mass with a tighter cluster (grove / debris field / ruin
            // blocks) so the "land area" fills a real footprint around the landmark.
            for (var i = 0; i < 14; i++)
            {
                var angle = (float)(random.NextDouble() * Math.PI * 2.0);
                var radius = 5f + (float)random.NextDouble() * 5f;
                var x = featureLocal.x + Mathf.Cos(angle) * radius;
                var z = featureLocal.z + Mathf.Sin(angle) * radius * 0.8f;
                if (Mathf.Abs(x) > edgeX || Mathf.Abs(z) > edgeZ) continue;
                if (InProtectedLane(x, z, edgeX, edgeZ, entryLocal)) continue;
                var tall = 0.8f + (float)random.NextDouble() * (key == "mangrove" ? 2.4f : key == "ruin" ? 2.0f : 1.0f);
                var footprint = 1.1f + (float)random.NextDouble() * 1.1f;
                SpawnScenery(parent, "S4_SCENERY_" + key + "_cluster_" + i,
                    origin + new Vector3(x, 0f, z), new Vector3(footprint, tall, footprint), key);
            }
        }

        private static void CreateRegionMarker(Transform parent, string name, Vector3 position, Color color)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = name; marker.transform.SetParent(parent, true); marker.transform.position = position;
            marker.transform.localScale = new Vector3(0.65f, 0.12f, 0.65f);
            var renderer = marker.GetComponent<Renderer>(); if (renderer != null) renderer.material.color = color;
            RemoveMarkerCollider(marker);
        }

        private static void RemoveMarkerCollider(GameObject marker)
        {
            var collider = marker.GetComponent<Collider>();
            collider.enabled = false; // Destroy is deferred; never block the commit/entry frame.
            Destroy(collider);
        }

        private string[] RequiredGateItems(string regionId)
        {
            var gates = content?.gates ?? Array.Empty<S4RegionGateDefinition>();
            var gate = gates.FirstOrDefault(candidate => candidate != null && candidate.regionId == regionId);
            var requiredItems = gate?.requiredItemIds;
            // A player build without the Resources copy still keeps the frozen
            // gate contract as a defensive fallback; normal builds use JSON.
            if (requiredItems == null)
            {
                requiredItems = regionId switch
                {
                    S4RegionIds.Shallows => new[] { "hook" },
                    S4RegionIds.Mangrove => new[] { "raincoat" },
                    S4RegionIds.GarbageCurrent => new[] { "basic_tool" },
                    S4RegionIds.SkylineRuins => new[] { "basic_tool", "raincoat" },
                    _ => Array.Empty<string>()
                };
            }
            return requiredItems.Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>
        /// Player-facing entry requirement line that always lists every gate item
        /// (not just the first missing one) with its carried/missing state, and
        /// points at the workbench so the player knows exactly what to craft.
        /// </summary>
        private string BuildGateHint(string regionId)
        {
            var required = RequiredGateItems(regionId);
            if (required.Length == 0) return "进入" + DescribeRegion(regionId) + "无需额外装备。";
            var parts = required.Select(id =>
                AquaPlayerText.ItemName(id) + (manager.Inventory != null && manager.Inventory.Count(id) >= 1 ? "（已携带）" : "（缺）"));
            var missing = required.Where(id => manager.Inventory == null || manager.Inventory.Count(id) < 1)
                .Select(AquaPlayerText.ItemName).ToArray();
            var hint = "进入" + DescribeRegion(regionId) + "需携带：" + string.Join("、", parts) + "。";
            if (missing.Length > 0)
                hint += "缺少" + string.Join("、", missing) + " · 请在木筏工作台制作后随身携带再进入。";
            return hint;
        }

        private string DescribeEntryFailure(string regionId, string error) =>
            error != null && error.StartsWith("S4_GATE_MISSING", StringComparison.Ordinal) ? BuildGateHint(regionId) : DescribeFailure(error);

        private bool HasGateItems(string regionId, out string error)
        {
            error = null;
            if (manager.Inventory == null) { error = "S4_REGION_INVENTORY_MISSING"; return false; }
            foreach (var itemId in RequiredGateItems(regionId))
            {
                if (manager.Inventory.Count(itemId) >= 1) continue;
                error = "S4_GATE_MISSING_" + itemId.ToUpperInvariant();
                return false;
            }
            return true;
        }

        private bool IsShallowsDangerous()
        {
            if (!InExpedition || ActiveRegionId != S4RegionIds.Shallows || tideSession == null) return false;
            var hazard = shallowsHazard;
            return hazard != null && FlatDistance(player.Position, HazardPosition(hazard)) <= hazard.dangerRadius;
        }

        public void ExtendSave(S1SaveData data)
        {
            if (data == null || !IsReadyToSave) throw new InvalidOperationException("S4_SAVE_NOT_READY");
            data.s4ExpeditionPayload = JsonUtility.ToJson(CapturePayload());
        }

        public Action PrepareRestore(S1SaveData data)
        {
            CancelPreparedRestore();
            if (!EnsureBound()) throw new InvalidOperationException("S4_SESSION_NOT_READY");
            var candidate = new PreparedExpedition { map = new S4MapDiscoveryState(), regions = new S4RegionLifecycle() };
            if (data == null || string.IsNullOrWhiteSpace(data.s4ExpeditionPayload))
            {
                candidate.map.ImportS2(new S4LegacyS2AreaSnapshot(data != null && data.shallowsDiscovered, data != null && data.poiDiscovered));
                candidate.progress = S4RegionIds.All.ToDictionary(id => id, NewRegionProgress, StringComparer.Ordinal);
                candidate.chests = lootDatabase != null && S4AdventureContentValidator.ValidateLoot(lootDatabase).Count == 0
                    ? new S4ChestSystem(lootDatabase, S1ConfigRuntime.Current?.gameDaySeconds ?? 1440d) : null;
                candidate.resourceNodes = resourceNodeDatabase != null && ValidateResourceNodeConfiguration().Count == 0
                    ? new S4ResourceNodeSystem(resourceNodeDatabase) : null;
            }
            else
            {
                var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(data.s4ExpeditionPayload);
                if (!ValidatePayload(payload, out var error) || !ValidateEnvelope(data, payload, out error))
                    throw new InvalidOperationException(error);
                if (!string.IsNullOrEmpty(payload.activeRouteId) && (!payload.inExpedition ||
                    !(content?.routes ?? Array.Empty<S4RegionRouteDefinition>()).Any(x => x != null && x.id == payload.activeRouteId && x.regionId == payload.activeRegionId)))
                    throw new InvalidOperationException("S4_SAVE_ROUTE_INVALID");
                candidate.routeId = payload.activeRouteId;
                candidate.progress = BuildProgressCandidate(payload.regionProgress);
                var chestStates = candidate.progress.Values.SelectMany(x => x.chests ?? Array.Empty<S4ChestProgress>()).ToArray();
                candidate.chests = lootDatabase != null && S4AdventureContentValidator.ValidateLoot(lootDatabase).Count == 0
                    ? new S4ChestSystem(lootDatabase, chestStates, S1ConfigRuntime.Current?.gameDaySeconds ?? 1440d) : null;
                var savedResourceNodes = candidate.progress.Values.SelectMany(x => x.resourceNodes ?? Array.Empty<S4ResourceNodeProgress>()).ToArray();
                candidate.resourceNodes = resourceNodeDatabase != null && ValidateResourceNodeConfiguration().Count == 0
                    ? new S4ResourceNodeSystem(resourceNodeDatabase, savedResourceNodes) : null;
                candidate.hasDeathLocation = payload.hasDeathLocation;
                candidate.deathLocation = payload.deathLocation;
                var states = (payload.poiStates ?? Array.Empty<S4ExpeditionPoiSave>())
                    .Select(x => new S4PoiStateSnapshot(x.poiId, x.discovered, x.marked, x.dangerous, x.known));
                var restored = candidate.map.Restore(new S4MapSaveSnapshot(S4ContractVersion.MapSaveVersion,
                    payload.inExpedition ? payload.activeRegionId : null, states));
                if (!restored.Succeeded) throw new InvalidOperationException(restored.Code);
                if (payload.inExpedition)
                {
                    candidate.regionId = payload.activeRegionId;
                    candidate.regions.BeginLoad(candidate.regionId);
                    candidate.regions.CompleteLoad(candidate.regionId);
                    candidate.regions.Activate(candidate.regionId);
                    var candidateHull = s3.PreparedRestoreHull;
                    if (candidateHull == null) throw new InvalidOperationException("S4_BASE_RESTORE_NOT_PREPARED");
                    try
                    {
                        if (candidate.regionId == S4RegionIds.Shallows)
                        {
                            // Bind to S3's candidate, not the live hull, and use
                            // the same loaded hazard definition as normal entry.
                            candidate.tide = new S4HullTideSession(candidateHull, shallowsHazard, "s3.player.hull", candidate.regions);
                            if (!candidate.tide.TryRestore(payload.hullTide, out error)) throw new InvalidOperationException(error);
                            candidate.regions = (S4RegionLifecycle)candidate.tide.Regions;
                        }
                        candidate.view = null; // Persistent world scenery is reused after the transaction commits.
                    }
                    catch { candidate.tide?.Dispose(); if (candidate.view != null) Destroy(candidate.view); throw; }
                }
            }
            preparedRestore = candidate;
            return () => CommitRestore(candidate);
        }

        public void CancelPreparedRestore()
        {
            if (preparedRestore == null) return;
            preparedRestore.tide?.Dispose();
            if (preparedRestore.view != null) Destroy(preparedRestore.view);
            preparedRestore = null;
        }

        public void ReceiveSession(S1SaveData data)
        {
            if (data == null) ResetAfterRestore();
        }

        private S4ExpeditionSavePayload CapturePayload()
        {
            var payload = new S4ExpeditionSavePayload { inExpedition = InExpedition, activeRegionId = ActiveRegionId, activeRouteId = ActiveRouteId,
                hullPosition = s3.RaftRoot.position, playerPosition = player.Position, playerFacing = player.Facing,
                sessionSeconds = manager.GameSeconds, hasDeathLocation = hasDeathLocation, deathLocation = deathLocation };
            payload.poiStates = map.Capture().PoiStates.Select(x => new S4ExpeditionPoiSave { poiId = x.PoiId, discovered = x.Discovered, marked = x.Marked, dangerous = x.Dangerous, known = x.Known }).ToArray();
            UpdateExplorationProgress();
            var allChests = chests?.Capture() ?? Array.Empty<S4ChestProgress>();
            var allResourceNodes = resourceNodes?.Capture() ?? Array.Empty<S4ResourceNodeProgress>();
            payload.regionProgress = regionProgress.Values.OrderBy(x => x.regionId, StringComparer.Ordinal).Select(x => new S4RegionProgress
            {
                regionId = x.regionId, discovered = x.discovered, eliteDefeated = x.eliteDefeated,
                bossDefeated = x.bossDefeated, bossHealth = x.bossHealth, bossPhase = x.bossPhase,
                bossRetreatWindowRemaining = x.bossRetreatWindowRemaining, explorationSeconds = x.explorationSeconds,
                chests = allChests.Where(chest => (lootDatabase?.chests ?? Array.Empty<S4ChestDefinition>()).Any(definition => definition.id == chest.chestId && definition.regionId == x.regionId))
                    .Select(CloneChestProgress).ToArray(),
                resourceNodes = allResourceNodes.Where(node => (resourceNodeDatabase?.nodes ?? Array.Empty<S4ResourceNodeDefinition>()).Any(definition => definition.id == node.nodeId && definition.regionId == x.regionId))
                    .Select(CloneResourceNodeProgress).ToArray()
            }).ToArray();
            if (tideSession != null && InExpedition) payload.hullTide = tideSession.Capture();
            return payload;
        }

        private void CommitRestore(PreparedExpedition candidate)
        {
            // Everything that can reject a snapshot or allocate a session/view
            // completed in PrepareRestore, before S1/S3 swapped their live state.
            if (!ReferenceEquals(preparedRestore, candidate)) return;
            preparedRestore = null;
            ResetRuntimeOnly();
            map = candidate.map; regionLifecycle = candidate.regions; tideSession = candidate.tide;
            regionProgress.Clear();
            if (candidate.progress != null) foreach (var pair in candidate.progress) regionProgress.Add(pair.Key, pair.Value);
            chests = candidate.chests;
            resourceNodes = candidate.resourceNodes;
            hasDeathLocation = candidate.hasDeathLocation; deathLocation = candidate.deathLocation;
            ActiveRegionId = candidate.regionId; InExpedition = candidate.regionId != null;
            ActiveRouteId = InExpedition ? candidate.routeId ?? content?.regions?.FirstOrDefault(x => x != null && x.id == ActiveRegionId)?.safeRouteId : null;
            if (InExpedition) regionEnteredAt = manager.GameSeconds - regionProgress[ActiveRegionId].explorationSeconds;
            PrepareRegionEncounters(ActiveRegionId);
            activeRegionView = InExpedition ? worldViews[ActiveRegionId] : null;
            if (activeRegionView != null)
            {
                activeRegionView.SetActive(true);
                SyncResourceNodeViews(activeRegionView);
            }
            RefreshEnemyAvatars();
            BindWarningRenderer();
            // Death, a destroyed hull or missing completed deck is a valid
            // stopped session, not a failed restore after a partial commit.
            var steeringRestored = InExpedition && s3.TryRebindSteeringAfterRestore();
            Physics.SyncTransforms();
            SetStatus(!InExpedition ? "存档已恢复 · 当前在基地" : steeringRestored ?
                "读档完成 · 区域与驾驶状态已恢复" : "区域进度已恢复 · 当前停止驾驶");
        }

        private void ResetAfterRestore() { ResetRuntimeOnly(); map = new S4MapDiscoveryState(); status = "S4 新会话 · 区域入口已就绪"; }

        private void ResetRuntimeOnly()
        {
            if (tideSession != null) { tideSession.Dispose(); tideSession = null; }
            ResetHazardMovement();
            if (!string.IsNullOrWhiteSpace(ActiveRegionId))
            {
                regionLifecycle?.Hibernate(ActiveRegionId);
                regionLifecycle?.BeginUnload(ActiveRegionId);
                regionLifecycle?.CompleteUnload(ActiveRegionId);
            }
            InExpedition = false; ActiveRegionId = null; ActiveRouteId = null;
            if (player != null) player.WorldPositionValidator = null;
            s3?.SetSteering(false);
            regionLifecycle = new S4RegionLifecycle();
            activeRegionView = null;
        }

        private static bool ValidatePayload(S4ExpeditionSavePayload payload, out string error)
        {
            error = null;
            if (payload == null || payload.version != 1 || payload.contractVersion != S4ContractVersion.InterfaceVersion) { error = "S4_SAVE_PAYLOAD_INVALID"; return false; }
            // Unity serializes null inline classes as a tree of default fields.
            // Old v1 base/non-shallows saves contain this empty tide shell.
            if ((!payload.inExpedition || payload.activeRegionId != S4RegionIds.Shallows) && IsEmptyTideSnapshot(payload.hullTide))
                payload.hullTide = null;
            if (payload.inExpedition && !S4RegionIds.IsKnown(payload.activeRegionId)) { error = "S4_SAVE_ACTIVE_REGION_INVALID"; return false; }
            if (payload.inExpedition && payload.activeRegionId == S4RegionIds.Shallows && payload.hullTide == null)
            { error = "S4_SAVE_ACTIVE_REGION_INVALID"; return false; }
            if ((!payload.inExpedition && !string.IsNullOrEmpty(payload.activeRegionId)) ||
                (payload.hullTide != null && (!payload.inExpedition || payload.activeRegionId != S4RegionIds.Shallows ||
                    payload.hullTide.regionState != (int)S4RegionState.Active)))
            { error = "S4_SAVE_ACTIVE_REGION_INVALID"; return false; }
            if (!Finite(payload.hullPosition) || !Finite(payload.playerPosition) || !Finite(payload.playerFacing) ||
                payload.playerFacing.y != 0f || new Vector2(payload.playerFacing.x, payload.playerFacing.z).magnitude < 0.99f ||
                double.IsNaN(payload.sessionSeconds) || double.IsInfinity(payload.sessionSeconds) || payload.sessionSeconds < 0d) { error = "S4_SAVE_PAYLOAD_NUMERIC"; return false; }
            if (payload.inExpedition && Slots.TryGetValue(payload.activeRegionId, out var slot))
            {
                // Keep a restored hull inside its finite region volume even when
                // the S1 envelope itself is otherwise numerically valid.
                if (!AquaOceanWorld.Contains(payload.hullPosition) ||
                    FlatDistance(payload.playerPosition, payload.hullPosition) > 8f)
                { error = "S4_SAVE_REGION_POSITION_INVALID"; return false; }
            }
            if (payload.hasDeathLocation && !Finite(payload.deathLocation)) { error = "S4_SAVE_DEATH_LOCATION_INVALID"; return false; }
            var regionIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var progress in payload.regionProgress ?? Array.Empty<S4RegionProgress>())
            {
                if (progress == null || !S4RegionIds.IsKnown(progress.regionId) || !regionIds.Add(progress.regionId) ||
                    !Finite(progress.bossHealth) || progress.bossHealth < 0f || progress.bossHealth > 180f ||
                    progress.bossPhase < 0 || progress.bossPhase > 2 || !Finite(progress.bossRetreatWindowRemaining) ||
                    progress.bossRetreatWindowRemaining < 0f || progress.bossRetreatWindowRemaining > 30f ||
                    double.IsNaN(progress.explorationSeconds) || double.IsInfinity(progress.explorationSeconds) || progress.explorationSeconds < 0d)
                { error = "S4_SAVE_REGION_PROGRESS_INVALID"; return false; }
                var nodeIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var node in progress.resourceNodes ?? Array.Empty<S4ResourceNodeProgress>())
                {
                    if (node == null || string.IsNullOrWhiteSpace(node.nodeId) || !nodeIds.Add(node.nodeId) || node.depleted && !node.generated ||
                        node.generated && !node.depleted && (node.remaining == null || node.remaining.Length == 0) ||
                        (node.remaining ?? Array.Empty<S4LootEntryDefinition>()).Any(item => item == null || string.IsNullOrWhiteSpace(item.itemId) || item.quantity <= 0))
                    { error = "S4_SAVE_RESOURCE_NODE_INVALID"; return false; }
                }
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var poi in payload.poiStates ?? Array.Empty<S4ExpeditionPoiSave>())
                if (poi == null || string.IsNullOrWhiteSpace(poi.poiId) || !ids.Add(poi.poiId)) { error = "S4_SAVE_POI_INVALID"; return false; }
            return true;
        }

        private static bool IsEmptyTideSnapshot(S4HullTideSnapshot snapshot)
        {
            if (snapshot == null) return true;
            var ship = snapshot.ship;
            var hull = ship?.hull;
            var tide = snapshot.tide;
            return snapshot.version == 0 && string.IsNullOrEmpty(snapshot.contractVersion) && snapshot.regionState == 0 &&
                (ship == null || string.IsNullOrEmpty(ship.targetId) && !ship.deathSettled) &&
                (hull == null || hull.version == 0 && hull.health == 0f && hull.collisionCooldown == 0f) &&
                (tide == null || (tide.version == 0 || tide.version == 1) && string.IsNullOrEmpty(tide.hazardId) &&
                    string.IsNullOrEmpty(tide.regionId) && string.IsNullOrEmpty(tide.profileId) && string.IsNullOrEmpty(tide.targetId) &&
                    tide.elapsedSeconds == 0d && tide.exposureSeconds == 0d && tide.damageRemainderSeconds == 0d && !tide.inDanger);
        }

        private static bool ValidateEnvelope(S1SaveData data, S4ExpeditionSavePayload payload, out string error)
        {
            error = null;
            if (data.baseWorld == null) { error = "S4_SAVE_BASE_MISSING"; return false; }
            // These fields were captured in the same frame from one authority.
            // Never silently pick one of two conflicting copies during commit.
            if (!payload.hullPosition.Equals(data.baseWorld.hullPosition)) { error = "S4_SAVE_HULL_POSITION_CONFLICT"; return false; }
            if (!payload.playerPosition.Equals(data.position) || !payload.playerFacing.Equals(data.facing))
            { error = "S4_SAVE_PLAYER_CONFLICT"; return false; }
            // The nested JSON payload and the live double can differ by decimal round-trip noise.
            // Keep genuine clock conflicts rejected, while allowing sub-microsecond serialization error.
            if (Math.Abs(payload.sessionSeconds - data.gameSeconds) > .000001d) { error = "S4_SAVE_CLOCK_CONFLICT"; return false; }
            if (payload.hullTide != null && (payload.hullTide.ship?.hull == null ||
                payload.hullTide.ship.hull.health != data.baseWorld.hullHealth))
            { error = "S4_SAVE_HULL_HEALTH_CONFLICT"; return false; }
            return true;
        }

        private static string DescribeFailure(string error) => error switch
        {
            "S4_GATE_MISSING_HOOK" => "缺少抓钩：请携带抓钩后进入浅滩。",
            "S4_GATE_MISSING_RAINCOAT" => "缺少雨衣：请先在工作台制作雨衣并随身携带。",
            "S4_GATE_MISSING_BASIC_TOOL" => "缺少基础工具：请先在工作台制作基础工具并随身携带。",
            "S4_REGION_ENTRY_REQUIRES_PORTAL" => "请先驾驶木筏靠近对应的区域入口。",
            "S4_REGION_HULL_TOO_LARGE" => "船体过大，入口没有足够的航行空间；请调整扩建甲板后再进入。",
            "S4_REGION_STEERING_REQUIRED" => "无法驾驶：请站在空闲甲板上，并确认扩展甲板已完工、船体已维修。",
            "S4_REGION_EXIT_TOO_FAR" => "尚未到达出口：请靠近蓝色出口标记后撤离。",
            "S4_REGION_ALREADY_ACTIVE" => "请先撤离当前区域，再选择新的目的地。",
            "S4_REGION_PLAYER_UNAVAILABLE" => "当前无法进入区域：请恢复角色状态后重试。",
            _ => "区域暂时无法通行，请确认船体和角色已就绪后重试。"
        };
        private static string DescribeTidePhase(S4TidePhase phase) => phase switch
        {
            S4TidePhase.Dormant => "休眠",
            S4TidePhase.Normal => "正常",
            S4TidePhase.Warning => "预警",
            S4TidePhase.LowTide => "低潮",
            _ => phase.ToString()
        };
        private static bool Finite(Vector3 value) => !(float.IsNaN(value.x) || float.IsInfinity(value.x) || float.IsNaN(value.y) || float.IsInfinity(value.y) || float.IsNaN(value.z) || float.IsInfinity(value.z));
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static S4ChestProgress CloneChestProgress(S4ChestProgress source) => new S4ChestProgress
        {
            chestId = source.chestId, generated = source.generated, opened = source.opened,
            refreshCount = source.refreshCount, lastOpenedAt = source.lastOpenedAt,
            remaining = (source.remaining ?? Array.Empty<S4LootEntryDefinition>()).Where(x => x != null)
                .Select(x => new S4LootEntryDefinition { itemId = x.itemId, quantity = x.quantity }).ToArray()
        };
        private static S4ResourceNodeProgress CloneResourceNodeProgress(S4ResourceNodeProgress source) => new S4ResourceNodeProgress
        {
            nodeId = source.nodeId, generated = source.generated, depleted = source.depleted,
            remaining = (source.remaining ?? Array.Empty<S4LootEntryDefinition>()).Where(x => x != null)
                .Select(x => new S4LootEntryDefinition { itemId = x.itemId, quantity = x.quantity }).ToArray()
        };

        private Dictionary<string, S4RegionProgress> BuildProgressCandidate(IEnumerable<S4RegionProgress> saved)
        {
            var candidate = S4RegionIds.All.ToDictionary(id => id, NewRegionProgress, StringComparer.Ordinal);
            foreach (var state in saved ?? Enumerable.Empty<S4RegionProgress>())
            {
                if (state == null || !candidate.ContainsKey(state.regionId)) throw new InvalidOperationException("S4_SAVE_REGION_PROGRESS_INVALID");
                var expectedNodeIds = (resourceNodeDatabase?.nodes ?? Array.Empty<S4ResourceNodeDefinition>())
                    .Where(x => x != null && x.regionId == state.regionId).Select(x => x.id).ToHashSet(StringComparer.Ordinal);
                foreach (var node in state.resourceNodes ?? Array.Empty<S4ResourceNodeProgress>())
                    if (node == null || !expectedNodeIds.Contains(node.nodeId)) throw new InvalidOperationException("S4_SAVE_RESOURCE_NODE_INVALID");
                candidate[state.regionId] = new S4RegionProgress
                {
                    regionId = state.regionId, discovered = state.discovered, eliteDefeated = state.eliteDefeated,
                    bossDefeated = state.bossDefeated, bossHealth = state.bossHealth, bossPhase = state.bossPhase,
                    bossRetreatWindowRemaining = state.bossRetreatWindowRemaining,
                    explorationSeconds = state.explorationSeconds,
                    chests = (state.chests ?? Array.Empty<S4ChestProgress>()).Select(CloneChestProgress).ToArray(),
                    resourceNodes = (state.resourceNodes ?? Array.Empty<S4ResourceNodeProgress>()).Select(CloneResourceNodeProgress).ToArray()
                };
            }
            return candidate;
        }
        private static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        private void SetStatus(string value) { status = value; statusRemaining = 4f; }

        private void OnGUI()
        {
            if (ImguiSuppressed || !EnsureBound() || !manager.CanAct || manager.InventoryPanelOpen || s3.IsBasePanelOpen) return;
            var area = new Rect(18f, Screen.height - 158f, Mathf.Min(700f, Screen.width - 36f), 72f);
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label(NavigationHint);
            GUILayout.Label(HazardHint);
            GUILayout.EndArea();
        }

        private void OnDestroy()
        {
            CancelPreparedRestore();
            nightWaves?.Dispose(); nightWaves = null;
            if (interactHooked) S1GameManager.InteractOverride = previousInteract;
            if (navigationHooked) S1GameManager.NavigationInteractOverride = previousNavigationInteract;
            if (primaryHooked) S1GameManager.PrimaryActionOverride = previousPrimary;
            S1GameManager.PlayerDied -= HandlePlayerDied;
            if (ReferenceEquals(S1GameManager.SaveParticipant, this)) S1GameManager.SaveParticipant = null;
            if (player != null) player.WorldPositionValidator = null;
            if (s3 != null && s3.HullSpatialAdapter == spatial) s3.HullSpatialAdapter = null;
            tideSession?.Dispose(); tideSession = null;
            foreach (var view in portalViews.Values) if (view != null) Destroy(view);
            portalViews.Clear();
            foreach (var view in worldViews.Values) if (view != null) Destroy(view);
            worldViews.Clear(); AquaOceanWorld.Enabled = false;
            if (alertClip != null) Destroy(alertClip);
            if (Current == this) Current = null;
        }

        private sealed class S4RegionSpatialAdapter : IS3HullSpatialAdapter, IS3HullRecoverySpatialAdapter
        {
            private readonly S4RegionExpeditionController controller;
            public readonly S3BuildController Owner;
            public string LastStatus { get; private set; }
            public S4RegionSpatialAdapter(S4RegionExpeditionController controller, S3BuildController owner) { this.controller = controller; Owner = owner; }
            public bool TryValidateMove(Vector3 currentHullPosition, Vector3 delta, Transform hullRoot, S0PlayerController actor, out string reason)
            {
                reason = null; LastStatus = null;
                var bounds = HullBounds(hullRoot);
                var nextCenter = bounds.center + delta;
                var nextRegion = Slots.Values.FirstOrDefault(slot => InsideRegion(slot,currentHullPosition + delta));
                if (nextRegion != null && nextRegion.id != controller.ActiveRegionId && !controller.HasGateItems(nextRegion.id,out var gateError))
                { reason = controller.BuildGateHint(nextRegion.id); LastStatus = reason; return false; }
                if (!AquaOceanWorld.Contains(nextCenter - new Vector3(bounds.extents.x, 0f, bounds.extents.z)) ||
                    !AquaOceanWorld.Contains(nextCenter + new Vector3(bounds.extents.x, 0f, bounds.extents.z)))
                {
                    reason = "世界边界：无法继续航行"; LastStatus = reason; return false;
                }
                // Both the base and expedition paths must reach obstacle checks.
                // The overlap covers an initial penetration or an obstacle wholly
                // inside the destination volume that a sweep alone could miss.
                var hits = Physics.BoxCastAll(bounds.center, bounds.extents * 0.98f, delta.normalized, Quaternion.identity, delta.magnitude + 0.01f, ~0, QueryTriggerInteraction.Ignore);
                var overlaps = Physics.OverlapBox(nextCenter, bounds.extents * 0.98f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                var current = new Bounds(bounds.center, bounds.size * 0.98f);
                var next = new Bounds(nextCenter, current.size);
                var improved = false;
                var penetrating = false;
                bool Blocks(Collider collider)
                {
                    if (!IsObstacle(collider, hullRoot, actor)) return false;
                    var before = OverlapVolume(current, collider.bounds);
                    var after = OverlapVolume(next, collider.bounds);
                    if (before <= .000001f)
                    {
                        if (after > .000001f) return true;
                        var sweep = hits.FirstOrDefault(hit => hit.collider == collider);
                        if (sweep.collider == null) return false;
                        // PhysX reports a zero-distance hit when starting against a reef.
                        // Permit separating from that contact, while keeping sweeps through new obstacles blocked.
                        return sweep.distance > .0001f || Vector3.Dot(delta, current.center - collider.bounds.center) < 0f ||
                            EscapeDepth(next, collider.bounds) >= EscapeDepth(current, collider.bounds) - .00001f;
                    }
                    penetrating = true;
                    if (after < before - .000001f || (after <= before + .000001f &&
                        EscapeDepth(next, collider.bounds) < EscapeDepth(current, collider.bounds) - .00001f))
                    { improved = true; return false; }
                    // Neutral contact with a second reef must not prevent escaping the first one.
                    return after > before + .000001f || EscapeDepth(next, collider.bounds) > EscapeDepth(current, collider.bounds) + .00001f;
                }
                var touching = Physics.OverlapBox(bounds.center, current.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                var colliders = hits.Select(hit => hit.collider).Concat(overlaps).Concat(touching).Distinct().ToArray();
                var blockers = colliders.Where(Blocks).ToArray();
                if (blockers.Length > 0 || (penetrating && !improved))
                { reason = "船体空间受阻：调整航向"; LastStatus = reason; return false; }
                return true;
            }

            public bool TryFindRepairRecovery(Transform hullRoot, S0PlayerController actor, out Vector3 offset)
            {
                offset = Vector3.zero;
                var position = hullRoot.position;
                for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Mathf.PI / 4f;
                    if (TryValidateMove(position, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .12f,
                        hullRoot, actor, out _)) return false; // A normal steering escape is already available.
                }
                var bounds = HullBounds(hullRoot);
                var size = bounds.extents * .98f;
                var existing = Physics.OverlapBox(bounds.center, size, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                    .Where(collider => IsObstacle(collider, hullRoot, actor)).ToArray();
                if (existing.Length == 0) return false;
                // Closest safe offset first, capped to a small correction; never cross a regional gate.
                for (var ring = 1; ring <= 12; ring++)
                    for (var direction = 0; direction < 32; direction++)
                    {
                        var angle = direction * Mathf.PI / 16f;
                        var candidate = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (ring * .125f);
                        var center = bounds.center + candidate;
                        if (!AquaOceanWorld.Contains(center - new Vector3(bounds.extents.x, 0, bounds.extents.z)) ||
                            !AquaOceanWorld.Contains(center + new Vector3(bounds.extents.x, 0, bounds.extents.z))) continue;
                        var fromRegion = Slots.Values.FirstOrDefault(slot => InsideRegion(slot, position))?.id;
                        var toRegion = Slots.Values.FirstOrDefault(slot => InsideRegion(slot, position + candidate))?.id;
                        if (fromRegion != toRegion) continue;
                        if (Physics.OverlapBox(center, size, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)
                            .Any(collider => IsObstacle(collider, hullRoot, actor))) continue;
                        if (Physics.BoxCastAll(bounds.center, size, candidate.normalized, Quaternion.identity, candidate.magnitude,
                            ~0, QueryTriggerInteraction.Ignore).Any(hit => IsObstacle(hit.collider, hullRoot, actor) && !existing.Contains(hit.collider))) continue;
                        offset = candidate;
                        return true;
                    }
                return false;
            }
            private static float OverlapVolume(Bounds a, Bounds b)
            {
                var size = Vector3.Min(a.max, b.max) - Vector3.Max(a.min, b.min);
                return Mathf.Max(0f, size.x) * Mathf.Max(0f, size.y) * Mathf.Max(0f, size.z);
            }
            private static float EscapeDepth(Bounds a, Bounds b) => Mathf.Min(
                a.max.x - b.min.x, b.max.x - a.min.x, a.max.z - b.min.z, b.max.z - a.min.z);
            private static bool IsObstacle(Collider collider, Transform hullRoot, S0PlayerController actor) =>
                collider != null && !collider.name.StartsWith("S1_Salvage_", StringComparison.Ordinal) &&
                !collider.transform.IsChildOf(hullRoot) &&
                (actor == null || !collider.transform.IsChildOf(actor.transform));
        }

        private static Bounds HullBounds(Transform root)
        {
            // Inactive retired module views await deferred destruction after a
            // restore; they must not enlarge the newly committed live hull.
            var colliders = root == null ? Array.Empty<Collider>() : root.GetComponentsInChildren<Collider>()
                .Where(collider => collider.enabled && !collider.isTrigger).ToArray();
            if (colliders.Length == 0) return new Bounds(root == null ? Vector3.zero : root.position, new Vector3(2f, 0.6f, 2f));
            var bounds = colliders[0].bounds;
            for (var i = 1; i < colliders.Length; i++) bounds.Encapsulate(colliders[i].bounds);
            bounds.extents = new Vector3(Mathf.Max(0.6f, bounds.extents.x), Mathf.Max(0.3f, bounds.extents.y), Mathf.Max(0.6f, bounds.extents.z));
            return bounds;
        }
    }
}
