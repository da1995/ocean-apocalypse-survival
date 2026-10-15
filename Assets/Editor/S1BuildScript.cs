using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Aqua.EditorTools
{
    public static class S1BuildScript
    {
        public static void BuildWindows()
        {
            var output = ResolveOutput();
            var directory = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var scenes = ResolvePlayerScenes();
            var sourceIdentity = S1BuildIdentity.Capture(scenes);
            Debug.Log("S1_BUILD scenes=" + string.Join(",", scenes));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.None
            });
            Debug.Log("S1_BUILD result=" + report.summary.result + " errors=" + report.summary.totalErrors + " output=" + report.summary.outputPath);
            if (report.summary.result == BuildResult.Succeeded)
            {
                S1BuildIdentity.Write(output, sourceIdentity);
                var fontLicense = Path.Combine(Application.dataPath, "Resources/Fonts/OFL.txt");
                if (File.Exists(fontLicense)) File.Copy(fontLicense, Path.Combine(directory ?? ".", "NotoSansCJK_OFL.txt"), true);
            }
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        private static string[] ResolvePlayerScenes()
        {
            const string boot = "Assets/Scenes/S0/Boot.unity";
            var scenes = EditorBuildSettings.scenes
                .Where(scene => scene.enabled && !string.IsNullOrWhiteSpace(scene.path))
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0 || scenes[0] != boot)
                throw new System.InvalidOperationException("S1_BUILD requires Boot as the first enabled Build Settings scene.");
            if (!scenes.Contains("Assets/Scenes/S0/Title.unity") || !scenes.Contains("Assets/Scenes/S1/S1Gameplay.unity"))
                throw new System.InvalidOperationException("S1_BUILD requires S0 Title and S1Gameplay in enabled Build Settings scenes.");
            return scenes;
        }

        private static string ResolveOutput()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "-aquaBuildOutput") return args[i + 1];
            return Path.Combine("Builds", "S1_Perf", "AquaApocalypseS1.exe");
        }
    }
}
