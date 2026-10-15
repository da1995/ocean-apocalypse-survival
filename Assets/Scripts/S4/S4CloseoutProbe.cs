using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Aqua.Core;
using Aqua.S1;
using Aqua.S3;
using Aqua.SceneFlow;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Aqua.S4
{
    /// <summary>Opt-in standalone save-restart and regional performance fixture.
    /// Uses public APIs and explicit grants/teleports; never represents human gameplay.</summary>
    public sealed class S4CloseoutProbe : MonoBehaviour
    {
        [Serializable] private sealed class Report
        {
            public string phase, processor, gpu, os, graphicsApi, unity, savePath;
            public int processId, width, height, failures;
            public bool passed, humanAcceptance = false, targetDeviceCertified = false;
            public double saveMilliseconds;
            public List<string> checks = new List<string>();
            public List<Sample> samples = new List<Sample>();
        }
        [Serializable] private sealed class Sample
        {
            public string region;
            public int frames;
            public float meanFrameMs, p99FrameMs, maxFrameMs, onePercentLowFps;
            public long peakWorkingSetBytes;
            public int gen0Collections;
        }
        private static S4CloseoutProbe instance;
        private readonly Report report = new Report();
        private readonly Dictionary<string, byte[]> protectedFiles = new Dictionary<string, byte[]>();
        private string directory;
        private S1GameManager manager;
        private S3BuildController ship;
        private S4RegionExpeditionController region;
        private bool finished;
        private float deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (instance == null && Environment.GetCommandLineArgs().Contains("-aquaS4Closeout"))
                new GameObject("S4_Closeout_AUTOMATED").AddComponent<S4CloseoutProbe>();
        }
        private void Awake()
        {
            instance = this; DontDestroyOnLoad(gameObject); Application.runInBackground = true;
            deadline = Time.realtimeSinceStartup + 400f;
            Application.logMessageReceived += Log;
        }
        private IEnumerator Start() { yield return Guard(Run()); Finish(); }
        private void Update()
        {
            if (!finished && Time.realtimeSinceStartup > deadline) { Check(false, "timeout"); Finish(); StopAllCoroutines(); }
        }
        private IEnumerator Run()
        {
            directory = Path.GetFullPath(Arg("-aquaEvidenceDir") ?? throw new ArgumentException("evidence path"));
            report.savePath = Path.GetFullPath(Arg("-aquaSavePath") ?? throw new ArgumentException("isolated save"));
            report.phase = Arg("-aquaS4Phase") ?? "new";
            report.processId = Process.GetCurrentProcess().Id;
            report.processor = SystemInfo.processorType; report.gpu = SystemInfo.graphicsDeviceName;
            report.os = SystemInfo.operatingSystem; report.unity = Application.unityVersion;
            report.graphicsApi = SystemInfo.graphicsDeviceType.ToString(); report.width = Screen.width; report.height = Screen.height;
            Directory.CreateDirectory(directory);
            var normal = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "s1_slot0.json"));
            Require(!string.Equals(normal, report.savePath, StringComparison.OrdinalIgnoreCase), "isolated_save");
            foreach (var p in new[] { normal, normal + ".tmp", normal + ".bak" })
                protectedFiles[p] = File.Exists(p) ? File.ReadAllBytes(p) : null;
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title && S0Bootstrap.Instance?.IsLoading == false);
            var source = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<ITitleGameSource>().First();
            if (report.phase == "reload") Require(source.TryPrepareContinue(), "title_continue_parses_isolated_save");
            else { Require(!File.Exists(report.savePath), "fresh_fixture"); source.PrepareNewGame(); }
            S0Bootstrap.Instance.LoadScene(source.GameplaySceneId);
            yield return Until(() => {
                manager = FindFirstObjectByType<S1GameManager>();
                ship = FindFirstObjectByType<S3BuildController>();
                region = FindFirstObjectByType<S4RegionExpeditionController>();
                return manager?.CanAct == true && ship?.IsInitialized == true && region?.Map != null;
            });
            if (report.phase == "reload")
            {
                var saved = new S1SaveService(report.savePath).Load();
                Require(saved.Succeeded, "second_process_load");
                var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(saved.Data.s4ExpeditionPayload);
                Require(region.InExpedition && region.ActiveRegionId == payload.activeRegionId, "active_region_restored");
                Require(region.ActiveRouteId == payload.activeRouteId, "selected_route_restored");
                Require(Vector3.Distance(manager.Player.Position, payload.playerPosition) < .05f, "player_position_restored");
                Require(Vector3.Distance(ship.RaftRoot.position, payload.hullPosition) < .05f, "hull_position_restored");
                Require(region.GetChestProgress("s4.shallows.iron_supply").opened, "opened_chest_restored");
                Require(region.GetResourceNodeProgress("s4.shallows.resource.salvage_01").depleted, "fixed_pickup_restored");
                Require(ship.IsSteering, "steering_rebound");
                var wood = manager.Inventory.Count("wood");
                manager.Player.SetSpawnState(region.ChestWorldPosition("s4.shallows.iron_supply") + Vector3.up * .35f, Vector3.forward);
                Require(S1GameManager.NavigationInteractOverride.Invoke(), "revisit_open_chest");
                Require(manager.Inventory.Count("wood") == wood, "no_duplicate_chest_drop");
                foreach (var id in S4RegionIds.All)
                {
                    if (region.InExpedition)
                    {
                        manager.Player.SetSpawnState(region.RegionExitWorldPosition(region.ActiveRegionId) + Vector3.up * .35f, Vector3.forward);
                        Require(region.ExitRegion(out var exitError), "exit_before_perf:" + id + ":" + exitError);
                    }
                    ship.SetSteering(false);
                    ship.RaftRoot.position = region.BaseEntryWorldPosition(id);
                    manager.Player.SetSpawnState(ship.RaftRoot.position + S3GridCoordinates.CellCenterLocal(Vector2Int.zero), Vector3.forward);
                    Physics.SyncTransforms();
                    Require(region.EnterRegion(id, out var enterError), "region_perf_entry:" + id + ":" + enterError);
                    yield return new WaitForSecondsRealtime(2f);
                    var frames = new List<float>();
                    var end = Time.realtimeSinceStartup + 60f;
                    var gen0 = GC.CollectionCount(0);
                    long peak = 0;
                    using (var process = Process.GetCurrentProcess())
                    while (Time.realtimeSinceStartup < end)
                    { yield return null; frames.Add(Time.unscaledDeltaTime * 1000f); if (frames.Count % 60 == 0) { process.Refresh(); peak = Math.Max(peak, process.WorkingSet64); } }
                    var ordered = frames.OrderBy(x => x).ToArray();
                    report.samples.Add(new Sample { region = id, frames = frames.Count, meanFrameMs = frames.Average(),
                        p99FrameMs = ordered[Mathf.Clamp(Mathf.CeilToInt(ordered.Length * .99f) - 1, 0, ordered.Length - 1)],
                        maxFrameMs = ordered.Last(), onePercentLowFps = 1000f / ordered.Skip(Math.Max(0, ordered.Length - Mathf.CeilToInt(ordered.Length * .01f))).Average(),
                        peakWorkingSetBytes = peak, gen0Collections = GC.CollectionCount(0) - gen0 });
                    File.WriteAllLines(Path.Combine(directory, "frames_" + id + ".csv"), new[] { "sample,frame_ms" }.Concat(frames.Select((ms,i) => i + "," + ms.ToString("R", CultureInfo.InvariantCulture))));
                }
                yield break;
            }
            Require(manager.FillResourcesForTest(), "fixture_materials_granted");
            Require(ship.TryBuildLegacyCampfire(out var error), "fixture_campfire:" + error);
            manager.AdvanceGameTimeForTest(8);
            Require(ship.TryBuildDeckForTest(new Vector2Int(0,4), out error), "fixture_extension:" + error);
            manager.AdvanceGameTimeForTest(8); yield return null;
            manager.Inventory.Clear();
            foreach (var id in new[] { "hook", "basic_tool", "raincoat" }) Require(manager.Inventory.TryAdd(id, 1, out error), "fixture_gear:" + id);
            ship.RaftRoot.position = region.BaseEntryWorldPosition(S4RegionIds.Shallows);
            manager.Player.SetSpawnState(ship.RaftRoot.position + S3GridCoordinates.CellCenterLocal(Vector2Int.zero), Vector3.forward);
            Physics.SyncTransforms();
            Require(region.EnterRegion(S4RegionIds.Shallows, out error), "enter_shallows:" + error);
            Require(region.SelectRoute("s4.shallows.route_barge_hold", out error), "select_route:" + error);
            manager.Player.SetSpawnState(region.ChestWorldPosition("s4.shallows.iron_supply") + Vector3.up * .35f, Vector3.forward);
            Require(S1GameManager.NavigationInteractOverride.Invoke(), "claim_chest");
            manager.Player.SetSpawnState(region.ResourceNodeWorldPosition("s4.shallows.resource.salvage_01") + Vector3.up * .35f, Vector3.forward);
            Require(S1GameManager.NavigationInteractOverride.Invoke(), "claim_fixed_source");
            Require(region.GetResourceNodeProgress("s4.shallows.resource.salvage_01").depleted, "fixed_source_depleted");
            manager.Player.SetSpawnState(ship.RaftRoot.position + S3GridCoordinates.CellCenterLocal(Vector2Int.zero), Vector3.forward);
            manager.SetPausedForTest(true);
            var sw = Stopwatch.StartNew(); var result = manager.Save(); sw.Stop();
            report.saveMilliseconds = sw.Elapsed.TotalMilliseconds;
            Require(result.Succeeded, "atomic_save:" + result.Message);
            manager.ReturnToTitleWithoutSaving();
            yield return Until(() => SceneManager.GetActiveScene().name == "Title" && S0WorldState.Current == GameStateId.Title);
            Require(FindFirstObjectByType<S1GameManager>() == null && Time.timeScale == 1f, "pause_removed_at_title");
        }
        private IEnumerator Until(Func<bool> condition)
        {
            var end = Time.realtimeSinceStartup + 30;
            while (!condition()) { if (Time.realtimeSinceStartup > end) throw new TimeoutException("scene/fixture"); yield return null; }
        }
        private IEnumerator Guard(IEnumerator route)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(route);
            while (stack.Count > 0 && !finished)
            {
                object current = null; bool moved;
                try { moved = stack.Peek().MoveNext(); if (moved) current = stack.Peek().Current; }
                catch (Exception e) { Check(false, e.ToString()); yield break; }
                if (!moved) stack.Pop(); else if (current is IEnumerator next) stack.Push(next); else yield return current;
            }
        }
        private void Check(bool ok, string name)
        {
            if (!ok) report.failures++;
            report.checks.Add((ok ? "PASS " : "FAIL ") + name);
            Debug.Log("S4_CLOSEOUT " + (ok ? "PASS " : "FAIL ") + name);
        }
        private void Require(bool ok, string name) { Check(ok, name); if (!ok) throw new InvalidOperationException(name); }
        private void Log(string text, string trace, LogType type)
        { if (!finished && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)) Check(false, text); }
        private void Finish()
        {
            if (finished) return;
            foreach (var p in protectedFiles)
            {
                var now = File.Exists(p.Key) ? File.ReadAllBytes(p.Key) : null;
                Check(p.Value == null ? now == null : now != null && p.Value.SequenceEqual(now), "normal_slot_preserved:" + Path.GetFileName(p.Key));
            }
            finished = true;
            if (manager != null) manager.QuitWithoutSaving();
            report.passed = report.failures == 0 && report.checks.Count > 5;
            if (directory != null) File.WriteAllText(Path.Combine(directory, report.phase + "_summary.json"), JsonUtility.ToJson(report, true));
            Debug.Log("S4_CLOSEOUT result=" + (report.passed ? "PASS" : "FAIL") + " phase=" + report.phase + " human=false");
            Application.Quit(report.passed ? 0 : 1);
        }
        private static string Arg(string key)
        {
            var args = Environment.GetCommandLineArgs(); var i = Array.IndexOf(args,key);
            return i >= 0 && i+1 < args.Length ? args[i+1] : null;
        }
        private void OnDestroy() { Application.logMessageReceived -= Log; if (instance == this) instance = null; }
    }
}
