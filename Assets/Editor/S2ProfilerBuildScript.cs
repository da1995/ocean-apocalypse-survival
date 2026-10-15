using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Profiling;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>Build a separate development Player with profiler support for S2 spike attribution.</summary>
    public static class S2ProfilerBuildScript
    {
        public static void BuildWindows()
        {
            var output = ResolveOutput();
            var directory = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            Debug.Log("S2_PROFILER_BUILD scenes=" + string.Join(",", scenes));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development | BuildOptions.ConnectWithProfiler | BuildOptions.AllowDebugging
            });
            Debug.Log("S2_PROFILER_BUILD result=" + report.summary.result + " errors=" + report.summary.totalErrors + " output=" + report.summary.outputPath);
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        public static void InspectProfilerApi()
        {
            var driver = typeof(EditorWindow).Assembly.GetType("UnityEditorInternal.ProfilerDriver");
            var view = typeof(HierarchyFrameDataView);
            var rawView = typeof(EditorWindow).Assembly.GetType("UnityEditor.Profiling.RawFrameDataView");
            var profiler = typeof(EditorWindow).Assembly.GetType("UnityEditor.Profiling.Profiler");
            foreach (var type in new[] { profiler, driver, view, rawView })
            {
                Debug.Log("S2_PROFILER_API type=" + type?.FullName);
                if (type == null) continue;
                foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                             .Where(member => member.Name.Contains("Frame") || member.Name.Contains("Item") || member.Name.Contains("Hierarchy") || member.Name.Contains("Thread") || member.Name.Contains("File") || member.Name.Contains("Add")))
                    Debug.Log("S2_PROFILER_API member=" + member.MemberType + " " + member);
            }
            if (rawView != null)
            {
                foreach (var member in rawView.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                             .Where(member => System.Text.RegularExpressions.Regex.IsMatch(member.Name, "Sample|Thread|Frame|Time|Marker|Alloc|Count|Valid", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    Debug.Log("S2_PROFILER_RAW_API member=" + member.MemberType + " " + member);
            }
            foreach (var member in view.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                         .Where(member => member.Name.Contains("column") || member.Name.Contains("Column") || member.Name.Contains("Time") || member.Name.Contains("sample")))
                Debug.Log("S2_PROFILER_HIERARCHY_API member=" + member.MemberType + " " + member);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(type => type != null).ToArray(); }
                foreach (var type in types)
                {
                    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                                 .Where(method => method.Name == "AddFramesFromFile"))
                        Debug.Log("S2_PROFILER_API loader=" + type.FullName + " assembly=" + assembly.GetName().Name + " method=" + method);
                }
            }
            Debug.Log("S2_PROFILER_API viewModes=" + string.Join(",", Enum.GetNames(view.GetNestedType("ViewModes"))));
            EditorApplication.Exit(0);
        }

        public static void AnalyzeRawFrames()
        {
            var args = Environment.GetCommandLineArgs();
            var rawPath = GetArgument(args, "-aquaProfilerRawPath");
            var reportPath = GetArgument(args, "-aquaProfilerReportPath");
            if (string.IsNullOrEmpty(rawPath) || !File.Exists(rawPath))
                throw new FileNotFoundException("Profiler raw file not found. Pass -aquaProfilerRawPath.", rawPath);
            if (string.IsNullOrEmpty(reportPath)) reportPath = Path.Combine("Evidence", "CurrentS4S5Probe_20261012", "s2_profiler_hierarchy.txt");
            var reportDirectory = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(reportDirectory)) Directory.CreateDirectory(reportDirectory);

            var log = new System.Text.StringBuilder();
            log.AppendLine("S2_PROFILER_ANALYSIS raw=" + Path.GetFullPath(rawPath));
            log.AppendLine("S2_PROFILER_ANALYSIS unity=" + Application.unityVersion);
            var addFrames = typeof(UnityEngine.Profiling.Profiler).GetMethod(
                "AddFramesFromFile", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (addFrames == null) throw new MissingMethodException("UnityEngine.Profiling.Profiler.AddFramesFromFile(string) was not found.");
            addFrames.Invoke(null, new object[] { Path.GetFullPath(rawPath) });

            var driverType = typeof(EditorWindow).Assembly.GetType("UnityEditorInternal.ProfilerDriver");
            var first = (int)driverType.GetProperty("firstFrameIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var last = (int)driverType.GetProperty("lastFrameIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var rawViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.Profiling.RawFrameDataView");
            var getRawView = driverType.GetMethod("GetRawFrameDataView", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var frameTimeProperty = rawViewType.GetProperty("frameTimeMs");
            var frameGpuTimeProperty = rawViewType.GetProperty("frameGpuTimeMs");
            var sampleCountProperty = rawViewType.GetProperty("sampleCount");
            var validProperty = rawViewType.GetProperty("valid");
            var getSampleTime = rawViewType.GetMethod("GetSampleTimeMs", new[] { typeof(int) });
            var getSampleStart = rawViewType.GetMethod("GetSampleStartTimeMs", new[] { typeof(int) });
            var getSampleName = rawViewType.GetMethod("GetSampleName", new[] { typeof(int) });
            var frameRows = new System.Collections.Generic.List<(double ms, double gpu, int frame, int samples)>();
            for (var frame = first; frame <= last; frame++)
            {
                object view = getRawView.Invoke(null, new object[] { frame, 0 });
                using (var disposable = view as IDisposable)
                {
                    if (view == null || !(bool)validProperty.GetValue(view)) continue;
                    frameRows.Add((Convert.ToDouble(frameTimeProperty.GetValue(view)), Convert.ToDouble(frameGpuTimeProperty.GetValue(view)), frame, Convert.ToInt32(sampleCountProperty.GetValue(view))));
                }
            }
            log.AppendLine("frameRange=" + first + ".." + last + " mainThread=0");
            log.AppendLine("frame,frameTimeMs,frameGpuTimeMs,sampleCount");
            foreach (var row in frameRows)
                log.AppendLine(row.frame + "," + row.ms.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," + row.gpu.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," + row.samples);

            var slowFrames = frameRows.Where(row => row.ms >= 20.0).OrderByDescending(row => row.ms).Take(12).ToList();
            if (slowFrames.Count == 0) slowFrames = frameRows.OrderByDescending(row => row.ms).Take(5).ToList();
            foreach (var slow in slowFrames)
            {
                log.AppendLine("SLOW_FRAME frame=" + slow.frame + " mainMs=" + slow.ms.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " gpuMs=" + slow.gpu.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " sampleCount=" + slow.samples);
                object view = getRawView.Invoke(null, new object[] { slow.frame, 0 });
                using (var disposable = view as IDisposable)
                {
                    var samples = new System.Collections.Generic.List<(double ms, double start, string name, int index)>();
                    for (var sample = 0; sample < slow.samples; sample++)
                    {
                        var ms = Convert.ToDouble(getSampleTime.Invoke(view, new object[] { sample }));
                        if (ms < 0.05) continue;
                        var start = Convert.ToDouble(getSampleStart.Invoke(view, new object[] { sample }));
                        var name = Convert.ToString(getSampleName.Invoke(view, new object[] { sample })) ?? "?";
                        samples.Add((ms, start, name, sample));
                    }
                    log.AppendLine("  top samples by inclusive duration (overlap is expected):");
                    foreach (var item in samples.OrderByDescending(item => item.ms).Take(40))
                        log.AppendLine("  " + item.ms.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "ms\tstart=" + item.start.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "ms\tsample=" + item.index + "\t" + item.name);
                    log.AppendLine("  GC/wait/render candidates:");
                    foreach (var item in samples.Where(item => System.Text.RegularExpressions.Regex.IsMatch(item.name, "GC|Alloc|Wait|Present|Semaphore|Yield|Sleep|Idle|VSync|TargetFPS|Render", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).OrderByDescending(item => item.ms).Take(60))
                        log.AppendLine("  " + item.ms.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "ms\tstart=" + item.start.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "ms\tsample=" + item.index + "\t" + item.name);
                }
            }
            File.WriteAllText(reportPath, log.ToString());
            Debug.Log("S2_PROFILER_ANALYSIS wrote=" + Path.GetFullPath(reportPath) + " frames=" + frameRows.Count + " slowFrames=" + slowFrames.Count);
            EditorApplication.Exit(0);
        }

        private static string GetArgument(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        private static double ReadDouble(Type type, object instance, params string[] names)
        {
            foreach (var name in names)
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (property != null) try { return Convert.ToDouble(property.GetValue(instance)); } catch { }
            }
            return 0;
        }

        private static string ResolveOutput()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "-aquaBuildOutput") return args[i + 1];
            return Path.Combine("Builds", "S2_Profiler_20261012", "S2Profiler.exe");
        }
    }
}
