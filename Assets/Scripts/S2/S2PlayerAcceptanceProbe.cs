using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.SceneFlow;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Aqua.S2
{
    /// <summary>
    /// Opt-in AUTOMATED built-player acceptance. Start the normal Boot-first build with
    /// -aquaSmokeS2 -aquaSavePath "ABSOLUTE/FRESH/s2.json" -aquaEvidenceDir "ABSOLUTE/DIRECTORY".
    /// No scene loading or menu callback invocation is used by this probe. Public gameplay APIs
    /// seed inventory, combat saves and weather; screenshots are evidence, not a human visual review.
    /// </summary>
    public sealed class S2PlayerAcceptanceProbe : MonoBehaviour
    {
        private const float StepTimeout = 20f;
        private const float RunTimeout = 180f;
        private static S2PlayerAcceptanceProbe instance;
        private readonly List<string> records = new List<string>();
        private readonly HashSet<string> completedCases = new HashSet<string>();
        private readonly List<string> captures = new List<string>();
        private Keyboard keyboard;
        private S1GameManager manager;
        private S2GameplayController root;
        private S1SaveService saves;
        private Vector3 home;
        private string savePath;
        private string evidenceDirectory;
        private string normalSavePath;
        private byte[] originalNormalSave;
        private int checks;
        private int failures;
        private float startedAt;
        private bool finished;
        private bool sawBoot;
        private bool sawTitleAfterBoot;
        private bool normalSaveObserved;
        private string currentCase = "startup";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (!Environment.GetCommandLineArgs().Contains("-aquaSmokeS2") || instance != null) return;
            new GameObject("S2_PlayerAcceptanceProbe_AUTOMATED").AddComponent<S2PlayerAcceptanceProbe>();
        }

        private void Awake()
        {
            instance = this;
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
            startedAt = Time.realtimeSinceStartup;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.logMessageReceived += OnLog;
        }

        private IEnumerator Start()
        {
            yield return Guard(Run());
            Finish();
        }

        private void Update()
        {
            if (!finished && Time.realtimeSinceStartup - startedAt > RunTimeout)
            {
                Check(false, "timeout", "case=" + currentCase);
                Finish();
                StopAllCoroutines();
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "Boot") sawBoot = true;
            if (scene.name == "Title" && sawBoot) sawTitleAfterBoot = true;
            Record("scene=" + scene.name + " mode=automated");
        }

        private void OnLog(string condition, string trace, LogType type)
        {
            if (finished || condition.StartsWith("S2_SMOKE", StringComparison.Ordinal)) return;
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            failures++;
            checks++;
            records.Add("S2_SMOKE check=unity_log ok=false type=" + type + " message=" + OneLine(condition) +
                        " trace=" + OneLine(trace));
        }

        private IEnumerator Run()
        {
            Record("mode=automated input=InputSystem.QueueStateEvent setup=public_gameplay_API human_review=false");
            if (!PrepareOutput()) yield break;
            keyboard = InputSystem.AddDevice<Keyboard>();
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Title" &&
                                      S0WorldState.Current == GameStateId.Title, "boot_to_title");
            if (!Check(sawBoot && sawTitleAfterBoot, "boot_title_sequence")) yield break;
            if (!Check(S0InputService.Instance != null && S0InputService.Instance.IsReady &&
                       FindFirstObjectByType<S0TitleController>() != null && FindFirstObjectByType<S1TitleGameSource>() != null,
                       "title_input_and_game_source")) yield break;
            yield return Capture("01_title");
            // The initially selected Title option is Start New Game. This is the only start action.
            yield return Tap(Key.Enter);
            yield return WaitFor(GameplayReady, "title_enter_starts_new_game");
            if (!Check(GameplayReady(), "gameplay_prerequisite")) yield break;
            BindReferences();
            Check(manager.SalvageCount == 0 && manager.ReturnCount == 0 && !manager.HasFacility("workbench_basic"), "fresh_game");
            Check(FindFirstObjectByType<S1HudController>() != null, "gameplay_hud");
            CheckRuntimeMaterials();
            yield return Capture("02_new_game");

            yield return RunCase("input_combat", InputCombat());
            yield return RunCase("pause", PauseFreeze());
            yield return RunCase("save_reload", SaveReload());
            yield return RunCase("craft_weather_fire", CraftWeatherFire());
            yield return RunCase("death_recovery", DeathRecovery(false));
            yield return RunCase("empty_recovery", DeathRecovery(true));
            Check(completedCases.Count == 6, "all_cases_completed", "completed=" + completedCases.Count);
            Check(captures.Count >= 5, "evidence_count", "screenshots=" + captures.Count);
        }

        private bool PrepareOutput()
        {
            var args = Environment.GetCommandLineArgs();
            savePath = RequiredArgument(args, "-aquaSavePath");
            var evidence = RequiredArgument(args, "-aquaEvidenceDir");
            if (!Check(!string.IsNullOrWhiteSpace(savePath) && !string.IsNullOrWhiteSpace(evidence), "required_paths")) return false;
            if (!Check(IsAbsolute(savePath) && IsAbsolute(evidence), "absolute_paths")) return false;
            savePath = Path.GetFullPath(savePath);
            normalSavePath = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "s1_slot0.json"));
            if (!Check(!string.Equals(savePath, normalSavePath, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(Path.GetExtension(savePath), ".json", StringComparison.OrdinalIgnoreCase), "isolated_json_path")) return false;
            if (!Check(!File.Exists(savePath) && !File.Exists(savePath + ".tmp"), "fresh_save_path", "use a new path per run")) return false;
            if (!Check(!args.Contains("-aquaSmokeS1"), "single_probe", "do not combine S1 and S2 smoke switches")) return false;
            saves = new S1SaveService();
            if (!Check(string.Equals(Path.GetFullPath(saves.DefaultPath), savePath, StringComparison.OrdinalIgnoreCase),
                       "save_service_uses_command_line_path")) return false;
            originalNormalSave = File.Exists(normalSavePath) ? File.ReadAllBytes(normalSavePath) : null;
            normalSaveObserved = true;
            evidenceDirectory = Path.Combine(Path.GetFullPath(evidence), "S2_automated_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(evidenceDirectory);
            Record("save_path=" + savePath + " evidence_dir=" + evidenceDirectory);
            return true;
        }

        private IEnumerator InputCombat()
        {
            MoveTo(home);
            var position = manager.Player.Position;
            yield return Hold(Key.S, 0.35f);
            Check(Vector3.Distance(position, manager.Player.Position) > 0.05f, "wasd_moves_player");
            MoveTo(home);
            foreach (var slot in new[] { 2, 2, 1, 1, 2 })
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(slot == 1 ? Key.Digit1 : Key.Digit2));
                yield return null;
                yield return null;
                Check(S0InputService.Instance.RequestedWeaponSlot == slot, "requested_weapon_slot", "expected=" + slot);
                Check(root.Weapons.Slot == slot, "weapon_key_selects_exact_slot", "expected=" + slot + " actual=" + root.Weapons.Slot);
                yield return ReleaseKeys();
            }
            SeedWeapons(2, 1, 7);
            yield return Tap(Key.Enter);
            Check(root.Weapons.MagRemaining == 0 && root.Weapons.IsReloading && manager.Inventory.Count("ammo") == 7,
                "last_shot_starts_reload");
            yield return Tap(Key.Enter);
            Check(root.Weapons.MagRemaining == 0 && manager.Inventory.Count("ammo") == 7, "reload_blocks_shot");
            yield return WaitFor(() => !root.Weapons.IsReloading, "automatic_reload_completes");
            Check(TotalAmmo() == 7 && root.Weapons.MagRemaining > 0, "reload_conserves_ammo");
            manager.Vitals.stamina = 100f;
            var stamina = manager.Vitals.stamina;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
            yield return null;
            yield return null;
            Check(root.Dodge != null && root.Dodge.IsDashing, "space_starts_dodge");
            Check(manager.Vitals.stamina < stamina, "dodge_costs_stamina");
            yield return ReleaseKeys();
            yield return Capture("03_combat");
        }

        private IEnumerator PauseFreeze()
        {
            yield return WaitFor(() => !root.Dodge.IsDashing, "dodge_settles");
            MoveTo(home);
            SeedWeapons(2, 0, 12, S2ConfigRuntime.Current.weapons.reloadSeconds);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, 180f);
            manager.Vitals.temperature = 80f;
            manager.Vitals.stamina = 40f;
            yield return Tap(Key.Escape);
            if (!Check(manager.IsPaused && S0WorldState.Current == GameStateId.PauseMenu && Time.timeScale == 0f, "pause_by_escape")) yield break;
            var before = SaveSnapshot();
            var position = manager.Player.Position;
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Space);
            yield return Hold(Key.W, 0.4f);
            var after = SaveSnapshot();
            Check(after.weatherPhase == before.weatherPhase && after.weatherRemaining == before.weatherRemaining, "pause_freezes_weather");
            Check(after.magRemaining == before.magRemaining && after.ammoCount == before.ammoCount &&
                  after.weaponSlot == before.weaponSlot, "pause_freezes_weapons");
            Check(after.reloadRemaining == before.reloadRemaining && after.fireCooldown == before.fireCooldown &&
                  after.meleeCooldown == before.meleeCooldown, "pause_freezes_combat_timers");
            Check(after.vitals.stamina == before.vitals.stamina && after.vitals.temperature == before.vitals.temperature,
                "pause_freezes_stamina_temperature");
            Check(Vector3.Distance(position, manager.Player.Position) < 0.001f && !root.Dodge.IsDashing, "pause_blocks_move_dodge");
            yield return Capture("04_pause");
            yield return Tap(Key.Escape);
            Check(!manager.IsPaused && S0WorldState.Current == GameStateId.Gameplay, "resume_by_escape");
            yield return new WaitForSecondsRealtime(0.3f);
            Check(root.Weather.PhaseRemaining < before.weatherRemaining && root.Weapons.ReloadRemaining < before.reloadRemaining,
                "resume_advances_weather_reload");
            Check(manager.Vitals.stamina > before.vitals.stamina, "resume_stamina_recovers");
            yield return WaitFor(() => !root.Weapons.IsReloading, "resumed_reload_finishes");
            Check(TotalAmmo() == 12, "pause_reload_no_ammo_gain");
        }

        private IEnumerator SaveReload()
        {
            MoveTo(home);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, 180f);
            SeedWeapons(2, 2, 7);
            manager.Vitals.temperature = 82.5f;
            // Pause autosave and menu navigation exercise the production save/load route.
            yield return Tap(Key.Escape);
            if (!Check(manager.IsPaused, "partial_magazine_pause")) yield break;
            var expected = SaveSnapshot();
            Check(expected.magRemaining == 2 && expected.weaponSlot == 2 && Near(expected.vitals.temperature, 82.5f, 0.1f),
                "save_serializes_partial_magazine_slot_temperature");
            for (var round = 0; round < 2; round++)
            {
                yield return ReloadViaPauseMenu();
                Check(root.Weapons.Slot == 2 && root.Weapons.MagRemaining == 2 && TotalAmmo() == 9, "disk_reload_no_ammo_gain", "round=" + round);
                Check(!root.Weapons.IsReloading && Near(manager.Vitals.temperature, expected.vitals.temperature, 0.1f), "disk_reload_temperature_idle");
                if (round == 0) yield return Tap(Key.Escape);
            }
            SeedWeapons(2, 0, 9, S2ConfigRuntime.Current.weapons.reloadSeconds);
            yield return Tap(Key.Escape);
            if (!Check(manager.IsPaused, "inflight_reload_pause")) yield break;
            expected = SaveSnapshot();
            Check(expected.reloadRemaining > 0f, "save_serializes_reload_timer");
            yield return ReloadViaPauseMenu();
            Check(root.Weapons.IsReloading && root.Weapons.MagRemaining == 0 && TotalAmmo() == 9, "disk_reload_preserves_inflight_reload");
            var actual = SaveSnapshot();
            var elapsed = (float)(actual.gameSeconds - expected.gameSeconds);
            Check(actual.reloadRemaining > 0f && actual.reloadRemaining <= expected.reloadRemaining + 0.01f &&
                  actual.reloadRemaining >= expected.reloadRemaining - elapsed - 0.1f, "disk_reload_timer_not_reset");
            yield return WaitFor(() => !root.Weapons.IsReloading, "disk_reload_finishes");
            Check(TotalAmmo() == 9 && root.Weapons.MagRemaining > 0, "restored_reload_conserves_ammo");
            yield return Capture("05_restored");
        }

        private IEnumerator ReloadViaPauseMenu()
        {
            if (!Check(manager.IsPaused, "load_menu_prerequisite")) yield break;
            var previous = manager;
            var disk = saves.Load();
            if (!Check(disk.Succeeded && disk.Data != null, "isolated_disk_load", disk.Code)) yield break;
            // 0=resume, 1=save, 2=load. No direct bootstrap/SceneManager/menu callback fallback.
            yield return Tap(Key.DownArrow);
            yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            yield return WaitFor(() => GameplayReady() && FindFirstObjectByType<S1GameManager>() != previous, "pause_input_reloads_scene");
            if (!Check(GameplayReady() && FindFirstObjectByType<S1GameManager>() != previous, "new_manager_after_load")) yield break;
            BindReferences();
        }

        private IEnumerator CraftWeatherFire()
        {
            MoveTo(home);
            manager.Inventory.Clear();
            Add("basic_tool", 1);
            Add("metal", 1);
            Add("fiber", 4);
            Add("plastic", 2);
            RejectCraft("ammo_pack", "no_workbench");
            RejectCraft("raincoat", "no_workbench");
            BuildFacilities(2);
            manager.Inventory.Clear();
            Add("metal", 1);
            Add("fiber", 4);
            Add("plastic", 2);
            MoveTo(new Vector3(-10f, 0.15f, -6f));
            RejectCraft("ammo_pack", "away_from_raft");
            RejectCraft("raincoat", "away_from_raft");
            MoveTo(home);
            Check(root.TryCraft("ammo_pack"), "craft_ammo_at_workbench");
            Check(manager.Inventory.Count("ammo") == 6 && manager.Inventory.Count("metal") == 0, "ammo_recipe_accounting");
            RejectCraft("ammo_pack", "missing_material");
            Check(root.TryCraft("raincoat"), "craft_raincoat_at_workbench");
            Check(manager.Inventory.Count("raincoat") == 1 && manager.Inventory.Count("fiber") == 0 &&
                  manager.Inventory.Count("plastic") == 0, "raincoat_recipe_accounting");
            Add("fiber", 4);
            Add("plastic", 2);
            RejectCraft("raincoat", "full_output_stack");
            Add("metal", 1);
            Add("ammo", S1ConfigRuntime.Current.items.First(x => x.id == "ammo").maxStack - manager.Inventory.Count("ammo"));
            RejectCraft("ammo_pack", "full_output_stack");
            RejectCraft("unknown_recipe", "unknown_recipe");

            manager.SetGameSecondsForTest(60d);
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Clear, 0.01f);
            yield return WaitFor(() => root.Weather.IsWarning, "clear_to_warning");
            Check(root.Weather.PhaseRemaining >= 29f, "warning_30_seconds");
            // Explicit automated time acceleration of the weather controller only.
            root.Weather.Tick(root.Weather.PhaseRemaining);
            Check(root.Weather.IsRaining && root.Weather.PhaseRemaining >= 120f && root.Weather.PhaseRemaining <= 300f, "rain_duration_bounds");
            manager.Vitals.temperature = 95f;
            yield return new WaitForSecondsRealtime(0.5f);
            Check(manager.Vitals.temperature < 95f && root.VisionDarkness > 0f && RenderSettings.fog, "rain_changes_survival_and_vision");
            var temperature = manager.Vitals.temperature;
            root.Cold.Tick(60f, true, false);
            var unprotectedDrain = temperature - manager.Vitals.temperature;
            temperature = manager.Vitals.temperature;
            root.Cold.Tick(60f, true, manager.Inventory.Count("raincoat") > 0);
            Check(temperature - manager.Vitals.temperature < unprotectedDrain, "raincoat_reduces_cold");
            yield return Capture("06_rain");
            BuildFacilities(3);
            manager.Inventory.Clear();
            Add("wood", Mathf.CeilToInt(S2ConfigRuntime.Current.campfire.costWood));
            yield return Tap(Key.B);
            if (Check(root.CampfireBuilt && S2Campfire.All.Count(x => x != null) == 1, "build_campfire_by_input"))
            {
                Check(manager.Inventory.Count("wood") == 0, "campfire_cost");
                CheckRuntimeMaterials();
                MoveTo(S2Campfire.All.First(x => x != null).transform.position + Vector3.right * 1.5f);
                manager.Vitals.temperature = 80f;
                yield return new WaitForSecondsRealtime(0.5f);
                Check(manager.Vitals.temperature > 80f, "campfire_warms_during_rain");
            }
            manager.SetGameSecondsForTest(S1ConfigRuntime.Current.daySeconds + 1d);
            yield return WaitFor(() => root.VisionDarkness >= 0.8f, "night_vision_darkens");
            yield return Capture("07_night_fire");
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Clear, 180f);
            manager.SetGameSecondsForTest(60d);
            yield return WaitFor(() => root.VisionDarkness <= 0.01f && !RenderSettings.fog, "clear_day_vision_recovers");
        }

        private IEnumerator DeathRecovery(bool empty)
        {
            MoveTo(home);
            SeedWeapons(empty ? 1 : 2, empty ? 0 : 3, 0);
            manager.Inventory.Clear();
            if (!empty) Add("wood", 8);
            manager.ApplyEnemyDamage(1000f);
            Check(!manager.IsDead && manager.DeathCount > 0, "death_respawn_separate_from_cargo", "empty=" + empty);
            Check(root.Weapons.Slot == 1 && root.Weapons.MagRemaining == 0, "death_resets_weapon");
            if (empty) Check(SaveSnapshot().recoveryItems.Count == 0, "empty_recovery_fixture");
            yield return Tap(Key.E);
            Check(!manager.IsDead && manager.Vitals.hp > 0f && S0WorldState.Current == GameStateId.Gameplay,
                "recovery_restores_alive_state", "empty=" + empty);
            if (!empty) Check(manager.Inventory.Count("wood") == 8, "recovery_returns_materials");
            Check(!manager.TryClaimRecoveryForTest(), "recovery_not_repeatable");
            if (!empty) Check(manager.Inventory.Count("wood") == 8, "recovery_no_duplicate_materials");
            if (empty)
            {
                Check(TotalAmmo() == 0, "empty_recovery_no_free_ammo");
                // Independently seed a loaded pistol only after recovery, never in the empty death fixture.
                SeedWeapons(2, 3, 0);
            }
            else
            {
                Check(manager.Inventory.Count("ammo") == 3 && root.Weapons.MagRemaining == 0, "magazine_recovered_as_reserve");
                yield return Tap(Key.Digit2);
                yield return Tap(Key.Enter);
                Check(root.Weapons.IsReloading && root.Weapons.MagRemaining == 0, "recovered_reserve_starts_reload");
                yield return WaitFor(() => !root.Weapons.IsReloading, "recovered_reserve_reload_completes");
                Check(TotalAmmo() == 3 && root.Weapons.MagRemaining > 0, "recovery_reload_no_ammo_gain");
            }
            var position = manager.Player.Position;
            yield return Hold(Key.S, 0.35f);
            Check(Vector3.Distance(position, manager.Player.Position) > 0.05f, "recovery_restores_movement", "empty=" + empty);
            yield return Tap(Key.Digit2);
            var ammo = TotalAmmo();
            yield return Tap(Key.Enter);
            Check(ammo > 0 && TotalAmmo() == ammo - 1, "recovery_restores_shooting", "empty=" + empty);
            yield return Capture(empty ? "09_empty_recovery" : "08_recovery");
        }

        private void CheckRuntimeMaterials()
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true)
                .Concat(manager.Player.GetComponentsInChildren<Renderer>(true));
            foreach (var renderer in renderers.Where(x => x.name.StartsWith("S2_", StringComparison.Ordinal)))
                Check(renderer.sharedMaterials.All(m => m != null && m.shader != null && m.shader.isSupported &&
                          m.shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal)),
                    "runtime_urp_material", renderer.name);
        }

        private void BindReferences()
        {
            manager = FindFirstObjectByType<S1GameManager>();
            root = S2GameplayController.Current;
            var raft = GameObject.Find("S1_Raft");
            if (manager == null || manager.Player == null || root == null || raft == null) throw new InvalidOperationException("Missing gameplay scene references");
            home = raft.transform.position + Vector3.up * 0.15f;
        }

        private void SeedWeapons(int slot, int magazine, int reserve, float reload = -1f)
        {
            Record("setup=automated_weapon_save slot=" + slot + " magazine=" + magazine + " reserve=" + reserve);
            manager.Inventory.Clear();
            if (reserve > 0) Add("ammo", reserve);
            var data = SaveSnapshot();
            data.weaponSlot = slot;
            data.magRemaining = magazine;
            data.ammoCount = reserve;
            data.reloadRemaining = reload;
            data.fireCooldown = 0f;
            data.meleeCooldown = 0f;
            root.RestoreState(data);
            Check(root.Weapons.Slot == slot && root.Weapons.MagRemaining == magazine && manager.Inventory.Count("ammo") == reserve,
                "weapon_setup_applied");
        }

        private void BuildFacilities(int count)
        {
            MoveTo(home);
            foreach (var id in new[] { "purifier_basic", "workbench_basic", "storage_basic" }.Take(count))
            {
                if (manager.HasFacility(id)) continue;
                manager.Inventory.Clear();
                foreach (var amount in S1ConfigRuntime.Current.recipes.First(x => x.id == id).inputs) Add(amount.itemId, amount.quantity);
                Check(manager.TryBuildNextFacility(), "setup_start_facility", id);
                manager.AdvanceGameTimeForTest(S1ConfigRuntime.Current.recipes.First(x => x.id == id).productionSeconds + .01f);
                Check(manager.HasFacility(id), "setup_build_facility", id);
            }
        }

        private void RejectCraft(string recipe, string reason)
        {
            var before = InventorySignature();
            Check(!root.TryCraft(recipe), "craft_rejected", recipe + ":" + reason);
            Check(InventorySignature() == before, "failed_craft_keeps_all_materials", recipe + ":" + reason);
        }

        private string InventorySignature() => string.Join("|", manager.Inventory.ToEntries().Select(x => x.itemId + ":" + x.quantity));
        private int TotalAmmo() => root.Weapons.MagRemaining + manager.Inventory.Count("ammo");
        private void Add(string id, int count) => Check(manager.Inventory.TryAdd(id, count, out var error), "setup_add", id + ":" + error);
        private void MoveTo(Vector3 position) => Check(manager.Player.SetSpawnState(position, Vector3.forward), "setup_position", position.ToString());

        private S1SaveData SaveSnapshot()
        {
            var result = manager.Save();
            if (!Check(result.Succeeded && result.Data != null, "save_isolated_slot", result.Code))
                throw new InvalidOperationException("Cannot continue save-dependent check: " + result.Code);
            return result.Data;
        }

        private static bool GameplayReady() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
            S0WorldState.Current == GameStateId.Gameplay && S2GameplayController.Current?.Weapons != null &&
            FindFirstObjectByType<S1GameManager>()?.Vitals != null;

        private IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            yield return ReleaseKeys();
        }

        private IEnumerator Hold(Key key, float seconds)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return new WaitForSecondsRealtime(seconds);
            yield return ReleaseKeys();
        }

        private IEnumerator ReleaseKeys()
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private IEnumerator WaitFor(Func<bool> predicate, string step)
        {
            var deadline = Time.realtimeSinceStartup + StepTimeout;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Check(predicate(), step, "scene=" + SceneManager.GetActiveScene().name + " state=" + S0WorldState.Current);
        }

        private IEnumerator Capture(string name)
        {
            var path = Path.Combine(evidenceDirectory, name + ".png");
            // CaptureScreenshot schedules a real end-of-frame screen grab, including the UI.
            ScreenCapture.CaptureScreenshot(path);
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!IsPng(path) && Time.realtimeSinceStartup < deadline) yield return null;
            if (Check(IsPng(path), "screenshot_written", name)) captures.Add(path);
        }

        private static bool IsPng(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                var bytes = File.ReadAllBytes(path);
                var end = bytes.Length - 12;
                return bytes.Length > 45 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 &&
                       bytes[4] == 13 && bytes[5] == 10 && bytes[6] == 26 && bytes[7] == 10 &&
                       bytes[end] == 0 && bytes[end + 1] == 0 && bytes[end + 2] == 0 && bytes[end + 3] == 0 &&
                       bytes[end + 4] == 73 && bytes[end + 5] == 69 && bytes[end + 6] == 78 && bytes[end + 7] == 68;
            }
            catch (IOException) { return false; }
        }

        private IEnumerator RunCase(string name, IEnumerator routine)
        {
            currentCase = name;
            Record("case=" + name + " phase=begin");
            var failedBefore = failures;
            yield return Guard(routine);
            completedCases.Add(name);
            Record("case=" + name + " phase=end new_failures=" + (failures - failedBefore));
        }

        // Flatten nested iterators so exceptions from every helper are counted, not silently lost
        // when Unity abandons a child coroutine. Independent cases can still run after a failure.
        private IEnumerator Guard(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0 && !finished)
            {
                object next = null;
                Exception error = null;
                var hasNext = false;
                try
                {
                    hasNext = stack.Peek().MoveNext();
                    if (hasNext) next = stack.Peek().Current;
                }
                catch (Exception ex) { error = ex; }
                if (error != null)
                {
                    Check(false, "exception", error.ToString());
                    yield break;
                }
                if (!hasNext) { stack.Pop(); continue; }
                // Yield instructions implement IEnumerator too, but must be scheduled by Unity.
                if (next is IEnumerator nested && !(next is CustomYieldInstruction)) stack.Push(nested);
                else yield return next;
            }
        }

        private bool Check(bool ok, string id, string detail = "")
        {
            checks++;
            if (!ok) failures++;
            Record("check=" + id + " ok=" + (ok ? "true" : "false") + " case=" + currentCase + " " + OneLine(detail));
            return ok;
        }

        private void Record(string text)
        {
            var line = "S2_SMOKE " + text;
            records.Add(line);
            Debug.Log(line);
        }

        private void Finish()
        {
            if (finished) return;
            try
            {
                if (normalSaveObserved)
                {
                    var current = File.Exists(normalSavePath) ? File.ReadAllBytes(normalSavePath) : null;
                    Check(originalNormalSave == null ? current == null : current != null && originalNormalSave.SequenceEqual(current),
                        "normal_slot_unchanged");
                }
                if (!string.IsNullOrEmpty(evidenceDirectory))
                {
                    // Write first; a report failure must affect the exit code and final log line.
                    File.WriteAllLines(Path.Combine(evidenceDirectory, "S2_acceptance.log"), records, Encoding.UTF8);
                }
                else Check(false, "evidence_directory_unavailable");
            }
            catch (Exception ex) { Check(false, "report_or_isolation_error", ex.Message); }
            var result = "S2_SMOKE result=" + (failures == 0 ? "PASS" : "FAIL") + " mode=automated human_review=false checks=" + checks +
                         " failures=" + failures + " screenshots=" + captures.Count + " exit_code=" + (failures == 0 ? 0 : 1);
            try
            {
                if (!string.IsNullOrEmpty(evidenceDirectory))
                    File.AppendAllText(Path.Combine(evidenceDirectory, "S2_acceptance.log"), result + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                failures++;
                result = "S2_SMOKE result=FAIL mode=automated human_review=false failures=" + failures + " exit_code=1 report_error=" + OneLine(ex.Message);
            }
            finished = true;
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            Debug.Log(result);
            // Never report PASS from merely reaching the scene. Every failed check persists.
            Application.Quit(failures == 0 ? 0 : 1);
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (instance == this) instance = null;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
        }

        private static string RequiredArgument(string[] args, string name)
        {
            var indices = Enumerable.Range(0, args.Length).Where(i => args[i] == name).ToArray();
            if (indices.Length != 1 || indices[0] + 1 >= args.Length || args[indices[0] + 1].StartsWith("-", StringComparison.Ordinal)) return null;
            return args[indices[0] + 1];
        }

        private static bool IsAbsolute(string path) => Path.IsPathRooted(path) && !string.IsNullOrEmpty(Path.GetDirectoryName(path)) &&
            (Path.DirectorySeparatorChar != '\\' || path.StartsWith(@"\\", StringComparison.Ordinal) ||
             (path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')));
        private static bool Near(float a, float b, float tolerance) => Mathf.Abs(a - b) <= tolerance;
        private static string OneLine(string value) => (value ?? "").Replace('\r', ' ').Replace('\n', ' ');
    }
}
