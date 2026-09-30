using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>
    /// Batchmode Windows Player build entry point for S0 automation.
    /// Invoke with: Unity.exe -batchmode -quit -projectPath &lt;proj&gt;
    ///   -executeMethod Aqua.EditorTools.S0BuildScript.BuildWindows
    ///   -aquaBuildOutput &lt;path-to-exe&gt;
    /// Builds the scenes registered in EditorBuildSettings; sets a non-zero exit code on failure.
    /// </summary>
    public static class S0BuildScript
    {
        public static void BuildWindows()
        {
            var output = ResolveOutput();
            var scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            if (scenes.Length == 0)
            {
                Debug.LogError("S0_BUILD no enabled scenes in EditorBuildSettings.");
                EditorApplication.Exit(2);
                return;
            }

            var dir = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            };

            Debug.Log("S0_BUILD start -> " + output + " scenes=" + scenes.Length);
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log("S0_BUILD result=" + summary.result +
                      " totalErrors=" + summary.totalErrors +
                      " totalSize=" + summary.totalSize +
                      " outputPath=" + summary.outputPath);

            EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        private static string ResolveOutput()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "-aquaBuildOutput")
                    return args[i + 1];
            return Path.Combine("Builds", "S0_Perf", "AquaApocalypse.exe");
        }
    }
}
