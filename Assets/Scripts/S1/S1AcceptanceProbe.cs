using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Aqua.Core;
using Aqua.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Aqua.S1
{
    /// <summary>
    /// Opt-in built-player QA. All gameplay changes go through queued keyboard/mouse input.
    /// Observation is read-only. No resource grants, teleports, business-action calls, scene
    /// shortcuts, test time setters or fabricated success flags are used by the route.
    /// </summary>
    public sealed class S1AcceptanceProbe : MonoBehaviour
    {
        [Serializable] private sealed class EventRecord
        {
            public string utc, phase, kind, id, detail, scene, inventory, storage, runId, commit, buildSha, configSha;
            public int scenario, failures, salvageCount, deathCount, sequence, frameCount;
            public float realSeconds, timeScale, hp, hunger, thirst;
            public double gameSeconds;
            public Vector3 position;
            public bool ok, focused;
        }

        [Serializable] private sealed class RunSummary
        {
            public string phase, mode = "automated_player_input", commit, buildSha256, configBuildId, savePath, runId, configSha, runtimeConfigSha;
            public int scenario, checks, failures, screenshots, salvageCount, returnCount, deathCount;
            public float realSeconds, acceleration, hp, hunger, thirst;
            public double gameSeconds, firstPollutedWaterTime = -1, firstCleanWaterTime, firstInjuryTime, firstDeathTime;
            public int sequenceFrames;
            public bool pathComplete, reloaded, closedThroughMenu, humanCompletionRateMeasured;
        }

        private static readonly int[][] Orders =
        {
            new[] {1, 2, 3}, new[] {2, 1, 3}, new[] {3, 1, 2}, new[] {1, 3, 2}, new[] {2, 3, 1},
            new[] {3, 2, 1}, new[] {1, 2, 3}, new[] {2, 1, 3}, new[] {3, 1, 2}, new[] {1, 3, 2}
        };
        private static S1AcceptanceProbe instance;
        private Keyboard keyboard;
        private Mouse mouse;
        private readonly List<InputDevice> isolatedDevices = new List<InputDevice>();
        private S1GameManager manager;
        private S1SaveService saves;
        private StreamWriter events;
        private readonly RunSummary summary = new RunSummary();
        private readonly List<string> frameSequencePaths = new List<string>();
        private readonly List<string> startupEvents = new List<string>();
        private string directory, normalPath, currentStep = "startup", lastKeys = "";
        private byte[] normalBefore;
        private float started, acceleration = 8f, deadline, nextHeartbeat;
        private double nextFrameGameTime;
        private int eventSequence;
        private bool sawBoot, sawTitle, finished, quittingViaMenu, initialized;
        private Vector2 pointer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (instance != null || !Environment.GetCommandLineArgs().Contains("-aquaAcceptanceS1")) return;
            new GameObject("S1_Acceptance_RealInput_AUTOMATED").AddComponent<S1AcceptanceProbe>();
        }

        private void Awake()
        {
            instance = this;
            // Metadata exists before Boot's scene callback, including on early failures.
            summary.phase = Argument("-aquaAcceptancePhase") ?? "new";
            summary.scenario = int.TryParse(Argument("-aquaAcceptanceScenario"), out var scenario) ? scenario : 1;
            summary.commit = Argument("-aquaAcceptanceCommit");
            summary.buildSha256 = Argument("-aquaAcceptanceBuildSha");
            summary.configSha = Argument("-aquaAcceptanceConfigSha");
            summary.runId = Argument("-aquaAcceptanceRunId");
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
            started = Time.realtimeSinceStartup;
            deadline = started + 60f;
            SceneManager.sceneLoaded += SceneLoaded;
            Application.logMessageReceived += LogReceived;
        }

        private IEnumerator Start()
        {
            yield return Guard(Run());
            if (!quittingViaMenu) Finish(false);
        }

        private void Update()
        {
            if (finished) return;
            if (Time.realtimeSinceStartup > deadline)
            {
                Check(false, "run_timeout", currentStep);
                Finish(false);
            }
            if (manager != null && manager.GameSeconds >= nextHeartbeat)
            {
                nextHeartbeat = (float)manager.GameSeconds + 60f;
                Record("heartbeat", currentStep, true);
            }
            if (manager != null && !manager.IsPaused && manager.GameSeconds >= nextFrameGameTime)
            {
                nextFrameGameTime = manager.GameSeconds + 30d;
                var name = summary.phase + "_frame_" + frameSequencePaths.Count.ToString("D4") + "_g" + ((int)manager.GameSeconds).ToString("D5") + ".png";
                var path = Path.Combine(directory, name);
                ScreenCapture.CaptureScreenshot(path);
                frameSequencePaths.Add(path);
                Record("frame_sequence", name, true, "interval_game_seconds=30;not_full_frame_rate_video");
            }
        }

        private IEnumerator Run()
        {
            var args = Environment.GetCommandLineArgs();
            summary.phase = Argument("-aquaAcceptancePhase") ?? "new";
            summary.scenario = int.TryParse(Argument("-aquaAcceptanceScenario"), out var n) ? n : 1;
            summary.commit = Argument("-aquaAcceptanceCommit");
            summary.buildSha256 = Argument("-aquaAcceptanceBuildSha");
            if (float.TryParse(Argument("-aquaAcceptanceScale"), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)) acceleration = scale;
            Require(acceleration >= 1f && acceleration <= 8f && summary.scenario >= 1 && summary.scenario <= 10, "arguments_range");
            Require(summary.phase == "new" || summary.phase == "reload", "phase_argument");
            Require(args.Contains("-aquaStageS1") && !args.Contains("-aquaSmokeS1") && !args.Contains("-aquaSmokeS2"), "stage_isolation");
            directory = Path.GetFullPath(Argument("-aquaEvidenceDir") ?? throw new ArgumentException("Missing evidence dir"));
            summary.savePath = Path.GetFullPath(Argument("-aquaSavePath") ?? throw new ArgumentException("Missing save path"));
            Directory.CreateDirectory(directory);
            var eventPath = Path.Combine(directory, summary.phase + "_events.jsonl");
            Require(!File.Exists(eventPath), "fresh_evidence_path");
            events = new StreamWriter(eventPath, false, new UTF8Encoding(false)) { AutoFlush = true };
            foreach (var line in startupEvents) events.WriteLine(line);
            startupEvents.Clear();
            Require(!string.IsNullOrEmpty(summary.runId) && !string.IsNullOrEmpty(summary.commit) &&
                    !string.IsNullOrEmpty(summary.buildSha256) && !string.IsNullOrEmpty(summary.configSha), "trace_metadata");
            normalPath = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "s1_slot0.json"));
            Require(!string.Equals(normalPath, summary.savePath, StringComparison.OrdinalIgnoreCase), "isolated_save");
            normalBefore = File.Exists(normalPath) ? File.ReadAllBytes(normalPath) : null;
            Require(summary.phase == "reload" ? File.Exists(summary.savePath) : !File.Exists(summary.savePath), "save_precondition");
            saves = new S1SaveService();
            Require(string.Equals(Path.GetFullPath(saves.DefaultPath), summary.savePath, StringComparison.OrdinalIgnoreCase), "save_route");
            initialized = true;
            // Keep this opt-in input test independent of the desktop's parked cursor.
            // Value actions arbitrate multiple pointer positions by magnitude, not recency.
            // Only this Player's Input System devices are isolated; focus and gameplay guards remain active.
            foreach (var device in InputSystem.devices.ToArray())
            {
                if (!device.enabled || !(device is Mouse || device is Keyboard || device is Gamepad)) continue;
                isolatedDevices.Add(device);
                InputSystem.DisableDevice(device);
                Record("input_setup", "isolate_device", true, device.deviceId + ":" + device.layout);
            }
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            pointer = new Vector2(Screen.width * .5f, Screen.height * .5f);
            Record("manifest", "route", true, "order=" + string.Join(",", Orders[summary.scenario - 1]) +
                ";enemy=" + (summary.scenario % 2 == 0 ? "retreat_then_fight" : "fight") + ";no_business_calls=true;human=false;scale=" + acceleration);
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title,
                "boot_title", 25f);
            Require(sawBoot && sawTitle, "boot_first_sequence");
            yield return Until(() => Application.isFocused, "interactive_window_focused", 20f);
            yield return Capture("01_title");
            if (summary.phase == "reload") yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            yield return Until(() => SceneManager.GetActiveScene().name == "S1Gameplay" &&
                FindFirstObjectByType<S1GameManager>()?.Vitals != null && S0WorldState.Current == GameStateId.Gameplay,
                "title_input_enters_game", 25f);
            manager = FindFirstObjectByType<S1GameManager>();
            summary.configBuildId = S1ConfigRuntime.Current.buildId;
            var runtimeConfigJson = JsonUtility.ToJson(S1ConfigRuntime.Current, true);
            using (var hash = SHA256.Create())
                summary.runtimeConfigSha = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(runtimeConfigJson))).Replace("-", "").ToLowerInvariant();
            File.WriteAllText(Path.Combine(directory, summary.phase + "_runtime_config.json"), runtimeConfigJson, new UTF8Encoding(false));
            manager.SalvageService.Completed += SalvageCompleted;
            manager.ProductionService.Completed += ProductionCompleted;
            if (manager.ProductionService is S1ProductionRuntime concreteProduction) concreteProduction.Processed += ProductionProcessed;
            summary.acceleration = acceleration;
            // Explicit whole-game speed setting, never setting the game clock or skipping simulation.
            Time.timeScale = acceleration;
            deadline = Time.realtimeSinceStartup + (S1ConfigRuntime.Current.gameDaySeconds + 800f) / acceleration + 120f;
            nextHeartbeat = (float)manager.GameSeconds + 60f;
            nextFrameGameTime = manager.GameSeconds;
            if (summary.phase == "reload") yield return ReloadCheck();
            else yield return NewGameRoute();
            if (summary.failures != 0) yield break;
            yield return ExitThroughMenu();
        }

        private IEnumerator NewGameRoute()
        {
            Require(manager.SalvageCount == 0 && manager.GameSeconds < 10d && manager.Inventory.Count("hook") == 1 &&
                    !manager.HasFacility("purifier_basic"), "fresh_new_game");
            yield return Capture("02_new_game");
            foreach (var id in Orders[summary.scenario - 1]) yield return Salvage(id);
            Require(manager.Inventory.Count("polluted_water") > 0, "out_of_order_water_guarantee");
            yield return ReturnHome();
            yield return Build("purifier_basic");
            yield return PurifyAndDrink();
            var foodBefore = manager.Inventory.Count("canned_food");
            Require(foodBefore > 0, "food_source");
            yield return Tap(Key.F);
            Require(manager.Inventory.Count("canned_food") == foodBefore - 1, "food_consumed_by_input");
            yield return Capture("03_water_food");

            yield return Salvage(4);
            yield return ReturnHome();
            yield return Build("workbench_basic");
            yield return WalkTo(FacilityPoint("workbench_basic"), "approach_workbench");
            yield return Tap(Key.E);
            yield return Until(() => manager.Inventory.Count("basic_tool") == 1, "tool_production", 20f);
            yield return Capture("04_tool");

            // The encounter is triggered by actual departure with the crafted tool.
            yield return WalkTo(new Vector3(3f, .15f, 2f), "leave_for_encounter");
            yield return Until(() => manager.EnemyEncountered && FindEnemy() != null, "encounter_trigger", 15f);
            yield return Capture("05_encounter");
            if (summary.scenario % 2 == 0)
            {
                var before = manager.Player.Position;
                yield return WalkTo(manager.PlayerBirthPosition, "retreat_to_raft");
                Require(Vector3.Distance(before, manager.Player.Position) > 3f && manager.IsAtBase, "actual_retreat");
            }
            if (FindEnemy() != null) yield return Fight();
            Require(manager.EnemyResolved, "encounter_resolved");
            Require(manager.DeathCount == 0, "no_unplanned_death_on_route");
            yield return ReturnHome();

            // Known renewable low-volume sources keep the entire batch within capacity.
            while (manager.Inventory.Count("plastic") < 4) yield return Salvage(2);
            while (manager.Inventory.Count("wood") < 6) yield return Salvage(5);
            yield return ReturnHome();
            yield return Build("storage_basic");
            yield return StorageRoundTrip();
            yield return Capture("06_storage");

            // Renew the water source after initial guarantee was already consumed.
            yield return Salvage(1);
            Require(manager.Inventory.Count("polluted_water") > 0, "renewable_water_observed");
            yield return ReturnHome();
            yield return PurifyAndDrink();
            yield return WalkTo(manager.PlayerBirthPosition, "night_shelter");
            yield return Until(() => manager.IsNight, "natural_night_start", S1ConfigRuntime.Current.daySeconds / acceleration + 60f);
            yield return Capture("07_night");
            yield return Until(() => manager.FirstNightSurvived, "natural_first_night_survived",
                S1ConfigRuntime.Current.gameDaySeconds / acceleration + 60f);
            Require(manager.Vitals.hp > 0f && manager.DeathCount == 0 && manager.GameSeconds >= S1ConfigRuntime.Current.gameDaySeconds,
                "first_night_alive_with_simulated_time");
            yield return Capture("08_first_night_complete");
            summary.pathComplete = true;
            Record("milestone", "full_input_path_complete", true);
        }

        private IEnumerator Salvage(int number)
        {
            var id = "S1_Salvage_" + number.ToString("00");
            var target = FindObjectsByType<S1SalvageTarget>(FindObjectsSortMode.None).FirstOrDefault(x => x.TargetId == id);
            Require(target != null, "target_exists", id);
            // The renewable starter crate is a large atomic batch. Create room using
            // visible storage/discard controls before returning to it later in the route.
            if (number == 1 && manager.HasFacility("storage_basic")) yield return MakeRoomForRenewableCrate();
            // Approach from south: no teleport, and the aimed sphere is separated from adjacent nodes.
            var approach = target.transform.position + Vector3.back * 2.2f;
            approach.y = manager.Player.Position.y;
            yield return WalkTo(approach, "walk_to_" + id);
            yield return Until(() => target.IsAvailable, "target_refresh_" + id, 20f);
            // Follow-camera projection must settle after ordinary movement before aiming.
            yield return new WaitForSecondsRealtime(.5f);
            Aim(target.transform.position);
            yield return null;
            yield return null;
            var before = manager.SalvageCount;
            yield return ClickWorld(target.transform.position);
            Require(manager.ChannelTargetId == id || manager.SalvageCount == before + 1, "aim_selects_requested_target", id + ";actual=" + manager.ChannelTargetId);
            yield return Until(() => manager.SalvageChannelRemaining < 0f, "salvage_channel_" + id, 15f);
            Require(manager.SalvageCount == before + 1, "salvage_completed_" + id, manager.Status);
            Record("milestone", "salvage", true, id);
        }

        private IEnumerator ReturnHome()
        {
            yield return WalkTo(manager.PlayerBirthPosition, "return_home");
            // E is the normal return/interaction entry; completion is checked from runtime state.
            yield return Tap(Key.E);
            Require(manager.IsAtBase, "returned_to_base");
            Record("milestone", "returned", true);
        }

        private IEnumerator Build(string id)
        {
            yield return WalkTo(manager.PlayerBirthPosition, "build_at_base");
            if (manager.ProductionRemaining >= 0f)
                yield return Until(() => manager.ProductionRemaining < 0f, "previous_production_settles", 40f);
            yield return Tap(Key.B);
            yield return Until(() => manager.HasFacility(id), "build_" + id, 20f);
            Require(manager.ProductionRemaining < 0f, "build_transaction_finished", id);
        }

        private IEnumerator PurifyAndDrink()
        {
            yield return WalkTo(FacilityPoint("purifier_basic"), "approach_purifier");
            // Return interaction may already have started the same normal production.
            if (manager.Inventory.Count("clean_water") == 0)
            {
                if (manager.ProductionId != "clean_water_batch") yield return Tap(Key.E);
                yield return Until(() => manager.Inventory.Count("clean_water") > 0, "purification_output", 40f);
            }
            var water = manager.Inventory.Count("clean_water");
            yield return Tap(Key.G);
            Require(manager.Inventory.Count("clean_water") == water - 1, "drink_by_input");
        }

        private IEnumerator Fight()
        {
            currentStep = "fight";
            var fightDeadline = Time.realtimeSinceStartup + 25f;
            while (FindEnemy() != null && Time.realtimeSinceStartup < fightDeadline && manager.DeathCount == 0)
            {
                var enemy = FindEnemy();
                var distance = FlatDistance(manager.Player.Position, enemy.transform.position);
                if (distance > 2.1f)
                {
                    var direction = enemy.transform.position - manager.Player.Position;
                    KeysForDirection(direction, .25f);
                    Aim(enemy.transform.position);
                    yield return null;
                }
                else
                {
                    SetKeys();
                    Aim(enemy.transform.position);
                    Record("input", "combat_click", true, "enemy=" + enemy.Health.ToString("F1"));
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer }.WithButton(MouseButton.Left));
                    yield return null;
                    yield return null;
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
                    yield return null;
                }
            }
            SetKeys();
            Require(FindEnemy() == null && manager.EnemyResolved, "actual_combat_resolved");
            Record("milestone", "combat", true);
        }

        private IEnumerator StorageRoundTrip()
        {
            yield return WalkTo(manager.PlayerBirthPosition, "storage_range");
            var id = manager.Inventory.ToEntries().FirstOrDefault(x => x.itemId == "metal" && x.quantity > 0)?.itemId;
            Require(id != null, "storage_test_material");
            var inventoryBefore = manager.Inventory.Count(id);
            var storageBefore = StorageCount(id);
            if (!manager.InventoryPanelOpen) yield return Tap(Key.Tab);
            yield return ClickItem(id, "deposit");
            Require(manager.Inventory.Count(id) == inventoryBefore - 1 && StorageCount(id) == storageBefore + 1, "storage_deposit_conservation");
            yield return ClickItem(id, "withdraw");
            Require(manager.Inventory.Count(id) == inventoryBefore && StorageCount(id) == storageBefore, "storage_withdraw_conservation");
            // Leave real material in storage so the second process must restore it.
            yield return ClickItem(id, "deposit");
            Require(StorageCount(id) == storageBefore + 1, "storage_persistence_seed_by_input");
            yield return Tap(Key.Tab);
            Require(!manager.InventoryPanelOpen, "inventory_panel_closed");
        }

        private IEnumerator MakeRoomForRenewableCrate()
        {
            var config = S1ConfigRuntime.Current;
            var required = new[] { new S1Amount { itemId = "wood", quantity = 8 }, new S1Amount { itemId = "metal", quantity = 2 },
                new S1Amount { itemId = "plastic", quantity = 2 }, new S1Amount { itemId = "polluted_water", quantity = 1 } }
                .Sum(x => config.items.First(item => item.id == x.itemId).weight * x.quantity);
            if (manager.Inventory.CurrentWeight + required <= manager.Inventory.Capacity) yield break;
            if (!manager.InventoryPanelOpen) yield return Tap(Key.Tab);
            foreach (var id in new[] { "metal", "wood", "plastic", "enemy_scrap", "fiber", "medkit_basic" })
            {
                while (manager.Inventory.Count(id) > 0 && manager.Inventory.CurrentWeight + required > manager.Inventory.Capacity)
                {
                    var before = manager.Inventory.Count(id);
                    var action = manager.IsNearFacility("storage_basic") ? "deposit" : "discard";
                    yield return ClickItem(id, action);
                    Require(manager.Inventory.Count(id) == before - 1, "capacity_preparation_by_input", id + ":" + action);
                }
            }
            yield return Tap(Key.Tab);
            Require(manager.Inventory.CurrentWeight + required <= manager.Inventory.Capacity, "renewable_batch_capacity");
        }

        private IEnumerator ClickItem(string id, string action)
        {
            var hud = FindFirstObjectByType<S1HudController>();
            Require(hud != null && manager.InventoryPanelOpen, "item_panel_open");
            var rect = hud.ItemButtonRect(id, action);
            Require(rect.width > 0f && rect.height > 0f, "item_button_rect", id + ":" + action);
            pointer = new Vector2(rect.center.x, Screen.height - rect.center.y);
            Record("input", "item_click", true, id + ":" + action + ";screen=" + pointer);
            yield return ClickPointer();
        }

        private IEnumerator ReloadCheck()
        {
            var disk = saves.Load(); // Read only: the Title already performed production load.
            Require(disk.Succeeded && disk.Data != null, "read_saved_checkpoint", disk.Message);
            var expected = disk.Data;
            Require(manager.FirstNightSurvived && manager.HasFacility("purifier_basic") && manager.HasFacility("workbench_basic") &&
                    manager.HasFacility("storage_basic") && manager.Inventory.Count("basic_tool") == 1, "reopen_progress");
            Require(InventorySignature(manager.Inventory.ToEntries()) == InventorySignature(expected.inventory), "reopen_inventory");
            Require(InventorySignature(manager.StorageEntries) == InventorySignature(expected.storage), "reopen_storage");
            Require(FlatDistance(manager.Player.Position, expected.position) < .05f, "reopen_position");
            Require(manager.GameSeconds >= expected.gameSeconds && manager.GameSeconds - expected.gameSeconds < 8d, "reopen_time");
            Require(Mathf.Abs(manager.Vitals.hp - expected.vitals.hp) < .1f && Mathf.Abs(manager.Vitals.hunger - expected.vitals.hunger) < 1f &&
                    Mathf.Abs(manager.Vitals.thirst - expected.vitals.thirst) < 1f, "reopen_vitals");
            Require(!manager.IsDead, "reopen_alive");
            summary.pathComplete = true;
            summary.reloaded = true;
            yield return Capture("09_reopened_second_process");
            Record("milestone", "second_process_restored", true);
            var restoredPosition = manager.Player.Position;
            yield return WalkTo(restoredPosition + Vector3.back * 1.5f, "reopen_movement_input");
            Require(FlatDistance(manager.Player.Position, restoredPosition) > .5f, "reopen_world_input_active");
            yield return WalkTo(restoredPosition, "reopen_return_to_saved_position");
        }

        private IEnumerator ExitThroughMenu()
        {
            yield return Tap(Key.Escape);
            Require(manager.IsPaused && Time.timeScale == 0f, "pause_input");
            var saved = saves.Load();
            Require(saved.Succeeded && saved.Data != null, "pause_saved_to_disk", saved.Message);
            File.Copy(summary.savePath, Path.Combine(directory, summary.phase + "_checkpoint.json"), false);
            for (var i = 0; i < 4; i++) yield return Tap(Key.DownArrow);
            quittingViaMenu = true;
            Record("input", "save_and_quit_menu", true);
            yield return Tap(Key.Enter);
            yield return new WaitForSecondsRealtime(10f);
            Require(false, "quit_menu_timeout");
        }

        private IEnumerator WalkTo(Vector3 target, string step)
        {
            // Observe the built facility layout and take the clear southern approach.
            // This avoids asking the motor to walk through the purifier/workbench cubes.
            var start = manager.Player.Position;
            if (manager.HasFacility("purifier_basic") && FlatDistance(start, target) > 3f && (start.x < 0f || target.x < 0f))
            {
                var corridor = S1ConfigRuntime.Current.facilities.Min(x => x.localAnchor.z) - 1.8f;
                yield return WalkSegment(new Vector3(start.x, start.y, corridor), step + "_south");
                yield return WalkSegment(new Vector3(target.x, start.y, corridor), step + "_across");
            }
            yield return WalkSegment(target, step);
        }

        private IEnumerator WalkSegment(Vector3 target, string step)
        {
            currentStep = step;
            Record("navigation", step, true, target.ToString("F2"));
            var stop = Time.realtimeSinceStartup + 20f;
            var previous = manager.Player.Position;
            var noProgress = 0f;
            while (FlatDistance(manager.Player.Position, target) > .65f && Time.realtimeSinceStartup < stop)
            {
                var direction = target - manager.Player.Position;
                KeysForDirection(direction, .38f);
                Aim(target);
                yield return null;
                noProgress = FlatDistance(previous, manager.Player.Position) < .005f ? noProgress + Time.unscaledDeltaTime : 0f;
                previous = manager.Player.Position;
                if (noProgress > 3f) break;
            }
            SetKeys();
            yield return null;
            yield return null;
            Require(FlatDistance(manager.Player.Position, target) <= 1.1f, step, "target=" + target + ";status=" + manager.Status);
        }

        private void KeysForDirection(Vector3 direction, float deadzone)
        {
            var keys = new List<Key>();
            if (Mathf.Abs(direction.x) > deadzone) keys.Add(direction.x > 0f ? Key.D : Key.A);
            if (Mathf.Abs(direction.z) > deadzone) keys.Add(direction.z > 0f ? Key.W : Key.S);
            SetKeys(keys.ToArray());
        }

        private void SetKeys(params Key[] keys)
        {
            var signature = string.Join(",", keys);
            if (signature == lastKeys) return;
            lastKeys = signature;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            Record("input", "keys", true, signature.Length == 0 ? "release" : signature);
        }

        private IEnumerator Tap(Key key)
        {
            SetKeys(key);
            yield return null;
            yield return null;
            SetKeys();
            yield return null;
            yield return null;
        }

        private void Aim(Vector3 world)
        {
            var screen = Camera.main.WorldToScreenPoint(world);
            pointer = new Vector2(screen.x, screen.y);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
        }

        private IEnumerator ClickWorld(Vector3 position)
        {
            Aim(position);
            Record("input", "aim_click", true, "world=" + position.ToString("F2") + ";screen=" + pointer);
            yield return null;
            Record("diagnostic", "aim_observation", true, "requested=" + pointer + ";read=" + S0InputService.Instance.Aim.ScreenPosition +
                ";facing=" + manager.Player.Facing + ";camera=" + Camera.main.transform.position + ";mice=" +
                string.Join("|", InputSystem.devices.OfType<Mouse>().Select(x => x.deviceId + ":" + x.position.ReadValue())));
            yield return ClickPointer();
        }

        private IEnumerator ClickPointer()
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer }.WithButton(MouseButton.Left));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
            yield return null;
            yield return null;
        }

        private IEnumerator Until(Func<bool> condition, string step, float timeout)
        {
            currentStep = step;
            var until = Time.realtimeSinceStartup + timeout;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
            Require(condition(), step, manager != null ? manager.Status : SceneManager.GetActiveScene().name);
        }

        private IEnumerator Capture(string name)
        {
            var path = Path.Combine(directory, summary.phase + "_" + name + ".png");
            ScreenCapture.CaptureScreenshot(path);
            var until = Time.realtimeSinceStartup + 10f;
            while ((!File.Exists(path) || new FileInfo(path).Length < 100) && Time.realtimeSinceStartup < until) yield return null;
            Require(File.Exists(path) && new FileInfo(path).Length > 100, "screenshot", name);
            summary.screenshots++;
        }

        private Vector3 FacilityPoint(string id)
        {
            var facility = FindObjectsByType<S1Facility>(FindObjectsSortMode.None).First(x => x.FacilityId == id);
            // Keep outside the collider while remaining inside the 2m interaction radius.
            var point = facility.transform.position + Vector3.back * 1.15f;
            point.y = manager.Player.Position.y;
            return point;
        }
        private S1Enemy FindEnemy() => FindObjectsByType<S1Enemy>(FindObjectsSortMode.None).FirstOrDefault(x => !x.IsDead);
        private int StorageCount(string id) => manager.StorageEntries.Where(x => x.itemId == id).Sum(x => x.quantity);
        private static float FlatDistance(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
        private static string InventorySignature(IEnumerable<S1InventoryEntry> entries) => string.Join("|", entries.OrderBy(x => x.itemId).Select(x => x.itemId + ":" + x.quantity));

        private void Require(bool ok, string id, string detail = "")
        {
            if (!Check(ok, id, detail)) throw new InvalidOperationException("Acceptance check failed: " + id + " " + detail);
        }
        private bool Check(bool ok, string id, string detail = "")
        {
            summary.checks++;
            if (!ok) summary.failures++;
            Record("check", id, ok, detail);
            return ok;
        }
        private void Record(string kind, string id, bool ok, string detail = "")
        {
            var e = new EventRecord
            {
                utc = DateTime.UtcNow.ToString("O"), phase = summary.phase, scenario = summary.scenario,
                runId = summary.runId, sequence = ++eventSequence, frameCount = Time.frameCount,
                commit = summary.commit, buildSha = summary.buildSha256, configSha = summary.configSha, focused = Application.isFocused,
                kind = kind, id = id, ok = ok, detail = detail, failures = summary.failures,
                scene = SceneManager.GetActiveScene().name, realSeconds = Time.realtimeSinceStartup - started,
                timeScale = Time.timeScale, gameSeconds = manager != null ? manager.GameSeconds : 0d,
                inventory = manager?.Inventory != null ? InventorySignature(manager.Inventory.ToEntries()) : "",
                storage = manager != null ? InventorySignature(manager.StorageEntries) : "",
                salvageCount = manager != null ? manager.SalvageCount : 0, deathCount = manager != null ? manager.DeathCount : 0,
                position = manager?.Player != null ? manager.Player.Position : Vector3.zero,
                hp = manager?.Vitals?.hp ?? 0f, hunger = manager?.Vitals?.hunger ?? 0f, thirst = manager?.Vitals?.thirst ?? 0f
            };
            var json = JsonUtility.ToJson(e);
            if (events != null) events.WriteLine(json); else startupEvents.Add(json);
            if (kind != "input" && kind != "navigation") Debug.Log("S1_ACCEPTANCE " + kind + " " + id + " ok=" + ok + " " + detail);
        }

        private IEnumerator Guard(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0 && !finished)
            {
                object value = null;
                bool moved = false;
                Exception error = null;
                try { moved = stack.Peek().MoveNext(); if (moved) value = stack.Peek().Current; }
                catch (Exception ex) { error = ex; }
                if (error != null) { Check(false, "probe_exception", error.ToString()); yield break; }
                if (!moved) { stack.Pop(); continue; }
                if (value is IEnumerator nested && !(value is CustomYieldInstruction)) stack.Push(nested);
                else yield return value;
            }
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "Boot") sawBoot = true;
            if (scene.name == "Title" && sawBoot) sawTitle = true;
            Record("scene", scene.name, true);
        }
        private void SalvageCompleted(S1SalvageResult result)
        {
            if (summary.firstPollutedWaterTime < 0 && result.Succeeded && result.Granted.Any(x => x.itemId == "polluted_water" && x.quantity > 0))
                summary.firstPollutedWaterTime = result.GameSeconds;
            Record("gameplay_event", "salvage_completed", result.Succeeded,
                "target=" + result.TargetId + ";code=" + result.Code + ";granted=" + InventorySignature(result.Granted));
        }
        private void ProductionProcessed(S1ProductionResult result) => Record("gameplay_event", "production_processed", result.Succeeded,
            "recipe=" + result.RecipeId + ";facility=" + result.FacilityId + ";code=" + result.Code + ";pending=" + InventorySignature(result.Produced));
        private void ProductionCompleted(S1ProductionResult result) => Record("gameplay_event", "production_collected", result.Succeeded,
            "recipe=" + result.RecipeId + ";facility=" + result.FacilityId + ";code=" + result.Code + ";granted=" + InventorySignature(result.Produced));
        private void OnApplicationFocus(bool focused) { if (initialized && !finished) Record("focus", "application_focus", true, focused.ToString()); }
        private void LogReceived(string condition, string trace, LogType type)
        {
            if (finished || condition.StartsWith("S1_ACCEPTANCE", StringComparison.Ordinal) ||
                (type != LogType.Error && type != LogType.Exception && type != LogType.Assert)) return;
            Check(false, "unity_log", type + ":" + condition + ";" + trace);
        }

        private void OnApplicationQuit()
        {
            summary.closedThroughMenu = quittingViaMenu;
            Finish(true);
        }
        private void Finish(bool alreadyQuitting)
        {
            if (finished) return;
            if (initialized)
            {
                var after = File.Exists(normalPath) ? File.ReadAllBytes(normalPath) : null;
                Check(normalBefore == null ? after == null : after != null && normalBefore.SequenceEqual(after), "normal_user_slot_unchanged");
            }
            if (!alreadyQuitting) summary.closedThroughMenu = false;
            foreach (var frame in frameSequencePaths)
                Check(File.Exists(frame) && new FileInfo(frame).Length > 100, "frame_sequence_written", Path.GetFileName(frame));
            summary.sequenceFrames = frameSequencePaths.Count;
            summary.screenshots += summary.sequenceFrames;
            summary.realSeconds = Time.realtimeSinceStartup - started;
            if (manager != null)
            {
                summary.gameSeconds = manager.GameSeconds; summary.salvageCount = manager.SalvageCount;
                summary.returnCount = manager.ReturnCount; summary.deathCount = manager.DeathCount;
                summary.hp = manager.Vitals.hp; summary.hunger = manager.Vitals.hunger; summary.thirst = manager.Vitals.thirst;
                summary.firstCleanWaterTime = manager.FirstCleanWaterTime; summary.firstInjuryTime = manager.FirstInjuryTime;
                summary.firstDeathTime = manager.FirstDeathTime;
            }
            Record("result", "finished", summary.failures == 0 && summary.pathComplete && summary.closedThroughMenu);
            try
            {
                if (!string.IsNullOrEmpty(directory)) File.WriteAllText(Path.Combine(directory, summary.phase + "_summary.json"), JsonUtility.ToJson(summary, true), new UTF8Encoding(false));
            }
            catch (Exception ex) { summary.failures++; Debug.LogError("S1_ACCEPTANCE report_write " + ex.Message); }
            finished = true;
            events?.Dispose();
            events = null;
            Application.logMessageReceived -= LogReceived;
            SceneManager.sceneLoaded -= SceneLoaded;
            if (manager != null)
            {
                manager.SalvageService.Completed -= SalvageCompleted;
                manager.ProductionService.Completed -= ProductionCompleted;
                if (manager.ProductionService is S1ProductionRuntime concreteProduction) concreteProduction.Processed -= ProductionProcessed;
            }
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            foreach (var device in isolatedDevices)
                if (device.added) InputSystem.EnableDevice(device);
            isolatedDevices.Clear();
            if (!alreadyQuitting) Application.Quit(1);
        }

        private static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var indices = Enumerable.Range(0, args.Length).Where(i => args[i] == name).ToArray();
            if (indices.Length != 1 || indices[0] + 1 >= args.Length || args[indices[0] + 1].StartsWith("-", StringComparison.Ordinal)) return null;
            return args[indices[0] + 1];
        }
    }
}
