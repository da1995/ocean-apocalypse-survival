using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Aqua.Data;
using Aqua.SceneFlow;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Aqua.Core
{
    /// <summary>
    /// File-based runtime performance sampler for S0 acceptance. Off by default; it only
    /// activates when the Player is launched with <c>-aquaPerfLog &lt;path&gt;</c>. It records
    /// average FPS, 1% low, working set, private memory, managed heap and GC collection
    /// counts to a CSV so the performance gate can be measured without a screen-capture
    /// channel. It never changes gameplay: idle sampling and optional auto-start into the
    /// test scene are strictly gated behind explicit command-line flags used by automation.
    ///
    /// Supported arguments:
    ///   -aquaPerfLog &lt;path&gt;        enable sampling, write CSV to path (required to enable)
    ///   -aquaPerfInterval &lt;sec&gt;    reporting interval in seconds (default 5)
    ///   -aquaPerfQuitAfter &lt;sec&gt;   quit the Player after N seconds (0 = never, default 0)
    ///   -aquaAutoStart              from Title, start the current gameplay once
    /// </summary>
    public sealed class S0PerfSampler : MonoBehaviour
    {
        public static S0PerfSampler Instance { get; private set; }

        private bool active;
        private string logPath;
        private float intervalSeconds = 5f;
        private float quitAfterSeconds;
        private bool autoStart;
        private bool autoStartTriggered;

        private readonly List<float> windowFrames = new List<float>(8192);
        private float intervalTimer;
        private float elapsed;
        private Process process;
        private int baseGc0, baseGc1, baseGc2;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            active = TryParseArgs();
            if (!active)
            {
                enabled = false;
                return;
            }

            try
            {
                process = Process.GetCurrentProcess();
            }
            catch
            {
                process = null;
            }

            baseGc0 = GC.CollectionCount(0);
            baseGc1 = GC.CollectionCount(1);
            baseGc2 = GC.CollectionCount(2);

            WriteHeader();
            Debug.Log("S0_PERF sampler active -> " + logPath +
                      " interval=" + intervalSeconds.ToString("0.##", CultureInfo.InvariantCulture) +
                      " quitAfter=" + quitAfterSeconds.ToString("0.##", CultureInfo.InvariantCulture) +
                      " autoStart=" + autoStart);
        }

        private bool TryParseArgs()
        {
            string path = null;
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
            {
                var a = args[i];
                switch (a)
                {
                    case "-aquaPerfLog":
                        if (i + 1 < args.Length) path = args[++i];
                        break;
                    case "-aquaPerfInterval":
                        if (i + 1 < args.Length && float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var iv) && iv > 0.1f)
                            intervalSeconds = iv;
                        break;
                    case "-aquaPerfQuitAfter":
                        if (i + 1 < args.Length && float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var qa) && qa > 0f)
                            quitAfterSeconds = qa;
                        break;
                    case "-aquaAutoStart":
                        autoStart = true;
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(path))
                path = Environment.GetEnvironmentVariable("AQUA_PERF_LOG");

            if (string.IsNullOrWhiteSpace(path))
                return false;

            logPath = path;
            return true;
        }

        private void WriteHeader()
        {
            try
            {
                var dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(logPath,
                    "# S0 perf sampler; unity=" + Application.unityVersion +
                    "; device=" + SystemInfo.graphicsDeviceName +
                    "; api=" + SystemInfo.graphicsDeviceType +
                    "; resolution=" + Screen.currentResolution.width + "x" + Screen.currentResolution.height +
                    "; targetFps=" + Application.targetFrameRate +
                    "; vSync=" + QualitySettings.vSyncCount +
                    "; startUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\n" +
                    "elapsedSec,state,frames,avgFps,onePctLowFps,maxFrameMs,workingSetMiB,privateMiB,gcHeapMiB,gc0,gc1,gc2,screenW,screenH\n",
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                active = false;
                enabled = false;
                Debug.LogError("S0_PERF header write failed: " + ex.Message);
            }
        }

        private void Update()
        {
            if (!active)
                return;

            var dt = Time.unscaledDeltaTime;
            if (dt > 0f)
            {
                windowFrames.Add(dt);
                elapsed += dt;
                intervalTimer += dt;
            }

            if (autoStart && !autoStartTriggered &&
                S0WorldState.Current == GameStateId.Title &&
                S0RuntimeConfig.IsReady &&
                S0Bootstrap.Instance != null && !S0Bootstrap.Instance.IsLoading)
            {
                autoStartTriggered = true;
                var source = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<ITitleGameSource>().FirstOrDefault();
                source?.PrepareNewGame();
                S0Bootstrap.Instance.LoadScene(S0TitleFlowRules.ResolveGameplayScene(source));
                Debug.Log("S0_PERF autoStart -> current gameplay");
            }

            if (intervalTimer >= intervalSeconds)
            {
                Flush();
                intervalTimer = 0f;
                windowFrames.Clear();
            }

            if (quitAfterSeconds > 0f && elapsed >= quitAfterSeconds)
            {
                if (windowFrames.Count > 0)
                    Flush();
                Debug.Log("S0_PERF quitAfter reached at " + elapsed.ToString("0.0", CultureInfo.InvariantCulture) + "s");
                active = false;
                Application.Quit();
            }
        }

        private void Flush()
        {
            var stats = S0PerfMath.ComputeFrameStats(windowFrames);
            long workingSet = 0, privateBytes = 0;
            try
            {
                if (process != null)
                {
                    process.Refresh();
                    workingSet = process.WorkingSet64;
                    privateBytes = process.PrivateMemorySize64;
                }
            }
            catch
            {
                // Process counters unavailable; leave as 0 and keep frame stats.
            }

            var heapMiB = GC.GetTotalMemory(false) / (1024f * 1024f);
            var line = string.Join(",", new[]
            {
                elapsed.ToString("0.0", CultureInfo.InvariantCulture),
                S0WorldState.Current.ToString(),
                stats.FrameCount.ToString(CultureInfo.InvariantCulture),
                stats.AverageFps.ToString("0.0", CultureInfo.InvariantCulture),
                stats.OnePercentLowFps.ToString("0.0", CultureInfo.InvariantCulture),
                stats.MaxFrameMs.ToString("0.0", CultureInfo.InvariantCulture),
                (workingSet / (1024f * 1024f)).ToString("0.0", CultureInfo.InvariantCulture),
                (privateBytes / (1024f * 1024f)).ToString("0.0", CultureInfo.InvariantCulture),
                heapMiB.ToString("0.00", CultureInfo.InvariantCulture),
                (GC.CollectionCount(0) - baseGc0).ToString(CultureInfo.InvariantCulture),
                (GC.CollectionCount(1) - baseGc1).ToString(CultureInfo.InvariantCulture),
                (GC.CollectionCount(2) - baseGc2).ToString(CultureInfo.InvariantCulture),
                Screen.width.ToString(CultureInfo.InvariantCulture),
                Screen.height.ToString(CultureInfo.InvariantCulture)
            });

            try
            {
                File.AppendAllText(logPath, line + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("S0_PERF append failed: " + ex.Message);
            }
        }
    }
}
