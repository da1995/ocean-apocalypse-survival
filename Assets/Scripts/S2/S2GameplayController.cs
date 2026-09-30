using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>S2 系统根：天气/体温/武器/闪避/区域/视野/伏击 组合与存档扩展（S2_TechnicalContract §3）。</summary>
    public sealed class S2GameplayController : MonoBehaviour
    {
        [SerializeField] private TextAsset configAsset;
        [SerializeField] private S1GameManager manager;
        [SerializeField] private S0PlayerController player;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private AudioClip rainLoop;
        [SerializeField] private AudioClip hitClip;
        [SerializeField] private AudioClip craftClip;

        public static S2GameplayController Current { get; private set; }

        private S2WeatherController weather;
        private S2ColdController cold;
        private S2WeaponRuntime weapons;
        private S2DodgeController dodge;
        private S2AreaController areas;
        private S2AmbusherConfig ambusherCfg;
        private S2Ambusher ambusher;
        private float ambusherRespawnRemaining = -1f;
        private bool campfireBuilt;
        private Texture2D darkOverlay;
        private AudioSource rainAudio;
        private float currentDarkness;

        public S2WeatherController Weather => weather;
        public S2ColdController Cold => cold;
        public S2WeaponRuntime Weapons => weapons;
        public S2AreaController Areas => areas;
        public bool CampfireBuilt => campfireBuilt;

        private S1SaveData pendingRestoreData;

        private void Awake()
        {
            Current = this;
            // 钩子注册必须先于任何 Start（S1 Start 会触发 RestoreNotifier），数据推迟到 Start 应用
            S1GameManager.SaveExtender = ExtendSave;
            S1GameManager.RestoreNotifier = data => pendingRestoreData = data;
        }

        private void Start()
        {
            if (!S2ConfigRuntime.IsReady && !S2ConfigRuntime.Initialize(configAsset, out var error))
            {
                Debug.LogError("S2 disabled: " + error, this);
                enabled = false;
                return;
            }
            if (manager == null) manager = FindFirstObjectByType<S1GameManager>();
            if (player == null) player = FindFirstObjectByType<S0PlayerController>();
            if (targetCamera == null) targetCamera = Camera.main;
            if (manager == null || player == null)
            {
                Debug.LogError("S2 disabled: missing S1 manager/player.", this);
                enabled = false;
                return;
            }

            var cfg = S2ConfigRuntime.Current;
            ambusherCfg = cfg.ambusher;
            weather = new S2WeatherController(cfg.weather, cfg.weather.firstRainEarliest);
            cold = new S2ColdController(cfg.cold, manager,
                () => player.Position,
                () => S2Campfire.All.Where(x => x != null).Select(x => x.transform.position));
            var input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            weapons = new S2WeaponRuntime(cfg.weapons, manager, input, targetCamera,
                () => { if (hitClip != null) AudioSource.PlayClipAtPoint(hitClip, player.Position, 0.6f); },
                () => ambusher);
            dodge = new S2DodgeController(cfg.dodge, manager, input, () => cold.IsCold);
            areas = new S2AreaController(cfg.areas, manager, () => player.Position);

            S1GameManager.PrimaryActionOverride = weapons.HandlePrimary;
            S1GameManager.InteractOverride = HandleInteractCraft;
            S1GameManager.BuildActionOverride = TryBuildCampfire;

            rainAudio = GetComponent<AudioSource>();
            darkOverlay = CreateOverlayTexture();

            foreach (var arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, "-aquaS2ForceRain", StringComparison.Ordinal))
                {
                    weather.ForcePhaseForTest(S2WeatherPhase.Rain, float.MaxValue);
                    Debug.Log("S2_PERF forceRain active");
                }

            if (pendingRestoreData != null)
            {
                ApplyRestore(pendingRestoreData);
                pendingRestoreData = null;
            }
            else
            {
                weapons.GiveStartingAmmo();
            }

            ambusher = SpawnAmbusher();
        }

        private void Update()
        {
            if (manager == null || !S2ConfigRuntime.IsReady) return;
            UpdateVisionOverlay();
            if (S0WorldState.Current != GameStateId.Gameplay || manager.IsPaused) return;
            var dt = Time.deltaTime;
            weather.Tick(dt);
            cold.Tick(dt, weather.IsRaining, manager.Inventory.Count("raincoat") > 0);
            weapons.Tick(dt);
            dodge.Tick(dt);
            areas.Tick();
            TickAmbusherRespawn(dt);
            UpdateRainAudio();
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            S1GameManager.PrimaryActionOverride = null;
            S1GameManager.InteractOverride = null;
            S1GameManager.BuildActionOverride = null;
            if (Current == this || Current == null)
            {
                S1GameManager.SaveExtender = null;
                S1GameManager.RestoreNotifier = null;
            }
        }

        private void RebuildCampfireFromSave()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "S2_Campfire";
            go.transform.position = S2ConfigRuntime.Current.campfire.localAnchor;
            go.transform.localScale = new Vector3(0.7f, 0.5f, 0.7f);
            var renderer = go.GetComponent<Renderer>();
            renderer.material.color = new Color(1f, 0.45f, 0.1f);
            go.AddComponent<S2Campfire>();
            campfireBuilt = true;
        }

        private bool HandleInteractCraft()
        {
            if (manager.Inventory.Count("basic_tool") == 0) return false;
            if (manager.Inventory.Count("ammo") <= 24 && manager.Inventory.Count("metal") >= 1)
            {
                manager.Inventory.TryRemove("metal", 1, out _);
                manager.Inventory.TryAdd("ammo", 6, out _);
                manager.SetCombatStatus("弹药制作完成 · +6");
                if (craftClip != null) AudioSource.PlayClipAtPoint(craftClip, player.Position, 0.6f);
                return true;
            }
            if (manager.Inventory.Count("raincoat") == 0 && manager.Inventory.Count("fiber") >= 4 && manager.Inventory.Count("plastic") >= 2)
            {
                manager.Inventory.TryRemove("fiber", 4, out _);
                manager.Inventory.TryRemove("plastic", 2, out _);
                manager.Inventory.TryAdd("raincoat", 1, out _);
                manager.SetCombatStatus("雨衣制作完成 · 暴雨降温减半");
                if (craftClip != null) AudioSource.PlayClipAtPoint(craftClip, player.Position, 0.6f);
                return true;
            }
            return false;
        }

        private bool TryBuildCampfire()
        {
            if (campfireBuilt) return false;
            if (!(manager.HasFacility("purifier_basic") && manager.HasFacility("workbench_basic") && manager.HasFacility("storage_basic")))
                return false;
            var cost = (int)S2ConfigRuntime.Current.campfire.costWood;
            if (manager.Inventory.Count("wood") < cost) return false;
            manager.Inventory.TryRemove("wood", cost, out _);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "S2_Campfire";
            go.transform.position = S2ConfigRuntime.Current.campfire.localAnchor;
            go.transform.localScale = new Vector3(0.7f, 0.5f, 0.7f);
            var renderer = go.GetComponent<Renderer>();
            renderer.material.color = new Color(1f, 0.45f, 0.1f);
            renderer.material.SetColor("_EmissionColor", new Color(1f, 0.45f, 0.1f));
            renderer.material.EnableKeyword("_EMISSION");
            go.AddComponent<S2Campfire>();
            campfireBuilt = true;
            manager.SetCombatStatus("火堆建造完成 · 靠近恢复体温");
            if (craftClip != null) AudioSource.PlayClipAtPoint(craftClip, player.Position, 0.6f);
            return true;
        }

        private void ExtendSave(S1SaveData data)
        {
            data.weatherPhase = weather.Phase.ToString();
            data.weatherRemaining = weather.PhaseRemaining;
            data.weaponSlot = weapons.Slot;
            data.ammoCount = manager.Inventory.Count("ammo");
            data.reloadRemaining = weapons.ReloadRemaining < 0f ? 0f : weapons.ReloadRemaining;
            data.shallowsDiscovered = areas.ShallowsDiscovered;
            data.poiDiscovered = areas.PoiDiscovered;
            data.campfireBuilt = campfireBuilt;
        }

        private void ApplyRestore(S1SaveData data)
        {
            if (data == null)
            {
                weapons.GiveStartingAmmo();
                return;
            }
            if (Enum.TryParse(data.weatherPhase, out S2WeatherPhase phase))
                weather.ForcePhaseForTest(phase, data.weatherRemaining);
            weapons.RestoreFromSave(data.ammoCount, Mathf.Min(S2ConfigRuntime.Current.weapons.magSize, data.ammoCount));
            areas.Restore(data.shallowsDiscovered, data.poiDiscovered);
            if (data.campfireBuilt && !campfireBuilt) RebuildCampfireFromSave();
        }

        private void TickAmbusherRespawn(float dt)
        {
            if (ambusher != null && ambusher.IsDead) ambusher = null;
            if (ambusher != null) return;
            if (ambusherRespawnRemaining < 0f)
                ambusherRespawnRemaining = ambusherCfg.respawnSeconds *
                    (weather.IsRaining ? 1f / Mathf.Max(1f, ambusherCfg.rainAttractFactor) : 1f);
            else
            {
                ambusherRespawnRemaining -= dt;
                if (ambusherRespawnRemaining <= 0f)
                {
                    ambusherRespawnRemaining = -1f;
                    ambusher = SpawnAmbusher();
                    manager.SetCombatStatus("危险兴趣点 · 伏击型再次出现");
                }
            }
        }

        private S2Ambusher SpawnAmbusher()
        {
            var poi = S2ConfigRuntime.Current.areas.poiCenter;
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "S2_Ambusher";
            var anchor = new Vector3(poi.x + 1.5f, 0.55f, poi.y + 0.5f);
            go.transform.position = anchor;
            go.transform.localScale = new Vector3(1.4f, 0.4f, 0.8f);
            var renderer = go.GetComponent<Renderer>();
            renderer.material.color = new Color(0.45f, 0.2f, 0.55f);
            var component = go.AddComponent<S2Ambusher>();
            component.Configure(ambusherCfg, manager, anchor);
            return component;
        }

        private void UpdateRainAudio()
        {
            if (rainAudio == null) return;
            var target = weather.IsRaining ? 0.55f : 0f;
            rainAudio.volume = Mathf.MoveTowards(rainAudio.volume, target, Time.deltaTime * 0.5f);
            if (rainAudio.volume > 0.01f && !rainAudio.isPlaying) rainAudio.Play();
            if (rainAudio.volume <= 0.01f && rainAudio.isPlaying) rainAudio.Pause();
        }

        // ---- 视野暗罩（S2_GrayboxVisualSpec §2）----

        private static Texture2D CreateOverlayTexture()
        {
            var tex = new Texture2D(96, 96, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            return tex;
        }

        private void UpdateVisionOverlay()
        {
            if (darkOverlay == null || targetCamera == null || manager == null || player == null || manager.Vitals == null) return;
            var cfg = S2ConfigRuntime.Current.vision;
            var visionRadius = cfg.dayRadius;
            var targetDarkness = 0f;
            if (weather.IsRaining) { visionRadius = cfg.rainRadius; targetDarkness = 0.6f; }
            if (IsNight()) { visionRadius = weather.IsRaining ? Mathf.Min(cfg.nightRadius, cfg.rainRadius) : cfg.nightRadius; targetDarkness = 0.85f; }
            currentDarkness = Mathf.MoveTowards(currentDarkness, targetDarkness, Time.deltaTime * 0.25f);
            if (currentDarkness <= 0.01f)
            {
                RenderSettings.fog = false;
                return;
            }

            RenderSettings.fog = weather.IsRaining;
            RenderSettings.fogColor = new Color(0.25f, 0.3f, 0.36f);
            RenderSettings.fogDensity = 0.03f;
            RenderSettings.ambientLight = Color.Lerp(new Color(0.72f, 0.74f, 0.76f), new Color(0.32f, 0.34f, 0.4f), currentDarkness);

            var planeY = player.Position.y;
            var bottomLeft = PlanePoint(targetCamera.ViewportPointToRay(new Vector3(0f, 0f, 0.5f)), planeY);
            var bottomRight = PlanePoint(targetCamera.ViewportPointToRay(new Vector3(1f, 0f, 0.5f)), planeY);
            var topLeft = PlanePoint(targetCamera.ViewportPointToRay(new Vector3(0f, 1f, 0.5f)), planeY);
            var rightVector = bottomRight - bottomLeft;
            var upVector = topLeft - bottomLeft;

            var fires = S2Campfire.All.Where(x => x != null).Select(x => x.transform.position).ToList();
            var playerPos = player.Position;
            var pixelsPerWorld = Screen.height / (2f * targetCamera.orthographicSize);

            for (var y = 0; y < 96; y++)
            {
                for (var x = 0; x < 96; x++)
                {
                    var u = (x + 0.5f) / 96f;
                    var v = (y + 0.5f) / 96f;
                    var world = bottomLeft + rightVector * u + upVector * v;
                    var flat = new Vector2(world.x - playerPos.x, world.z - playerPos.z);
                    var light = Mathf.Clamp01(1f - flat.magnitude / visionRadius);
                    foreach (var fire in fires)
                    {
                        var fireFlat = new Vector2(world.x - fire.x, world.z - fire.z);
                        light = Mathf.Max(light, Mathf.Clamp01(1f - fireFlat.magnitude / cfg.fireRadius));
                    }
                    var alpha = cfg.maxDarkness * Mathf.Clamp01(1.1f - light);
                    var shade = Mathf.Lerp(1f, 0.15f, currentDarkness);
                    darkOverlay.SetPixel(x, y, new Color(shade, shade, Mathf.Min(1f, shade + 0.04f), alpha));
                }
            }
            darkOverlay.Apply(false);
            _ = pixelsPerWorld;
        }

        private static Vector3 PlanePoint(Ray ray, float planeY)
        {
            var t = Mathf.Abs(ray.direction.y) > 0.0001f ? (planeY - ray.origin.y) / ray.direction.y : 0f;
            return ray.origin + ray.direction * t;
        }

        private bool IsNight() =>
            manager != null && S1ConfigRuntime.IsReady && manager.IsNight;

        private void OnGUI()
        {
            if (manager == null || manager.Vitals == null || !S2ConfigRuntime.IsReady) return;
            var small = new GUIStyle(GUI.skin.label) { fontSize = 15, normal = { textColor = new Color(0.9f, 0.95f, 0.93f) } };
            var weatherText = weather.Phase switch
            {
                S2WeatherPhase.Rain => "天气：暴雨 · 剩余 " + weather.PhaseRemaining.ToString("0") + "s",
                S2WeatherPhase.Warning => "天气：暴雨将至 · " + weather.PhaseRemaining.ToString("0") + "s",
                _ => "天气：晴天"
            };
            GUI.Label(new Rect(Screen.width - 280f, 14f, 264f, 24f), weatherText,
                new GUIStyle(small) { alignment = TextAnchor.UpperRight, normal = { textColor = weather.IsRaining ? new Color(0.6f, 0.8f, 1f) : small.normal.textColor } });

            var weaponLine = "体温 " + manager.Vitals.temperature.ToString("0") +
                             " · 武器 " + (weapons.Slot == 1 ? "1 抓钩/工具" : "2 简易手枪") +
                             (weapons.Slot == 2 ? "（弹匣 " + weapons.MagRemaining + "/" + S2ConfigRuntime.Current.weapons.magSize +
                              " 备弹 " + weapons.AmmoInInventory + (weapons.IsReloading ? " 换弹中" : "") + "）" : "") +
                             (manager.Inventory.Count("raincoat") > 0 ? " · 雨衣" : "") +
                             (campfireBuilt ? " · 火堆" : "");
            GUI.Label(new Rect(18f, 122f, Mathf.Max(560f, Screen.width - 36f), 24f), weaponLine, small);
        }
    }
}
