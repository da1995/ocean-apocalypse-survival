using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Aqua.S3
{
    /// <summary>Opt-in evidence only. Normal resource/input route is separate from API-driven integration checks.
    /// Never grants items, teleports the player, jumps game time, changes timeScale, or writes the normal save slot.
    /// It is automated evidence, NOT human/gamepad acceptance or a target-PC benchmark.</summary>
    public sealed class S3CloseoutProbe : MonoBehaviour
    {
        [Serializable] public sealed class Milestone
        {
            public string name, detail;
            public bool passed;
            public float wallSeconds;
            public double gameSeconds;
        }
        [Serializable] public sealed class Report
        {
            public string mode, phase, runId, unity, processor, gpu, graphicsApi, os, savePath, startedUtc;
            public bool humanAcceptance = false, physicalGamepad = false, targetDeviceCertified = false;
            public bool passed, firstAbilityWithin600Seconds, normalSaveUnchanged;
            public int failures, width, height, systemMemoryMB, graphicsMemoryMB, frameCount;
            public int resourceGrants = 0, teleports = 0, gameClockJumps = 0;
            public float timeScale = 1, firstResourcesWallSeconds = -1, firstFunctionalModuleWallSeconds = -1;
            public float expansionWallSeconds = -1, firstAbilityWallSeconds = -1;
            public float measuredWallSeconds, meanFrameMs, p50FrameMs, p95FrameMs, p99FrameMs, maxFrameMs, onePercentLowFps;
            public Vector3 savedHullPosition;
            public float savedHullHealth;
            public int savedModuleCount, savedJobCount;
            public List<Milestone> milestones = new List<Milestone>();
        }
        private static S3CloseoutProbe instance;
        private readonly Report report = new Report();
        private readonly List<float> frameMs = new List<float>();
        private readonly List<InputDevice> isolatedDevices = new List<InputDevice>();
        private Keyboard keyboard;
        private Mouse mouse;
        private S1GameManager manager;
        private S3BuildController controller;
        private Transform raft;
        private string directory, normalPath, step = "startup", lastKeys;
        private byte[] normalBefore;
        private bool finished, prepared, observing;
        private float started, deadline, nextCapture, samplingStart = -1;
        private Vector2 pointer;
        private StreamWriter events;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            var args = Environment.GetCommandLineArgs();
            if (instance != null || (!args.Contains("-aquaS3Closeout") && !args.Contains("-aquaS3Observe"))) return;
            new GameObject("S3_CloseoutProbe_OPT_IN").AddComponent<S3CloseoutProbe>();
        }
        private void Awake()
        {
            instance = this; DontDestroyOnLoad(gameObject); Application.runInBackground = true;
            started = Time.realtimeSinceStartup; deadline = started + 480f;
            Application.logMessageReceived += LogError;
        }
        private IEnumerator Start()
        {
            yield return Guard(Run());
            Finish();
        }
        private IEnumerator Run()
        {
            var args = Environment.GetCommandLineArgs();
            observing = args.Contains("-aquaS3Observe");
            report.mode = observing ? "ai_operator_observation" : "automated_input_then_API_integration";
            report.phase = Argument("-aquaS3Phase") ?? "new";
            report.runId = Guid.NewGuid().ToString("N"); report.startedUtc = DateTime.UtcNow.ToString("O");
            report.unity = Application.unityVersion; report.processor = SystemInfo.processorType;
            report.gpu = SystemInfo.graphicsDeviceName; report.graphicsApi = SystemInfo.graphicsDeviceType.ToString();
            report.os = SystemInfo.operatingSystem; report.systemMemoryMB = SystemInfo.systemMemorySize;
            report.graphicsMemoryMB = SystemInfo.graphicsMemorySize; report.width = Screen.width; report.height = Screen.height;
            directory = Path.GetFullPath(Argument("-aquaEvidenceDir") ?? throw new ArgumentException("Missing evidence dir"));
            report.savePath = Path.GetFullPath(Argument("-aquaSavePath") ?? throw new ArgumentException("Missing isolated save"));
            normalPath = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "s1_slot0.json"));
            Require(!string.Equals(normalPath, report.savePath, StringComparison.OrdinalIgnoreCase), "isolated_save_path");
            Directory.CreateDirectory(directory);
            normalBefore = File.Exists(normalPath) ? File.ReadAllBytes(normalPath) : null;
            events = new StreamWriter(Path.Combine(directory, report.phase + "_events.jsonl"), false);
            prepared = true;
            Require(!args.Contains("-aquaStageS1") && !args.Contains("-aquaAcceptanceS1") && !args.Contains("-aquaSmokeS2"), "no_other_probe_or_stage_override");
            Require(Mathf.Approximately(Time.timeScale, 1f), "real_time_1x");
            Record("scope", true, "resources=input_only;timing=input_route;integration=explicit_public_API;human=false;gamepad=false");
            if (observing)
            {
                var seconds = float.TryParse(Argument("-aquaObserveSeconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? Mathf.Clamp(n, 30, 360) : 120;
                deadline = started + seconds + 30;
                nextCapture = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - started < seconds)
                {
                    Bind();
                    if (manager != null && controller != null && controller.IsInitialized && manager.CanAct && samplingStart < 0)
                        samplingStart = Time.realtimeSinceStartup + 5;
                    if (Time.realtimeSinceStartup >= nextCapture) { yield return Capture("observe_" + Time.frameCount); nextCapture += 30; }
                    yield return null;
                }
                Require(manager != null && controller != null && controller.IsInitialized, "observed_gameplay_initialized");
                yield break;
            }
            Require(report.phase == "reload" ? File.Exists(report.savePath) : !File.Exists(report.savePath), "isolated_save_precondition");
            foreach (var device in InputSystem.devices.ToArray())
                if (device.enabled && (device is Mouse || device is Keyboard || device is Gamepad))
                { isolatedDevices.Add(device); InputSystem.DisableDevice(device); }
            keyboard = InputSystem.AddDevice<Keyboard>(); mouse = InputSystem.AddDevice<Mouse>();
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title, "boot_to_title", 30);
            yield return Capture("01_title");
            if (report.phase == "reload") yield return Tap(Key.DownArrow);
            yield return Tap(Key.Enter);
            yield return Until(() => { Bind(); return manager?.Player != null && controller != null && controller.IsInitialized && manager.CanAct; }, "title_input_to_s3", 30);
            if (report.phase == "reload")
            {
                var expected = JsonUtility.FromJson<Report>(File.ReadAllText(Path.Combine(directory, "new_summary.json")));
                Require(Vector3.Distance(raft.position, expected.savedHullPosition) < .02f, "second_process_hull_position");
                Require(Mathf.Abs(controller.Hull.Health - expected.savedHullHealth) < .01f, "second_process_hull_health");
                Require(controller.Construction.Modules.Count == expected.savedModuleCount, "second_process_module_layout_count");
                Require(controller.Queue.Jobs.Count == expected.savedJobCount, "second_process_queue_count");
                Require(controller.CampfireCompleted && manager.HasFacility("purifier_basic") && manager.HasFacility("workbench_basic") && manager.HasFacility("storage_basic"), "second_process_facilities");
                yield return Capture("reload_restored");
                yield break;
            }
            Require(manager.SalvageCount == 0 && !controller.CampfireCompleted, "fresh_normal_game");
            yield return Capture("02_new_game");
            foreach (var id in new[] { 1, 2, 3, 4, 5 }) yield return Salvage(id);
            yield return WalkTo(manager.PlayerBirthPosition, "return_to_base");
            yield return Build(S3ModuleKind.Campfire, new Vector2Int(0, 0));
            yield return Build(S3ModuleKind.DeckPanel, new Vector2Int(4, 0));
            report.expansionWallSeconds = Time.realtimeSinceStartup - started;
            Record("first_expansion", true);
            yield return Capture("03_expansion_complete");
            // A second and third NORMAL claim of the renewable crate supplies the remaining recipes.
            yield return Salvage(1); yield return Salvage(1);
            yield return WalkTo(manager.PlayerBirthPosition, "return_with_normal_resources");
            yield return Build(S3ModuleKind.Purifier, new Vector2Int(3, 3));
            report.firstFunctionalModuleWallSeconds = Time.realtimeSinceStartup - started;
            Record("first_functional_module", true, "purifier;elapsed_since_first_resources=" + (report.firstFunctionalModuleWallSeconds - report.firstResourcesWallSeconds));
            yield return Build(S3ModuleKind.Storage, new Vector2Int(0, 3));
            yield return Build(S3ModuleKind.Workbench, new Vector2Int(3, 0));
            yield return Build(S3ModuleKind.RepairPoint, new Vector2Int(1, 3));
            // All subsequent calls are integration fixtures; none are counted as input-only human evidence.
            Record("integration_fixture_start", true, "public_API;no_grants;no_teleports;no_clock_jumps");
            var beforeMove = raft.position;
            Require(controller.SetSteering(true), "steering_unlock_after_expansion", manager.Status);
            SetKeys(Key.A); yield return new WaitForSecondsRealtime(.7f); SetKeys(); yield return null;
            Require(Vector3.Distance(beforeMove, raft.position) > .3f, "whole_ship_moves_with_input");
            report.firstAbilityWallSeconds = Time.realtimeSinceStartup - started;
            report.firstAbilityWithin600Seconds = report.firstAbilityWallSeconds - report.expansionWallSeconds <= 600;
            Require(report.firstAbilityWithin600Seconds, "ability_within_10_minutes", "actual_ship_movement;seconds_after_expansion=" + (report.firstAbilityWallSeconds - report.expansionWallSeconds));
            // Continue actual steering until an existing world collider/boundary stops the expanded hull.
            SetKeys(Key.A);
            yield return Until(() => controller.Hull.Health < 100f, "real_hull_collision", 25);
            SetKeys(); yield return null; Require(controller.SetSteering(false), "stop_steering");
            Require(controller.RequestRepair(), "repair_queued", manager.Status);
            yield return Until(() => controller.Hull.Health >= 100f && controller.Queue.Jobs.Count == 0, "real_time_repair_complete", 20);
            yield return Capture("04_travel_collision_repair");
            var workbench = controller.Construction.Modules.Single(m => m.Kind == S3ModuleKind.Workbench);
            Require(controller.TryProduce("basic_tool", out var craftError), "tool_enqueue", craftError);
            Require(controller.SetModulePowered(workbench.Id, false), "workbench_power_off");
            var remaining = controller.Queue.Jobs[0].remaining;
            yield return new WaitForSecondsRealtime(.5f);
            Require(Mathf.Abs(controller.Queue.Jobs[0].remaining - remaining) < .01f, "power_off_pauses_queue");
            Require(controller.SetModulePowered(workbench.Id, true), "workbench_power_on");
            yield return Until(() => manager.Inventory.Count("basic_tool") == 1, "real_time_craft_complete", 20);
            Require(controller.TryStartPurifier(1, out var purifierError), "purifier_start", purifierError);
            yield return Until(() => manager.Inventory.Count("clean_water") > 0, "independent_purifier_output", 40);
            var water = manager.Inventory.Count("clean_water"); yield return Tap(Key.G);
            Require(manager.Inventory.Count("clean_water") == water - 1, "drink_by_input");
            Require(controller.TryProduce("scrap_metal", out var missingError), "missing_material_job_enqueue", missingError);
            yield return new WaitForSecondsRealtime(.4f);
            Require(controller.Queue.Jobs.Count == 1 && !controller.Queue.Jobs[0].paid, "missing_material_wait_not_paid");
            yield return Capture("05_missing_material_wait");
            // Keep the unpaid waiting job in the save, so a separate process verifies more than an empty queue.
            var save = manager.Save(); Require(save.Succeeded, "save_after_travel", save.Message);
            report.savedHullPosition = raft.position; report.savedHullHealth = controller.Hull.Health;
            report.savedModuleCount = controller.Construction.Modules.Count; report.savedJobCount = controller.Queue.Jobs.Count;
            Record("performance_sample_start", true, "local_device;graphics_enabled;60s;includes_waiting_production;not_target_PC");
            samplingStart = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(60f);
            yield return Capture("06_local_performance_end");
            Require(Mathf.Approximately(Time.timeScale, 1f), "real_time_1x_at_end");
        }
        private void Bind()
        {
            manager ??= FindFirstObjectByType<S1GameManager>();
            controller ??= FindFirstObjectByType<S3BuildController>();
            if (raft == null) raft = GameObject.Find("S1_Raft")?.transform;
        }
        private IEnumerator Salvage(int n)
        {
            var id = "S1_Salvage_" + n.ToString("00");
            var target = FindObjectsByType<S1SalvageTarget>(FindObjectsSortMode.None).FirstOrDefault(x => x.TargetId == id);
            Require(target != null, "resource_exists", id);
            yield return WalkTo(target.transform.position + Vector3.back * 2.2f, "walk_" + id);
            yield return Until(() => target.IsAvailable, "normal_resource_refresh_" + id, 30);
            yield return new WaitForSecondsRealtime(.5f);
            var before = manager.SalvageCount;
            yield return ClickWorld(target.transform.position);
            yield return Until(() => manager.SalvageCount == before + 1, "normal_resource_claim_" + id, 12);
            if (report.firstResourcesWallSeconds < 0) report.firstResourcesWallSeconds = Time.realtimeSinceStartup - started;
            Record("resource_claim", true, id + ";claim_count=" + manager.SalvageCount);
        }
        private IEnumerator Build(S3ModuleKind kind, Vector2Int cell)
        {
            if (!controller.IsBuildMode) yield return Tap(Key.B);
            for (var n = 0; controller.CurrentModuleKind != kind && n < 9; n++) yield return Tap(Key.Q);
            Require(controller.CurrentModuleKind == kind, "select_module_" + kind);
            var before = controller.Construction.Modules.Count;
            var world = raft.TransformPoint(S3GridCoordinates.CellCenterLocal(cell));
            Aim(world); yield return null; yield return null;
            Require(controller.IsPreviewLegal, "legal_preview_" + kind, manager.Status);
            yield return ClickWorld(world);
            yield return Until(() => controller.Construction.Modules.Count > before, "construction_started_" + kind, 4);
            yield return Until(() => controller.Construction.Modules.Any(m => m.Kind == kind && m.AnchorCell == cell && m.IsComplete), "construction_completed_" + kind, 20);
            yield return Tap(Key.Escape);
        }
        private IEnumerator WalkTo(Vector3 target, string name)
        {
            step = name; var stop = Time.realtimeSinceStartup + 25;
            while (FlatDistance(manager.Player.Position, target) > .65f && Time.realtimeSinceStartup < stop)
            {
                var d = target - manager.Player.Position; var keys = new List<Key>();
                if (Mathf.Abs(d.x) > .38f) keys.Add(d.x > 0 ? Key.D : Key.A);
                if (Mathf.Abs(d.z) > .38f) keys.Add(d.z > 0 ? Key.W : Key.S);
                SetKeys(keys.ToArray()); Aim(target); yield return null;
            }
            SetKeys(); yield return null; yield return null;
            Require(FlatDistance(manager.Player.Position, target) <= 1.1f, name, manager.Status);
        }
        private void SetKeys(params Key[] keys)
        {
            var signature = string.Join(",", keys);
            if (signature == lastKeys || keyboard == null) return;
            lastKeys = signature; InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        }
        private IEnumerator Tap(Key key)
        {
            SetKeys(key); yield return null; yield return null; SetKeys(); yield return null; yield return null;
        }
        private void Aim(Vector3 world)
        {
            var screen = Camera.main.WorldToScreenPoint(world); pointer = new Vector2(screen.x, screen.y);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
        }
        private IEnumerator ClickWorld(Vector3 world)
        {
            Aim(world); yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer }.WithButton(MouseButton.Left));
            yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer }); yield return null; yield return null;
        }
        private IEnumerator Until(Func<bool> ready, string name, float seconds)
        {
            step = name; var stop = Time.realtimeSinceStartup + seconds;
            while (!ready() && Time.realtimeSinceStartup < stop) yield return null;
            Require(ready(), name, manager?.Status);
        }
        private IEnumerator Capture(string name)
        {
            if (!prepared || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) yield break;
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, report.phase + "_" + name + ".png"));
            yield return null; yield return null;
            Record("engine_screenshot", true, name + ";actual_player_frame;not_final_art_acceptance");
        }
        private IEnumerator Guard(IEnumerator route)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(route);
            while (stack.Count > 0 && !finished)
            {
                bool moved; object current = null;
                try { moved = stack.Peek().MoveNext(); if (moved) current = stack.Peek().Current; }
                catch (Exception ex) { Record("route_exception", false, ex.ToString()); yield break; }
                if (!moved) { stack.Pop(); continue; }
                if (current is IEnumerator child) stack.Push(child); else yield return current;
            }
        }
        private void Update()
        {
            if (finished) return;
            if (samplingStart >= 0 && Time.realtimeSinceStartup >= samplingStart && manager != null && !manager.IsPaused)
                frameMs.Add(Time.unscaledDeltaTime * 1000f);
            if (Time.realtimeSinceStartup > deadline) { Record("overall_timeout", false, step); Finish(); StopAllCoroutines(); }
        }
        private void Require(bool passed, string name, string detail = null)
        {
            Record(name, passed, detail); if (!passed) throw new InvalidOperationException(name + ":" + detail);
        }
        private void Record(string name, bool passed, string detail = null)
        {
            if (!passed) report.failures++;
            var item = new Milestone { name = name, passed = passed, detail = detail, wallSeconds = Time.realtimeSinceStartup - started, gameSeconds = manager?.GameSeconds ?? 0 };
            report.milestones.Add(item); events?.WriteLine(JsonUtility.ToJson(item)); events?.Flush();
            Debug.Log("S3_CLOSEOUT check=" + name + " ok=" + passed + " phase=" + report.phase + " detail=" + detail);
        }
        private void LogError(string message, string trace, LogType type)
        {
            if (!finished && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                Record("unity_error", false, message + "\n" + trace);
        }
        private void Finish()
        {
            if (finished) return;
            if (prepared)
            {
                var current = File.Exists(normalPath) ? File.ReadAllBytes(normalPath) : null;
                report.normalSaveUnchanged = normalBefore == null ? current == null : current != null && normalBefore.SequenceEqual(current);
                Record("normal_save_unchanged", report.normalSaveUnchanged);
            }
            finished = true; SetKeys();
            report.measuredWallSeconds = Time.realtimeSinceStartup - started;
            report.frameCount = frameMs.Count;
            if (frameMs.Count > 0)
            {
                var sorted = frameMs.OrderBy(x => x).ToArray(); report.meanFrameMs = sorted.Average();
                report.p50FrameMs = Percentile(sorted, .50f); report.p95FrameMs = Percentile(sorted, .95f);
                report.p99FrameMs = Percentile(sorted, .99f); report.maxFrameMs = sorted[sorted.Length - 1];
                report.onePercentLowFps = 1000f / sorted.Skip(Math.Max(0, sorted.Length - Mathf.CeilToInt(sorted.Length * .01f))).Average();
                File.WriteAllLines(Path.Combine(directory, report.phase + "_frames.csv"), new[] { "frame_sample,unscaled_frame_ms" }.Concat(frameMs.Select((ms, i) => i + "," + ms.ToString("R", CultureInfo.InvariantCulture))));
            }
            report.passed = prepared && report.failures == 0;
            events?.Dispose();
            if (prepared) File.WriteAllText(Path.Combine(directory, report.phase + "_summary.json"), JsonUtility.ToJson(report, true));
            Debug.Log("S3_CLOSEOUT result=" + (report.passed ? "PASS" : "FAIL") + " phase=" + report.phase + " human=false");
            Application.Quit(report.passed ? 0 : 1);
        }
        private static float Percentile(float[] sorted, float fraction) => sorted[Mathf.Clamp(Mathf.CeilToInt(sorted.Length * fraction) - 1, 0, sorted.Length - 1)];
        private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        private static string Argument(string key)
        {
            var args = Environment.GetCommandLineArgs(); var index = Array.IndexOf(args, key);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
        private void OnDestroy()
        {
            Application.logMessageReceived -= LogError;
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            foreach (var device in isolatedDevices) if (device.added && !device.enabled) InputSystem.EnableDevice(device);
            events?.Dispose(); if (instance == this) instance = null;
        }
    }
}