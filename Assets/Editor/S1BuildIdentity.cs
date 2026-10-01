using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>Records the actual source checkout used by the build, outside the source tree.</summary>
    public static class S1BuildIdentity
    {
        [Serializable] private sealed class Identity
        {
            public string commit, sourceStatus, unityVersion, builtUtc, target, configSha256;
            public bool sourceDirty;
            public string[] scenes;
        }
        public static string Capture(string[] scenes)
        {
            var status = Git("status --porcelain -- Assets Packages ProjectSettings Tools");
            if (Environment.GetCommandLineArgs().Contains("-aquaRequireCleanSource") && !string.IsNullOrWhiteSpace(status))
                throw new InvalidOperationException("Acceptance builds require committed source: " + status);
            using var sha = SHA256.Create();
            var hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes("Assets/Data/S1/S1Config.json"))).Replace("-", "").ToLowerInvariant();
            return JsonUtility.ToJson(new Identity { commit = Git("rev-parse HEAD").Trim(), sourceStatus = status,
                sourceDirty = !string.IsNullOrWhiteSpace(status), unityVersion = Application.unityVersion,
                builtUtc = DateTime.UtcNow.ToString("O"), target = "StandaloneWindows64", configSha256 = hash, scenes = scenes }, true);
        }
        public static void Write(string output, string captured)
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)), "source_manifest.json"), captured, new UTF8Encoding(false));
        }
        private static string Git(string arguments)
        {
            using var process = Process.Start(new ProcessStartInfo("git", arguments) { UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(Application.dataPath) });
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd(); process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException("Build identity unavailable: " + error);
            return output;
        }
    }
}
