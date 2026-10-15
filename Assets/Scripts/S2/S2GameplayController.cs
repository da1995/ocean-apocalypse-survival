using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.S2
{
    /// <summary>Owns S2 session extensions and composes the independently testable systems.</summary>
    public sealed class S2GameplayController : MonoBehaviour
    {
        [SerializeField] private TextAsset configAsset;
        [SerializeField] private S1GameManager manager;
        [SerializeField] private S0PlayerController player;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private AudioClip rainLoop, hitClip, craftClip;
        [SerializeField] private Material shotMaterial;
        [SerializeField] private Material runtimeLitMaterial;
        public static S2GameplayController Current { get; private set; }
        public S2WeatherController Weather { get; private set; }
        public S2ColdController Cold { get; private set; }
        public S2WeaponRuntime Weapons { get; private set; }
        public S2DodgeController Dodge { get; private set; }
        public S2AreaController Areas { get; private set; }
        public bool CampfireBuilt => (campfire != null && campfire.isActiveAndEnabled) ||
            (manager?.BaseExtension != null && S2Campfire.All.Any(fire => fire != null && fire.isActiveAndEnabled));
        public float VisionDarkness => vision?.Darkness ?? 0f;
        private S2Ambusher ambusher;
        private float respawnRemaining = -1f;
        private S2Campfire campfire;
        private S2VisionController vision;
        private AudioSource rainAudio, effectsAudio;
        private PreparedRestore preparedRestore, pendingCommittedRestore;
        private bool receivedSession, ready, newSessionPending, configurationInitialized;
        private sealed class PreparedRestore
        {
            public S2WeatherController weather;
            public S2WeaponRuntime weapons;
            public float temperature;
            public bool shallows, poi, ownsFire, committed;
            public S2Campfire fire;
        }
        private float previousHp, hurtFlash, traceRemaining, traceProgress;
        private LineRenderer trace;
        private GameObject pistolMarker;
        private Material traceMaterial, pistolMaterial;
        private Vector3 traceFrom, traceTo;
        private const float TraceDuration = .14f;
        private Rect controlsRect;
        private int controlClickFrame = -1;

        /// <summary>Presentation flag: when a UGUI canvas mirrors this HUD it suppresses the legacy OnGUI pass
        /// and drives the control-button clicks here instead. No gameplay/input semantics change.</summary>
        public bool ImguiSuppressed { get; set; }
        public bool HudReady => ready;
        public bool ControlsActive => IsSaveReady() && manager != null && manager.CanAct;
        public bool ControlsInteractable => manager != null && !manager.IsDead;
        public float HurtFlashAlpha => hurtFlash;
        public bool IsNightNow => manager != null && manager.IsNight;
        public int ControlButtonCount => 5;

        public string TopStatusLine
        {
            get
            {
                var weatherText = Weather.Phase == S2WeatherPhase.Rain ? "暴雨 · " + Weather.PhaseRemaining.ToString("0") + "秒" :
                    Weather.IsWarning ? "暴雨将至 · " + Weather.PhaseRemaining.ToString("0") + "秒" : "晴天";
                return (manager.IsNight ? "夜晚 / " : "白天 / ") + weatherText;
            }
        }

        public string VitalsWeaponLine =>
            "体温 " + manager.Vitals.temperature.ToString("0.0") +
            (Cold.IsCold ? " · 寒冷（耐力恢复减半）" : " · 温暖") + "  |  " +
            (Weapons.Slot == 1 ? "1 抓钩/工具" : "2 手枪  弹匣 " + Weapons.MagRemaining + "/" + S2ConfigRuntime.Current.weapons.magSize + "  备弹 " + Weapons.AmmoInInventory) +
            (Weapons.IsReloading ? "  换弹 " + Weapons.ReloadRemaining.ToString("0.0") + "秒" : "") +
            (manager.Inventory.Count("raincoat") > 0 ? "  雨衣已生效" : "");

        public string ControlsHintLine => manager?.BaseExtension != null
            ? "1/2 选择武器 · 空格 闪避 · 暴雨时返回木筏取暖；B 建造 · Q 切换（先完成火堆）"
            : "1/2 选择武器 · 空格 闪避 · 暴雨时返回木筏取暖；B 建火堆（基础三设施后）";

        public Rect ControlButtonRect(int index)
        {
            switch (index)
            {
                case 0: return new Rect(18, 180, 160, 30);
                case 1: return new Rect(184, 180, 230, 30);
                case 2: return new Rect(18, 216, 125, 30);
                case 3: return new Rect(149, 216, 125, 30);
                case 4: return new Rect(280, 216, 134, 30);
                default: return default;
            }
        }

        public string ControlButtonLabel(int index)
        {
            switch (index)
            {
                case 0: return "制作弹药（金属 ×1）";
                case 1: return "制作雨衣（纤维 ×4 塑料 ×2）";
                case 2: return "吃罐头 ×" + manager.Inventory.Count("canned_food");
                case 3: return "喝净水 ×" + manager.Inventory.Count("clean_water");
                case 4: return "用药品 ×" + manager.Inventory.Count("medkit_basic");
                default: return string.Empty;
            }
        }

        private void ActivateControlButton(int index)
        {
            if (S1GameManager.PointerActionConsumed) return;
            switch (index)
            {
                case 0: TryCraft("ammo_pack"); break;
                case 1: TryCraft("raincoat"); break;
                case 2: manager.TryUseItem("canned_food"); break;
                case 3: manager.TryUseItem("clean_water"); break;
                case 4: manager.TryUseItem("medkit_basic"); break;
            }
        }

        private void Awake()
        {
            if (S1StageOptions.OnlyS1) { enabled = false; return; }
            Current = this;
            // Boot/Title normally initialize these dependencies first. A direct scene
            // load can finish the same initialization in Prepare or Start after all Awakes.
            if (S0RuntimeConfig.IsReady && S1ConfigRuntime.IsReady && configAsset != null)
                configurationInitialized = S2ConfigRuntime.Initialize(configAsset, out _);
            S1GameManager.SaveExtender = ExtendSave;
            S1GameManager.RestoreNotifier = ReceiveSession;
            S1GameManager.PrepareRestoreExtension = PrepareRestore;
            S1GameManager.CancelPreparedRestore = CancelPreparedRestore;
            S1GameManager.SaveReady = IsSaveReady;
            S1GameManager.DeathExtender = HandleDeath;
        }

        private void Start()
        {
            if (!EnsureConfiguration(out var error))
            {
                Debug.LogError("S2 disabled: " + error, this); enabled = false; return;
            }
            if (manager == null) manager = FindFirstObjectByType<S1GameManager>();
            if (player == null) player = manager != null ? manager.Player : null;
            if (targetCamera == null) targetCamera = Camera.main;
            if (manager == null || player == null || manager.Inventory == null)
            {
                Debug.LogError("S2 disabled: missing S1 session.", this); enabled = false; return;
            }
            if (runtimeLitMaterial == null || shotMaterial == null)
            {
                Debug.LogError("S2 disabled: missing serialized URP materials; rebuild S2 scene.", this);
                enabled = false; return;
            }
            var cfg = S2ConfigRuntime.Current;
            Weather = new S2WeatherController(cfg.weather, cfg.weather.firstRainEarliest);
            Cold = new S2ColdController(cfg.cold, manager, () => player.Position, FirePositions);
            var input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            Weapons = new S2WeaponRuntime(cfg.weapons, manager, input, targetCamera, () => PlayEffect(hitClip), () => ambusher);
            Dodge = new S2DodgeController(cfg.dodge, manager, input, () => Cold.IsCold);
            Areas = new S2AreaController(cfg.areas, manager, () => player.Position);
            vision = gameObject.AddComponent<S2VisionController>();
            vision.Configure(manager, player, targetCamera, Weather, cfg.vision);
            rainAudio = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
            rainAudio.clip = rainLoop; rainAudio.loop = true; rainAudio.playOnAwake = false; rainAudio.volume = 0f;
            effectsAudio = gameObject.AddComponent<AudioSource>(); effectsAudio.playOnAwake = false;
            CreateWeaponVisuals(); Weapons.ShotTraced += ShowShot;
            S1GameManager.PrimaryActionOverride = Weapons.HandlePrimary;
            S1GameManager.EncounterReadyOverride = () => Weapons.MagRemaining > 0 || Weapons.AmmoInInventory > 0;
            S1GameManager.InteractOverride = HandleInteractCraft;
            S1GameManager.BuildActionOverride = TryBuildCampfire;
            S1GameManager.WorldPointerBlocked = IsPointerOverControls;
            var hud = FindFirstObjectByType<S1HudController>();
            if (hud != null) { hud.StageTitle = "海上末日：孤单浮城 · S2 天气与战斗"; hud.ShowNightNotice = false; }
            ready = true;
            // The root transaction may commit before this component's Start. Its
            // candidate has already passed every restore check and allocated its fire.
            if (pendingCommittedRestore != null)
            {
                ApplyPreparedRestore(pendingCommittedRestore);
                pendingCommittedRestore = null;
            }
            else if (newSessionPending)
            {
                Weapons.GiveStartingAmmo(); newSessionPending = false;
                ApplyExplicitWeatherOverride();
            }
            previousHp = manager.Vitals.hp;
            ambusher = SpawnAmbusher();
        }

        private IEnumerable<Vector3> FirePositions()
        {
            foreach (var fire in S2Campfire.All) if (fire != null) yield return fire.transform.position;
        }

        private void ReceiveSession(S1SaveData data)
        {
            // Restores arrive through the prepare/commit hook. Null is exclusively
            // the explicit new-game notification, never a fallback for a failed load.
            if (receivedSession) return;
            if (data != null) { RestoreState(data); return; }
            receivedSession = true;
            if (ready) { Weapons.GiveStartingAmmo(); ApplyExplicitWeatherOverride(); }
            else newSessionPending = true;
        }

        public void RestoreState(S1SaveData data)
        {
            if (data == null) { ReceiveSession(null); return; }
            PrepareRestore(data)();
        }

        public Action PrepareRestore(S1SaveData data)
        {
            CancelPreparedRestore();
            if (!EnsureConfiguration(out var error)) throw new InvalidOperationException(error);
            var valid = new S1SaveService().Validate(data);
            if (!valid.Succeeded) throw new InvalidOperationException(valid.Message);
            if (manager == null) manager = FindFirstObjectByType<S1GameManager>();
            if (player == null) player = manager?.Player;
            if (targetCamera == null) targetCamera = Camera.main;
            if (manager == null || player == null || runtimeLitMaterial == null || shotMaterial == null)
                throw new InvalidOperationException("S2_RESTORE_DEPENDENCY_MISSING");
            var cfg = S2ConfigRuntime.Current;
            var wp = cfg.weapons;
            if (data.magRemaining > wp.magSize || data.reloadRemaining > wp.reloadSeconds ||
                (data.reloadRemaining >= 0f && data.magRemaining == wp.magSize) ||
                data.fireCooldown > wp.fireInterval || data.meleeCooldown > wp.meleeInterval || data.vitals.temperature > cfg.cold.tempMax)
                throw new InvalidOperationException("S2_RESTORE_VALUE_OUT_OF_RANGE");
            var phase = (S2WeatherPhase)Enum.Parse(typeof(S2WeatherPhase), data.weatherPhase);
            var weatherLimit = WeatherMaximum(phase, cfg.weather);
            if (data.weatherRemaining > weatherLimit && !Environment.GetCommandLineArgs().Contains("-aquaS2ForceRain"))
                throw new InvalidOperationException("S2_RESTORE_WEATHER_OUT_OF_RANGE");
            var input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            var candidate = new PreparedRestore
            {
                weather = new S2WeatherController(cfg.weather, data.weatherRemaining),
                weapons = new S2WeaponRuntime(wp, manager, input, targetCamera, () => PlayEffect(hitClip), () => ambusher),
                temperature = data.vitals.temperature, shallows = data.shallowsDiscovered, poi = data.poiDiscovered
            };
            candidate.weather.RestorePhase(phase, data.weatherRemaining);
            candidate.weapons.RestoreFromSave(data.weaponSlot, data.magRemaining, data.reloadRemaining, data.fireCooldown, data.meleeCooldown);
            try
            {
                if (data.campfireBuilt)
                {
                    candidate.fire = campfire != null ? campfire : CreatePreparedCampfire();
                    candidate.ownsFire = candidate.fire != campfire;
                }
                preparedRestore = candidate;
                return () =>
                {
                    if (candidate.committed) return;
                    candidate.committed = true;
                    preparedRestore = null; receivedSession = true; newSessionPending = false;
                    if (ready) ApplyPreparedRestore(candidate);
                    else pendingCommittedRestore = candidate;
                };
            }
            catch { DisposePrepared(candidate); throw; }
        }

        private bool EnsureConfiguration(out string error)
        {
            if (!configurationInitialized || S2ConfigRuntime.Current == null)
            {
                configurationInitialized = S2ConfigRuntime.Initialize(configAsset, out error);
                if (!configurationInitialized) return false;
            }
            var errors = S2ConfigValidator.Validate(S2ConfigRuntime.Current);
            error = errors.Count == 0 ? null : string.Join(",", errors);
            return errors.Count == 0;
        }

        private bool IsSaveReady() => ready && receivedSession && !newSessionPending &&
            preparedRestore == null && pendingCommittedRestore == null && RuntimeStateWithinSaveLimits();

        private bool RuntimeStateWithinSaveLimits()
        {
            var cfg = S2ConfigRuntime.Current;
            if (cfg == null || Weather == null || Weapons == null || manager?.Vitals == null) return false;
            return S2CombatPhysics.Finite(Weather.PhaseRemaining) && Weather.PhaseRemaining >= 0f &&
                (Weather.PhaseRemaining <= WeatherMaximum(Weather.Phase, cfg.weather) ||
                    Environment.GetCommandLineArgs().Contains("-aquaS2ForceRain")) &&
                Weapons.MagRemaining >= 0 && Weapons.MagRemaining <= cfg.weapons.magSize &&
                S2CombatPhysics.Finite(Weapons.ReloadRemaining) &&
                (Weapons.ReloadRemaining == -1f || (Weapons.ReloadRemaining >= 0f &&
                    Weapons.ReloadRemaining <= cfg.weapons.reloadSeconds && Weapons.MagRemaining < cfg.weapons.magSize)) &&
                S2CombatPhysics.Finite(Weapons.FireCooldown) && Weapons.FireCooldown >= 0f && Weapons.FireCooldown <= cfg.weapons.fireInterval &&
                S2CombatPhysics.Finite(Weapons.MeleeCooldown) && Weapons.MeleeCooldown >= 0f && Weapons.MeleeCooldown <= cfg.weapons.meleeInterval &&
                S2CombatPhysics.Finite(manager.Vitals.temperature) && manager.Vitals.temperature >= 0f && manager.Vitals.temperature <= cfg.cold.tempMax;
        }

        private static float WeatherMaximum(S2WeatherPhase phase, S2WeatherConfig config) =>
            phase == S2WeatherPhase.Rain ? config.rainDurationMax : phase == S2WeatherPhase.Warning ? config.warnSeconds :
                Mathf.Max(config.firstRainEarliest, config.clearDurationMax);

        private void ApplyPreparedRestore(PreparedRestore candidate)
        {
            Dodge.Reset();
            Weather.RestorePhase(candidate.weather.Phase, candidate.weather.PhaseRemaining);
            Weapons.RestoreFromSave(candidate.weapons.Slot, candidate.weapons.MagRemaining, candidate.weapons.ReloadRemaining,
                candidate.weapons.FireCooldown, candidate.weapons.MeleeCooldown);
            Areas.Restore(candidate.shallows, candidate.poi);
            manager.Vitals.temperature = candidate.temperature;
            if (campfire != candidate.fire && campfire != null)
            { campfire.gameObject.SetActive(false); Destroy(campfire.gameObject); }
            campfire = candidate.fire;
            if (campfire != null) campfire.gameObject.SetActive(true);
            ApplyExplicitWeatherOverride();
        }

        private void ApplyExplicitWeatherOverride()
        {
            if (Environment.GetCommandLineArgs().Contains("-aquaS2ForceRain")) Weather.ForcePhaseForTest(S2WeatherPhase.Rain, 86400f);
        }

        private void CancelPreparedRestore()
        {
            DisposePrepared(preparedRestore);
            preparedRestore = null;
        }

        private static void DisposePrepared(PreparedRestore candidate)
        {
            if (candidate != null && candidate.ownsFire && !candidate.committed && candidate.fire != null)
                Destroy(candidate.fire.gameObject);
        }

        private void Update()
        {
            if (!ready) return;
            if (!IsSaveReady() || !manager.CanAct)
            {
                if (rainAudio.isPlaying) rainAudio.Pause();
                return;
            }
            var dt = Time.deltaTime;

            // Keep the control-button region live every actionable frame so WorldPointerBlocked stays
            // correct even when the legacy OnGUI pass is suppressed by the UGUI canvas.
            controlsRect = manager.BaseExtension == null ? new Rect(18, 180, 510, 72) : default;
            if (manager.BaseExtension == null && ImguiSuppressed && !manager.IsDead)
            {
                var pointerInput = S0InputService.Instance;
                if (pointerInput != null && pointerInput.PrimaryActionFromPointer && !S1GameManager.PointerActionConsumed && controlClickFrame != Time.frameCount && Mouse.current != null)
                {
                    var p = Mouse.current.position.ReadValue();
                    var guiPoint = new Vector2(p.x, Screen.height - p.y);
                    for (var i = 0; i < ControlButtonCount; i++)
                    {
                        if (ControlButtonRect(i).Contains(guiPoint)) { controlClickFrame = Time.frameCount; ActivateControlButton(i); break; }
                    }
                }
            }

            Weather.Tick(dt); Cold.Tick(dt, Weather.IsRaining, manager.Inventory.Count("raincoat") > 0);
            Weapons.Tick(dt); Dodge.Tick(dt);
            if (!manager.IsDead) Areas.Tick();
            TickAmbusherRespawn(dt);
            rainAudio.volume = Mathf.MoveTowards(rainAudio.volume, Weather.IsRaining ? 0.55f : 0f, dt * 0.5f);
            if (rainAudio.volume > 0.01f && !rainAudio.isPlaying) rainAudio.Play();
            else if (rainAudio.volume <= 0.01f && rainAudio.isPlaying) rainAudio.Pause();
            if (manager.Vitals.hp < previousHp) hurtFlash = 0.3f;
            previousHp = manager.Vitals.hp; hurtFlash = Mathf.Max(0f, hurtFlash - dt);
            traceRemaining = Mathf.Max(0f, traceRemaining - dt);
            if (traceRemaining > 0f)
            {
                traceProgress = Mathf.Clamp01(traceProgress + dt / TraceDuration);
                UpdateShotTrace();
                trace.enabled = true;
            }
            else trace.enabled = false;
            pistolMarker.SetActive(Weapons.Slot == 2 && !manager.IsDead);
        }

        private void HandleDeath(List<S1InventoryEntry> recovery)
        {
            if (!ready) return;
            var loaded = Weapons.MagRemaining;
            if (loaded > 0)
            {
                var entry = recovery.Find(x => x.itemId == "ammo");
                if (entry == null) recovery.Add(new S1InventoryEntry("ammo", loaded)); else entry.quantity += loaded;
            }
            Weapons.ResetForDeath(); Dodge.Reset(); hurtFlash = 0.3f;
        }

        private bool HandleInteractCraft()
        {
            if (manager?.BaseExtension != null) return false;
            if (!manager.CanAct || !manager.IsNearFacility("workbench_basic")) return false;
            if (manager.Inventory.Count("raincoat") == 0 && CanAfford("raincoat")) return TryCraft("raincoat");
            if (CanAfford("ammo_pack")) return TryCraft("ammo_pack");
            return false;
        }

        private bool CanAfford(string id)
        {
            var recipe = S2ConfigRuntime.Current.recipes.FirstOrDefault(x => x.id == id);
            return recipe != null && recipe.inputs.All(x => manager.Inventory.Count(x.itemId) >= x.quantity);
        }

        public bool TryCraft(string recipeId)
        {
            if (!IsSaveReady() || !manager.CanAct) return false;
            if (manager.BaseExtension != null)
            {
                var definition = S2ConfigRuntime.Current.recipes.FirstOrDefault(entry => entry.id == recipeId);
                if (definition == null || !manager.Inventory.CanExchange(definition.inputs, definition.outputs))
                { manager.SetCombatStatus("制作未完成 · 材料不足或背包已满"); return false; }
                var queued = manager.BaseExtension.TryProduce(recipeId, out var queueError);
                manager.SetCombatStatus(queued ? "制作已加入基地队列" : queueError);
                return queued;
            }
            var recipe = S2ConfigRuntime.Current.recipes.FirstOrDefault(x => x.id == recipeId);
            if (recipe == null) return false;
            if (!manager.IsNearFacility(recipe.requiredFacility))
            {
                manager.SetCombatStatus("请返回木筏，在工作台旁制作"); return false;
            }
            if (!manager.Inventory.TryExchange(recipe.inputs, recipe.outputs, out var error))
            {
                manager.SetCombatStatus("制作未完成 · 材料不足或背包已满（" + error + "）"); return false;
            }
            manager.SetCombatStatus(recipeId == "raincoat" ? "雨衣已制作 · 持有时暴雨降温减半" : "弹药已制作 · +6");
            PlayEffect(craftClip); return true;
        }

        public bool TryBuildCampfire()
        {
            if (manager?.BaseExtension != null)
            {
                var built = manager.BaseExtension.TryBuildLegacyCampfire(out var error);
                if (!built) manager.SetCombatStatus(error);
                return built;
            }
            if (!IsSaveReady() || !manager.CanAct || campfire != null || !manager.IsAtBase) return false;
            if (!(manager.HasFacility("purifier_basic") && manager.HasFacility("workbench_basic") && manager.HasFacility("storage_basic"))) return false;
            var cost = (int)S2ConfigRuntime.Current.campfire.costWood;
            if (!manager.Inventory.TryRemove("wood", cost, out _)) { manager.SetCombatStatus("火堆需要木材 ×" + cost); return false; }
            CreateCampfire(); manager.SetCombatStatus("火堆建造完成 · 靠近取暖和照明"); PlayEffect(craftClip); return true;
        }

        private void CreateCampfire()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = "S2_Campfire"; go.transform.SetParent(transform);
            go.GetComponent<Renderer>().sharedMaterial = runtimeLitMaterial;
            go.transform.position = S2ConfigRuntime.Current.campfire.localAnchor;
            go.transform.localScale = new Vector3(0.7f, 0.5f, 0.7f); campfire = go.AddComponent<S2Campfire>();
        }

        private S2Campfire CreatePreparedCampfire()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.SetActive(false); go.name = "S2_Campfire"; go.transform.SetParent(transform);
            try
            {
                go.GetComponent<Renderer>().sharedMaterial = runtimeLitMaterial;
                go.transform.position = S2ConfigRuntime.Current.campfire.localAnchor;
                go.transform.localScale = new Vector3(0.7f, 0.5f, 0.7f);
                var component = go.AddComponent<S2Campfire>();
                component.PrepareVisuals();
                return component;
            }
            catch { Destroy(go); throw; }
        }

        private void ExtendSave(S1SaveData data)
        {
            if (!ready) return;
            data.buildId = S2ConfigRuntime.Current.buildId;
            data.weatherPhase = Weather.Phase.ToString(); data.weatherRemaining = Weather.PhaseRemaining;
            data.weaponSlot = Weapons.Slot; data.ammoCount = manager.Inventory.Count("ammo");
            data.magRemaining = Weapons.MagRemaining; data.reloadRemaining = Weapons.ReloadRemaining;
            data.fireCooldown = Mathf.Max(0f, Weapons.FireCooldown); data.meleeCooldown = Mathf.Max(0f, Weapons.MeleeCooldown);
            data.vitals.temperature = manager.Vitals.temperature;
            data.shallowsDiscovered = Areas.ShallowsDiscovered; data.poiDiscovered = Areas.PoiDiscovered;
            data.campfireBuilt = CampfireBuilt;
        }

        private void TickAmbusherRespawn(float dt)
        {
            if (ambusher != null && !ambusher.IsDead) return;
            var cfg = S2ConfigRuntime.Current.ambusher;
            if (respawnRemaining < 0f) respawnRemaining = cfg.respawnSeconds;
            respawnRemaining -= dt * (Weather.IsRaining ? cfg.rainAttractFactor : 1f);
            if (respawnRemaining <= 0f && !manager.IsDead) { respawnRemaining = -1f; ambusher = SpawnAmbusher(); }
        }

        private S2Ambusher SpawnAmbusher()
        {
            var poi = S2ConfigRuntime.Current.areas.poiCenter;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule); go.name = "S2_Ambusher"; go.transform.SetParent(transform);
            var anchor = new Vector3(poi.x + 1.5f, 0.55f, poi.y + 0.5f);
            go.transform.localScale = new Vector3(1.4f, 0.4f, 0.8f);
            go.GetComponent<Renderer>().sharedMaterial = runtimeLitMaterial;
            go.GetComponent<Renderer>().material.color = new Color(0.55f, 0.3f, 0.65f);
            var component = go.AddComponent<S2Ambusher>(); component.Configure(S2ConfigRuntime.Current.ambusher, manager, anchor); return component;
        }

        private void CreateWeaponVisuals()
        {
            pistolMarker = GameObject.CreatePrimitive(PrimitiveType.Cube); pistolMarker.name = "S2_Pistol";
            Destroy(pistolMarker.GetComponent<Collider>()); pistolMarker.transform.SetParent(player.transform, false);
            pistolMarker.transform.localPosition = new Vector3(0.4f, 0.55f, 0.45f); pistolMarker.transform.localScale = new Vector3(0.16f, 0.16f, 0.55f);
            pistolMarker.GetComponent<Renderer>().sharedMaterial = runtimeLitMaterial;
            pistolMaterial = pistolMarker.GetComponent<Renderer>().material;
            pistolMaterial.color = new Color(0.22f, 0.25f, 0.3f);
            trace = new GameObject("S2_ShotTrace").AddComponent<LineRenderer>(); trace.transform.SetParent(transform);
            traceMaterial = new Material(shotMaterial);
            traceMaterial.color = new Color(1f, 0.85f, 0.35f);
            trace.sharedMaterial = traceMaterial; trace.positionCount = 6; trace.startWidth = 0.08f; trace.endWidth = 0.025f;
            trace.numCapVertices = 4; trace.numCornerVertices = 3; trace.enabled = false;
        }

        private void ShowShot(Vector3 from, Vector3 to)
        {
            traceFrom = from; traceTo = to; traceProgress = 0f; traceRemaining = TraceDuration;
            UpdateShotTrace(); trace.enabled = true;
        }

        private void UpdateShotTrace()
        {
            if (trace == null) return;
            var head = Mathf.SmoothStep(0f, 1f, traceProgress);
            var tail = Mathf.Max(0f, head - .22f);
            for (var index = 0; index < trace.positionCount; index++)
            {
                var t = Mathf.Lerp(tail, head, index / (float)(trace.positionCount - 1));
                trace.SetPosition(index, S2ShotTrajectory.Sample(traceFrom, traceTo, t));
            }
        }
        private void PlayEffect(AudioClip clip) { if (clip != null && effectsAudio != null) effectsAudio.PlayOneShot(clip, 0.6f); }
        private bool IsPointerOverControls()
        {
            if (manager?.BaseExtension != null) return false;
            if (Mouse.current == null) return false;
            var p = Mouse.current.position.ReadValue(); var guiPoint = new Vector2(p.x, Screen.height - p.y);
            return controlsRect.Contains(guiPoint) || manager.InventoryPanelOpen;
        }

        private void OnGUI()
        {
            if (ImguiSuppressed) return;
            if (!ready || manager.IsPaused || manager.InventoryPanelOpen) return;
            GUI.depth = -1;
            var small = new GUIStyle(GUI.skin.label) { fontSize = 15, normal = { textColor = Color.white } };
            GUI.Label(new Rect(Screen.width - 300f, 16f, 280f, 26f), TopStatusLine, small);
            GUI.Label(new Rect(18, 124, Screen.width - 36, 24), VitalsWeaponLine, small);
            GUI.Label(new Rect(18, 150, Screen.width - 36, 24), ControlsHintLine, small);
            if (hurtFlash > 0f && Event.current.type == EventType.Repaint)
            {
                var old = GUI.color; GUI.color = new Color(1f, 0.12f, 0.1f, hurtFlash * 0.5f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = old;
            }
            if (!IsSaveReady() || !manager.CanAct) return;
            controlsRect = new Rect(18, 180, 510, 72); GUI.enabled = !manager.IsDead;
            for (var index = 0; index < ControlButtonCount; index++)
                if (GUI.Button(ControlButtonRect(index), ControlButtonLabel(index))) ActivateControlButton(index);
            GUI.enabled = true;

        }

        private void ReleaseHooks()
        {
            if (Current != this) return;
            S1GameManager.PrimaryActionOverride = null; S1GameManager.InteractOverride = null; S1GameManager.BuildActionOverride = null;
            S1GameManager.EncounterReadyOverride = null;
            S1GameManager.SaveExtender = null; S1GameManager.RestoreNotifier = null; S1GameManager.DeathExtender = null;
            S1GameManager.PrepareRestoreExtension = null; S1GameManager.CancelPreparedRestore = null; S1GameManager.SaveReady = null;
            S1GameManager.WorldPointerBlocked = null; Current = null;
        }
        private void OnDestroy() { CancelPreparedRestore(); ReleaseHooks(); Dodge?.Reset(); if (traceMaterial != null) Destroy(traceMaterial); if (pistolMaterial != null) Destroy(pistolMaterial); if (pistolMarker != null) Destroy(pistolMarker); }
    }
}
