using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.S2;
using Aqua.S3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Aqua.Presentation
{
    /// <summary>
    /// Opt-in built-player engineering review, not human art acceptance.
    /// -aquaVisualReview -aquaSavePath ABSOLUTE_FRESH_JSON -aquaEvidenceDir ABSOLUTE_DIRECTORY
    /// Boots through the title with real Input System events. Fixture materials are explicit and consumed.
    /// </summary>
    public sealed class AquaVisualReviewProbe : MonoBehaviour
    {
        private const float RunTimeout = 120f;
        private const float StepTimeout = 15f;
        private static AquaVisualReviewProbe instance;
        private readonly List<string> records = new List<string>();
        private readonly Dictionary<string, byte[]> protectedSaves = new Dictionary<string, byte[]>();
        private readonly List<S1Enemy> suspendedEnemies = new List<S1Enemy>();
        private Keyboard keyboard;
        private Mouse mouse;
        private S1GameManager manager;
        private S2GameplayController controller;
        private AquaEnvironmentTestPanel panel;
        private string evidenceDirectory;
        private string savePath;
        private float startedAt;
        private bool finished, sawBoot, sawTitle;
        private int checks, failures, captures, tracedShots;
        private Vector3 cameraPosition;
        private Quaternion cameraRotation;
        private float cameraSize;
        private string currentStep = "startup";
        private S1ClockRuntime Clock => manager.Clock as S1ClockRuntime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (!Environment.GetCommandLineArgs().Contains("-aquaVisualReview") || instance != null) return;
            new GameObject("Aqua_VisualReview_AUTOMATED").AddComponent<AquaVisualReviewProbe>();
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
            if (finished || Time.realtimeSinceStartup - startedAt <= RunTimeout) return;
            Check(false, "run_timeout", currentStep);
            Finish();
            StopAllCoroutines();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "Boot") sawBoot = true;
            if (scene.name == "Title" && sawBoot) sawTitle = true;
            Record("scene=" + scene.name);
        }

        private void OnLog(string message, string trace, LogType type)
        {
            if (finished || message.StartsWith("AQUA_VISUAL_REVIEW", StringComparison.Ordinal)) return;
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            checks++;
            failures++;
            records.Add("AQUA_VISUAL_REVIEW check=unity_log ok=false type=" + type + " message=" + OneLine(message) + " trace=" + OneLine(trace));
        }

        private IEnumerator Run()
        {
            Record("mode=automated human_review=false fixture=public_gameplay_APIs input=InputSystem.QueueStateEvent");
            if (!PrepareOutput()) yield break;
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title, "boot_title");
            Require(sawBoot && sawTitle && S0InputService.Instance?.IsReady == true, "normal_boot_title_input");
            yield return Tap(Key.Enter);
            yield return WaitFor(GameplayReady, "title_enter_new_game");
            Bind();
            Require(manager.SalvageCount == 0 && !manager.HasFacility("purifier_basic"), "fresh_game");
            if (manager.BaseExtension != null)
                yield return Capture("00_新游戏2D开场_自动化实机", false);
            yield return BuildFixture();
            manager.SpawnEnemyForTest();
            foreach (var enemy in FindObjectsByType<S1Enemy>(FindObjectsSortMode.None))
            {
                if (!enemy.enabled) continue;
                suspendedEnemies.Add(enemy);
                enemy.enabled = false;
            }
            Require(suspendedEnemies.Count == 1, "isolated_ui_enemy_fixture");
            Record("fixture=noncombat_UI_review shark_spawn=public_gameplay_API enemy_updates_suspended=true combat_verified_by_separate_regressions");
            Record("fixture=loaded_pistol magazine=" + S2ConfigRuntime.Current.weapons.magSize + " source=public_runtime_restore_for_click_through_check");
            controller.Weapons.RestoreFromSave(2, S2ConfigRuntime.Current.weapons.magSize, -1f, 0f, 0f);
            controller.Weapons.ShotTraced += OnShot;
            var ammoBefore = TotalAmmo();
            var deathsBefore = manager.DeathCount;
            yield return Tap(Key.F6);
            Require(panel.IsOpen, "f6_opens_panel");
            yield return ClickControl(2);
            Check(Clock.InspectionRate == 5f, "mouse_selects_5x");
            yield return ClickControl(1);
            Check(Clock.InspectionRate == 1f, "mouse_selects_normal_rate");
            yield return ClickControl(3);
            Require(Clock.InspectionRate == 20f, "mouse_selects_20x");
            var seconds = manager.GameSeconds;
            var elapsed = Time.time;
            yield return new WaitForSecondsRealtime(0.4f);
            var ratio = (manager.GameSeconds - seconds) / Math.Max(0.001, Time.time - elapsed);
            Check(ratio > 16d && ratio < 24d && Time.timeScale == 1f, "clock_accelerates_without_global_scale", "ratio=" + ratio.ToString("0.00"));
            yield return ClickControl(0);
            Require(Clock.InspectionRate == 0f, "mouse_freezes_clock");
            seconds = manager.GameSeconds;
            var weatherRemaining = controller.Weather.PhaseRemaining;
            yield return new WaitForSecondsRealtime(0.3f);
            Check(manager.GameSeconds == seconds && controller.Weather.PhaseRemaining < weatherRemaining, "clock_only_pause_keeps_weather_running");
            yield return ClickControl(3);
            yield return Tap(Key.Escape);
            Require(!panel.IsOpen && !manager.IsPaused, "escape_closes_environment_panel_before_pausing");
            yield return Tap(Key.Escape);
            Require(manager.IsPaused && Time.timeScale == 0f, "escape_pauses_game");
            seconds = manager.GameSeconds;
            weatherRemaining = controller.Weather.PhaseRemaining;
            var temperature = manager.Vitals.temperature;
            yield return new WaitForSecondsRealtime(0.3f);
            yield return Tap(Key.F6);
            Check(manager.GameSeconds == seconds && controller.Weather.PhaseRemaining == weatherRemaining && manager.Vitals.temperature == temperature,
                "game_pause_freezes_clock_weather_temperature");
            Check(!panel.SetClockRate(5f) && !panel.SetWeatherPreset(S2WeatherPhase.Rain), "pause_rejects_inspection_changes");
            yield return Tap(Key.Escape);
            Require(!manager.IsPaused, "escape_resumes_game");
            yield return Tap(Key.F6);
            Require(panel.IsOpen, "f6_reopens_panel_after_resume");

            yield return ClickControl(4);
            Check(!manager.IsNight && Clock.InspectionRate == 0f &&
                Math.Abs(manager.GameSeconds % S1ConfigRuntime.Current.gameDaySeconds - S1ConfigRuntime.Current.daySeconds * 0.06f) < 0.01d, "morning_preset");
            yield return ClickControl(6);
            Check(!manager.IsNight && Clock.InspectionRate == 0f &&
                Math.Abs(manager.GameSeconds % S1ConfigRuntime.Current.gameDaySeconds - S1ConfigRuntime.Current.daySeconds * 0.96f) < 0.01d, "dusk_preset");

            yield return ClickControl(5);
            yield return ClickControl(8);
            Require(!manager.IsNight && Clock.InspectionRate == 0f && controller.Weather.Phase == S2WeatherPhase.Clear, "day_clear_preset");
            yield return Tap(Key.F6);
            yield return WaitFor(() => controller.VisionDarkness <= 0.01f, "day_light_settles");
            yield return new WaitForSecondsRealtime(0.3f);
            RememberCamera();
            CheckHudLayout();
            yield return Capture("01_白天_自动化实机", true);
            var buildHud = FindFirstObjectByType<S3BuildController>();
            if (buildHud != null)
            {
                buildHud.OpenFacilityPanel(S3FacilityPanelKind.Workbench);
                yield return null; yield return null;
                Check(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text == "制作雨衣"),
                    "raincoat_recipe_in_workbench");
                CheckVisibleTextFits(nameof(AquaS3BuildHudCanvas), "workbench_recipe_titles_materials_and_commands_fit");
                yield return Capture("01a_工作台_自动化实机", true);
                buildHud.OpenFacilityPanel(S3FacilityPanelKind.Purifier);
                Require(buildHud.TryStartPurifier(1, out var purifierError), "purifier_starts_for_progress_capture", purifierError);
                manager.AdvanceGameTimeForTest(1f);
                yield return null; yield return null;
                Check(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text == "净水进度"), "purifier_progress_bar_visible");
                CheckVisibleTextFits(nameof(AquaS3BuildHudCanvas), "purifier_and_commands_fit");
                yield return Capture("01b_净水器_自动化实机", true);
                buildHud.StopPurifier(out _);
                buildHud.OpenFacilityPanel(S3FacilityPanelKind.None);
            }

            yield return Tap(Key.F6);
            yield return ClickControl(7);
            Require(manager.IsNight && Clock.InspectionRate == 0f, "night_preset");
            yield return Tap(Key.F6);
            yield return WaitFor(() => controller.VisionDarkness >= S2ConfigRuntime.Current.vision.maxDarkness - 0.01f, "night_light_settles");
            yield return Capture("02_夜晚_自动化实机", true);

            yield return Tap(Key.F6);
            yield return ClickControl(5);
            yield return ClickControl(9);
            Check(controller.Weather.Phase == S2WeatherPhase.Warning, "weather_warning_preset");
            yield return ClickControl(10);
            Require(controller.Weather.IsRaining, "weather_rain_preset");
            yield return Tap(Key.F6);
            yield return WaitFor(() => Mathf.Abs(controller.VisionDarkness - 0.65f) <= 0.01f, "rain_light_settles");
            yield return Capture("03_暴雨_自动化实机", true);

            yield return Tap(Key.Tab);
            Require(manager.InventoryPanelOpen, "tab_opens_inventory");
            yield return null;
            CheckChineseUi();
            var backpackHud = FindFirstObjectByType<S1HudController>();
            Check(backpackHud.BackpackSlotRect(backpackHud.BackpackVisibleSlots - 1).yMax + 8f <=
                backpackHud.InventoryPanelRect.yMax - 66f, "backpack_last_row_leaves_space_for_page_hint");
            yield return Capture("04_中文库存_自动化实机", true);
            Check(!panel.SetClockRate(5f), "inventory_suspends_inspection_input");
            yield return Tap(Key.Tab);
            Require(manager.OpenStoragePanel(), "storage_opens_at_fixture_raft");
            var storageContainerId = manager.StorageContainerId;
            Check(!string.IsNullOrEmpty(storageContainerId), "storage_has_stable_building_identity");
            yield return null; yield return null;
            var storageHud = FindFirstObjectByType<S1HudController>();
            Check(storageHud.BackpackSlotRect(0).y >= storageHud.StorageTabRect(0).yMax + 4f &&
                storageHud.BackpackSlotRect(24).yMax + 4f <= storageHud.InventoryFeedbackRect.y &&
                storageHud.StorageUpgradeRect.yMax <= storageHud.InventoryPanelRect.yMax,
                "storage_grid_tabs_feedback_and_footer_do_not_overlap");
            Check(manager.StorageSlotCapacity == 25 && storageHud.BackpackVisibleSlots == 25, "new_storage_is_25_slots");
            Require(manager.TryTransferStorage("wood", 1, true), "storage_fixture_deposit");
            yield return ClickInventoryRect(storageHud.BackpackSlotRect(0));
            CheckVisibleTextFits(nameof(AquaHudCanvas), "storage_grid_detail_and_upgrade_fit");
            yield return Capture("04a_储物箱_自动化实机", true);
            Require(!manager.TryExpandStorageWithMaterials() && manager.Status.Contains("缺"), "storage_upgrade_reports_exact_shortage");
            yield return null; yield return null;
            Check(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text.Contains("材料不足")), "shortage_visible_inside_inventory");
            yield return Capture("04b_储物箱缺材料_自动化实机", true);
            Add("enemy_scrap", 3); Add("metal", 5);
            yield return ClickInventoryRect(storageHud.StorageUpgradeRect);
            Check(manager.StorageSlotCapacity == 50 && storageHud.BackpackPageCount == 2, "storage_upgrades_to_50_and_paginates");
            yield return ClickInventoryRect(storageHud.StorageTabRect(1));
            Check(storageHud.StorageShowingBackpack && storageHud.GridSlots.Count > 0, "storage_backpack_tab_supports_deposit");
            yield return Capture("04c_储物箱背包页_自动化实机", true);
            manager.CloseInventoryPanel();
            yield return Tap(Key.F6);
            yield return ClickControl(5);
            yield return ClickControl(8);
            yield return WaitFor(() => controller.VisionDarkness <= 0.01f, "clear_day_recovers");
            CheckChineseUi();
            yield return Capture("05_环境验收面板_自动化实机", true);
            Check(tracedShots == 0 && TotalAmmo() == ammoBefore, "all_panel_clicks_do_not_fire", "shots=" + tracedShots + " ammo=" + TotalAmmo());
            Check(manager.DeathCount == deathsBefore, "ui_fixture_does_not_die", "deaths=" + manager.DeathCount);

            // Exercise the real pause-menu load path; a fresh clock must not inherit inspection speed.
            yield return ClickControl(3);
            yield return Tap(Key.Escape);
            Require(!panel.IsOpen && !manager.IsPaused, "escape_closes_panel_before_save");
            yield return Tap(Key.Escape);
            Require(manager.IsPaused, "isolated_pause_menu_open");
            yield return Capture("06_暂停与存档菜单_自动化实机", true);
            yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            Require(File.Exists(savePath), "explicit_pause_save_exists");
            var oldManager = manager;
            yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            yield return WaitFor(() => GameplayReady() && FindFirstObjectByType<S1GameManager>() != oldManager, "pause_menu_loads_saved_scene");
            Bind();
            Check(Clock.InspectionRate == 1f && !panel.IsOpen, "load_resets_inspection_rate");
            Check(manager.StorageContainerId == storageContainerId && manager.StorageSlotCapacity == 50 &&
                manager.StoredItemCountForContainer(storageContainerId) == 1, "load_retains_storage_identity_capacity_and_contents");
            Check(manager.HasFacility("purifier_basic") && manager.HasFacility("workbench_basic") && manager.HasFacility("storage_basic") && controller.CampfireBuilt,
                "load_retains_fixture_facilities");
            var decks = FindFirstObjectByType<S3BuildController>()?.Construction.Modules.Where(module => module.IsCore).ToArray();
            if (decks != null)
                Check(decks.All(deck => deck.View.GetComponent<MeshRenderer>().sharedMaterial != null &&
                    deck.View.GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_ZWrite") == 1f), "loaded_deck_materials_are_alive_and_opaque");
            Check(captures == (manager.BaseExtension != null ? 15 : 9), "required_screenshots_complete", "count=" + captures);
            yield return Tap(Key.Escape);
            Require(manager.IsPaused, "loaded_game_can_pause");
            for (var option = 0; option < 5; option++) yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title,
                "pause_returns_to_title");
            Check(FindFirstObjectByType<S1GameManager>() == null &&
                FindFirstObjectByType<AquaHudCanvas>() == null && FindFirstObjectByType<AquaS3BuildHudCanvas>() == null,
                "return_to_title_removes_gameplay_and_pause_hud");
        }

        private bool PrepareOutput()
        {
            var args = Environment.GetCommandLineArgs();
            savePath = Argument(args, "-aquaSavePath");
            var evidence = Argument(args, "-aquaEvidenceDir");
            if (!Check(!string.IsNullOrWhiteSpace(savePath) && !string.IsNullOrWhiteSpace(evidence), "required_paths")) return false;
            if (!Check(IsAbsolute(savePath) && IsAbsolute(evidence), "absolute_paths")) return false;
            savePath = Path.GetFullPath(savePath);
            var normal = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "s1_slot0.json"));
            if (!Check(!string.Equals(savePath, normal, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetExtension(savePath), ".json", StringComparison.OrdinalIgnoreCase), "isolated_json_path")) return false;
            if (!Check(!Directory.Exists(savePath) && new[] { savePath, savePath + ".tmp", savePath + ".bak" }.All(path => !File.Exists(path)), "fresh_save_path")) return false;
            if (!Check(!args.Contains("-aquaSmokeS1") && !args.Contains("-aquaSmokeS2"), "exclusive_probe_switch")) return false;
            if (!Check(string.Equals(Path.GetFullPath(new S1SaveService().DefaultPath), savePath, StringComparison.OrdinalIgnoreCase), "save_override_active")) return false;
            foreach (var path in new[] { normal, normal + ".tmp", normal + ".bak" })
                protectedSaves.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
            evidenceDirectory = Path.Combine(Path.GetFullPath(evidence), "VisualReview_automated_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(evidenceDirectory);
            Record("save_path=" + savePath + " evidence_dir=" + evidenceDirectory);
            return true;
        }

        private IEnumerator BuildFixture()
        {
            currentStep = "fixture";
            Record("fixture=raft_3_facilities_campfire seeded_materials_are_automated_setup_not_earned_progress");
            var raft = GameObject.Find("S1_Raft");
            Require(raft != null, "raft_exists");
            Require(manager.Player.SetSpawnState(raft.transform.position + Vector3.up * 0.15f, Vector3.forward), "fixture_player_at_raft");
            var construction = FindFirstObjectByType<S3BuildController>();
            if (construction != null)
            {
                manager.Inventory.Clear();
                var campfireRecipe = S3RuntimeConfig.Load().BuildRecipe(S3ModuleKind.Campfire);
                foreach (var amount in campfireRecipe.inputs) Add(amount.itemId, amount.quantity);
                yield return Tap(Key.B);
                Require(construction.IsBuildMode && construction.CurrentModuleKind == S3ModuleKind.Campfire, "b_defaults_to_campfire");
                Require(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text == construction.BuildTimingHint), "build_seconds_visible_on_canvas");
                yield return Capture("00a_火堆建造预览_自动化实机", false);
                yield return Tap(Key.B);
                Require(construction.TryBuildLegacyCampfire(out var error), "fixture_start_campfire", error);
                yield return null;
                Require(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text.StartsWith("施工：火堆")), "construction_countdown_visible_on_canvas");
                Check(FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.isActiveAndEnabled && text.text == "施工进度"), "construction_progress_bar_visible");
                yield return Capture("00b_火堆施工倒计时_自动化实机", false);
                manager.AdvanceGameTimeForTest(campfireRecipe.productionSeconds + 0.01f);
                Require(construction.CampfireCompleted && controller.CampfireBuilt, "fixture_campfire_complete");
            }
            foreach (var id in new[] { "purifier_basic", "workbench_basic", "storage_basic" })
            {
                manager.Inventory.Clear();
                var recipe = S1ConfigRuntime.Current.recipes.First(item => item.id == id);
                foreach (var amount in recipe.inputs) Add(amount.itemId, amount.quantity);
                Require(manager.TryBuildNextFacility(), "fixture_build_" + id);
                manager.AdvanceGameTimeForTest(recipe.productionSeconds + 0.01f);
                Require(manager.HasFacility(id), "fixture_complete_" + id);
            }
            manager.Inventory.Clear();
            if (construction == null)
            {
                Add("wood", Mathf.CeilToInt(S2ConfigRuntime.Current.campfire.costWood));
                yield return Tap(Key.B);
                Require(controller.CampfireBuilt && manager.Inventory.Count("wood") == 0, "fixture_campfire_input_consumes_materials");
            }
            foreach (var id in new[] { "hook", "wood", "metal", "plastic", "fiber", "canned_food", "clean_water", "polluted_water", "medkit_basic" }) Add(id, 1);
            yield return new WaitForSecondsRealtime(0.5f);
            if (construction != null)
            {
                var deck = construction.Construction.Modules.First(module => module.IsCore);
                var label = deck.View.GetComponentInChildren<AquaWorldLabel>();
                Require(label != null, "deck_world_label_exists");
                var text = label.GetComponent<TextMesh>();
                Check(text.font.HasCharacter('甲') && text.font.HasCharacter('板') && text.text.Contains("甲板"), "deck_name_uses_bundled_cjk_glyphs");
                var point = Camera.main.WorldToScreenPoint(deck.View.GetComponent<Collider>().bounds.center);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(point.x, point.y) });
                yield return null; yield return null;
                var right = label.transform.TransformVector(Vector3.right);
                var up = label.transform.TransformVector(Vector3.up);
                Check(Mathf.Abs(right.magnitude - 1f) < .001f && Mathf.Abs(up.magnitude - 1f) < .001f &&
                    Mathf.Abs(Vector3.Dot(right, up)) < .001f, "deck_label_preserves_world_size_and_square_glyph_axes");
                yield return Capture("00c_甲板中文名称_自动化实机", false);
            }
        }

        private void Add(string id, int quantity) => Require(manager.Inventory.TryAdd(id, quantity, out var error), "fixture_add_" + id, error);

        private IEnumerator ClickInventoryRect(Rect rect)
        {
            var position = new Vector2(rect.center.x, Screen.height - rect.center.y);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null; yield return null;
        }
        private int TotalAmmo() => controller.Weapons.MagRemaining + manager.Inventory.Count("ammo");
        private void OnShot(Vector3 from, Vector3 to) => tracedShots++;

        private static bool GameplayReady() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
            S0WorldState.Current == GameStateId.Gameplay && S2GameplayController.Current?.Weapons != null &&
            FindFirstObjectByType<S1GameManager>()?.Vitals != null && FindFirstObjectByType<AquaEnvironmentTestPanel>() != null;

        private void Bind()
        {
            manager = FindFirstObjectByType<S1GameManager>();
            controller = S2GameplayController.Current;
            panel = FindFirstObjectByType<AquaEnvironmentTestPanel>();
            Require(manager != null && controller != null && panel != null && Clock != null, "bind_gameplay");
        }

        private IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }

        private IEnumerator ClickControl(int index)
        {
            Require(panel.IsOpen, "panel_open_before_click", "button=" + index);
            var rect = panel.ControlRect(index);
            var position = new Vector2(rect.center.x, Screen.height - rect.center.y);
            var ammoBefore = TotalAmmo();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
            yield return null;
            Require(S1GameManager.IsWorldPointerBlocked(), "panel_blocks_world_pointer", "button=" + index);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position }.WithButton(MouseButton.Left));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position });
            yield return null;
            yield return null;
            Check(TotalAmmo() == ammoBefore, "panel_click_keeps_ammo", "button=" + index);
        }

        private IEnumerator WaitFor(Func<bool> condition, string step)
        {
            currentStep = step;
            var deadline = Time.realtimeSinceStartup + StepTimeout;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Require(condition(), step, "scene=" + SceneManager.GetActiveScene().name);
        }

        private void RememberCamera()
        {
            Require(Camera.main != null && Camera.main.orthographic, "orthographic_camera");
            cameraPosition = Camera.main.transform.position;
            cameraRotation = Camera.main.transform.rotation;
            cameraSize = Camera.main.orthographicSize;
            Record("camera_position=" + cameraPosition + " rotation=" + cameraRotation.eulerAngles + " size=" + cameraSize + " resolution=" + Screen.width + "x" + Screen.height);
        }

        private void CheckChineseUi()
        {
            var labels = FindObjectsByType<Text>(FindObjectsSortMode.None).Where(text => text.isActiveAndEnabled).Select(text => text.text).ToArray();
            var combined = string.Join(" | ", labels);
            Check(manager.InventoryPanelOpen ? combined.Contains("负重") : combined.Contains("生命") && combined.Contains("口渴"), "chinese_status_labels");
            if (manager.InventoryPanelOpen) Check(combined.Contains("木材") && combined.Contains("金属"), "chinese_inventory_names");
            Check(!Regex.IsMatch(combined, @"\b(?:wood|metal|plastic|fiber|polluted_water|clean_water|medkit_basic|Clear|Rain|Warning|Idle|Ready|HP)\b|\bS[012]_[A-Z_]+\b"),
                "no_known_raw_ids_or_english_status", OneLine(combined));
        }

        private void CheckHudLayout()
        {
            var viewport = new Rect(0, 0, Screen.width, Screen.height);
            var panels = new[] { AquaHudLayout.StatusPanel, AquaHudLayout.MapPanel, AquaHudLayout.CommandPanel,
                AquaHudLayout.InformationPanel, AquaHudLayout.FacilityPanel };
            Check(panels.All(rect => viewport.Contains(rect.min) && viewport.Contains(rect.max - Vector2.one)),
                "hud_panels_within_actual_resolution", Screen.width + "x" + Screen.height);
            Check(!AquaHudLayout.InformationPanel.Overlaps(AquaHudLayout.CommandPanel) &&
                !AquaHudLayout.FacilityPanel.Overlaps(AquaHudLayout.InformationPanel) &&
                !AquaHudLayout.StatusPanel.Overlaps(AquaHudLayout.FacilityPanel), "hud_panels_do_not_overlap");
            var labels = FindObjectsByType<Text>(FindObjectsSortMode.None).Where(text => text.isActiveAndEnabled).Select(text => text.text).ToArray();
            Check(labels.Count(text => text == "吃罐头") == 1 && labels.Count(text => text == "喝净水") == 1 &&
                !labels.Any(text => text.StartsWith("制作弹药") || text.StartsWith("制作雨衣")), "single_survival_bar_and_no_global_crafting");
            Check(new[] { "生命", "饥饿", "口渴", "耐力", "负重" }.All(name => labels.Count(text => text == name) == 1),
                "six_needs_have_one_hud_column");
            CheckVisibleTextFits(nameof(AquaS3BuildHudCanvas), "command_labels_keys_and_quantities_fit");
            CheckVisibleTextFits(nameof(AquaHudCanvas), "survival_labels_have_rendered_glyphs_and_fit");
            CheckVisibleTextFits(nameof(AquaS4HudCanvas), "navigation_map_coordinates_and_weather_fit");
        }

        private void CheckVisibleTextFits(string canvasName, string checkName)
        {
            Canvas.ForceUpdateCanvases();
            var labels = FindObjectsByType<Text>(FindObjectsSortMode.None).Where(text => text.isActiveAndEnabled &&
                !string.IsNullOrEmpty(text.text) && text.GetComponentInParent<Canvas>()?.name == canvasName).ToArray();
            // Active text with the expected string can still render no glyphs when its line height
            // exceeds a scaled rectangle. Measure unconstrained preferred height at the actual width.
            var clipped = labels.Where(text => text.preferredHeight > text.rectTransform.rect.height + .5f).ToArray();
            var blank = labels.Where(text => text.cachedTextGenerator.vertexCount < 4).ToArray();
            Check(labels.Length > 0 && clipped.Length == 0 && blank.Length == 0, checkName, "labels=" + labels.Length +
                " blank=" + string.Join(";", blank.Select(text => OneLine(text.text))) +
                " clipped=" + string.Join(";", clipped.Select(text => OneLine(text.text) + " font=" + text.fontSize +
                    " needs=" + text.preferredHeight.ToString("0.0") + " available=" + text.rectTransform.rect.height.ToString("0.0"))));
        }

        private IEnumerator Capture(string name, bool compareCamera)
        {
            currentStep = name;
            if (compareCamera)
                Check(Vector3.Distance(Camera.main.transform.position, cameraPosition) < 0.02f &&
                    Quaternion.Angle(Camera.main.transform.rotation, cameraRotation) < 0.1f &&
                    Mathf.Abs(Camera.main.orthographicSize - cameraSize) < 0.001f, "same_camera", name);
            yield return new WaitForEndOfFrame();
            var path = Path.Combine(evidenceDirectory, name + ".png");
            if (Application.isBatchMode) yield return CaptureOffscreenFrame(path);
            else ScreenCapture.CaptureScreenshot(path);
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!IsPng(path) && Time.realtimeSinceStartup < deadline) yield return null;
            Require(IsPng(path), "screenshot_written", name);
            captures++;
            Record("capture=" + path + " actual_engine_frame=true capture_mode=" +
                (Application.isBatchMode ? "offscreen_camera_and_canvas" : "screen") + " automated_fixture=true art_acceptance=false");
        }

        private IEnumerator CaptureOffscreenFrame(string path)
        {
            var camera = Camera.main;
            Require(camera != null, "capture_game_camera");
            var overlays = Resources.FindObjectsOfTypeAll<Canvas>()
                .Where(canvas => canvas.gameObject.scene.IsValid() && canvas.gameObject.scene.isLoaded &&
                    canvas.isActiveAndEnabled && canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            Require(overlays.Length > 0, "capture_overlay_canvases_exist", "count=" + overlays.Length);
            var overlayCameras = overlays.Select(canvas => canvas.worldCamera).ToArray();
            var overlayPlanes = overlays.Select(canvas => canvas.planeDistance).ToArray();
            var overlayOrders = overlays.Select(canvas => canvas.sortingOrder).ToArray();
            var originalTarget = camera.targetTexture;
            var originalActive = RenderTexture.active;
            var target = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
            Texture2D frame = null;
            try
            {
                Require(target.Create(), "capture_target_created");
                camera.targetTexture = target;
                foreach (var canvas in overlays)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    // Camera-space capture must preserve the overlay's precedence over world sprites.
                    canvas.sortingOrder += 30000;
                    canvas.planeDistance = Mathf.Clamp(1f, camera.nearClipPlane + 0.01f, camera.farClipPlane - 0.01f);
                }
                Canvas.ForceUpdateCanvases();
                yield return null;
                yield return new WaitForEndOfFrame();
                Canvas.ForceUpdateCanvases();
                Record("capture_canvas_state=" + string.Join(";", overlays.Select(canvas => canvas.name + ":" + canvas.transform.position + ":" + canvas.transform.localScale)));
                var request = new RenderPipeline.StandardRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "capture_render_request_supported");
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                frame = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                frame.ReadPixels(new Rect(0f, 0f, target.width, target.height), 0, 0, false);
                frame.Apply(false, false);
                Require(frame.GetPixels32().Count(pixel => (int)pixel.r + pixel.g + pixel.b > 30) > target.width * target.height / 100,
                    "capture_has_visible_pixels", Path.GetFileName(path));
                File.WriteAllBytes(path, frame.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = originalActive;
                camera.targetTexture = originalTarget;
                for (var index = 0; index < overlays.Length; index++)
                {
                    if (overlays[index] == null) continue;
                    overlays[index].renderMode = RenderMode.ScreenSpaceOverlay;
                    overlays[index].worldCamera = overlayCameras[index];
                    overlays[index].planeDistance = overlayPlanes[index];
                    overlays[index].sortingOrder = overlayOrders[index];
                }
                Canvas.ForceUpdateCanvases();
                target.Release();
                Destroy(target);
                if (frame != null) Destroy(frame);
            }
        }

        private static bool IsPng(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                var bytes = File.ReadAllBytes(path);
                var end = bytes.Length - 12;
                return bytes.Length > 45 && bytes[0] == 137 && bytes[1] == 80 && bytes[2] == 78 && bytes[3] == 71 &&
                    bytes[end + 4] == 73 && bytes[end + 5] == 69 && bytes[end + 6] == 78 && bytes[end + 7] == 68;
            }
            catch (IOException) { return false; }
        }

        private IEnumerator Guard(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0 && !finished)
            {
                object next = null;
                Exception error = null;
                var advanced = false;
                try
                {
                    advanced = stack.Peek().MoveNext();
                    if (advanced) next = stack.Peek().Current;
                }
                catch (Exception ex) { error = ex; }
                if (error != null) { Check(false, "exception", error.ToString()); yield break; }
                if (!advanced) { stack.Pop(); continue; }
                if (next is IEnumerator nested && !(next is CustomYieldInstruction)) stack.Push(nested);
                else yield return next;
            }
        }

        private bool Check(bool ok, string id, string detail = "")
        {
            checks++;
            if (!ok) failures++;
            Record("check=" + id + " ok=" + (ok ? "true" : "false") + " step=" + currentStep + " " + OneLine(detail));
            return ok;
        }

        private void Require(bool ok, string id, string detail = "")
        {
            if (!Check(ok, id, detail)) throw new InvalidOperationException("Required visual review check failed: " + id);
        }

        private void Record(string message)
        {
            var line = "AQUA_VISUAL_REVIEW " + message;
            records.Add(line);
            Debug.Log(line);
        }

        private void Finish()
        {
            if (finished) return;
            try
            {
                foreach (var item in protectedSaves)
                {
                    var current = File.Exists(item.Key) ? File.ReadAllBytes(item.Key) : null;
                    Check(item.Value == null ? current == null : current != null && item.Value.SequenceEqual(current), "normal_save_unchanged", item.Key);
                }
                if (string.IsNullOrEmpty(evidenceDirectory)) Check(false, "evidence_directory_unavailable");
                else File.WriteAllLines(Path.Combine(evidenceDirectory, "VisualReview.log"), records, Encoding.UTF8);
            }
            catch (Exception ex) { Check(false, "report_or_save_guard_error", ex.ToString()); }
            var result = ResultLine();
            try
            {
                if (!string.IsNullOrEmpty(evidenceDirectory)) File.AppendAllText(Path.Combine(evidenceDirectory, "VisualReview.log"), result + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex) { failures++; result = ResultLine() + " report_error=" + OneLine(ex.Message); }
            finished = true;
            Cleanup();
            Debug.Log(result);
            Application.Quit(failures == 0 ? 0 : 1);
        }

        private string ResultLine() => "AQUA_VISUAL_REVIEW result=" + (failures == 0 ? "PASS" : "FAIL") +
            " mode=automated human_review=false art_acceptance=false checks=" + checks + " failures=" + failures +
            " screenshots=" + captures + " elapsed=" + (Time.realtimeSinceStartup - startedAt).ToString("0.0") + " exit_code=" + (failures == 0 ? 0 : 1);

        private void Cleanup()
        {
            Application.logMessageReceived -= OnLog;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (controller?.Weapons != null) controller.Weapons.ShotTraced -= OnShot;
            foreach (var enemy in suspendedEnemies)
                if (enemy != null) enemy.enabled = true;
            suspendedEnemies.Clear();
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
        }

        private void OnDestroy()
        {
            Cleanup();
            if (instance == this) instance = null;
        }

        private static string Argument(string[] args, string key)
        {
            var indices = Enumerable.Range(0, args.Length).Where(i => args[i] == key).ToArray();
            if (indices.Length != 1 || indices[0] + 1 >= args.Length || args[indices[0] + 1].StartsWith("-", StringComparison.Ordinal)) return null;
            return args[indices[0] + 1];
        }

        private static bool IsAbsolute(string path) => Path.IsPathRooted(path) && !string.IsNullOrEmpty(Path.GetDirectoryName(path)) &&
            (Path.DirectorySeparatorChar != '\\' || path.StartsWith(@"\\", StringComparison.Ordinal) ||
                (path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/')));
        private static string OneLine(string value) => (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
    }
}
