using System.Globalization;
using Aqua.Data;
using Aqua.Save;
using UnityEditor;
using UnityEngine;

namespace Aqua.EditorTools
{
    /// <summary>
    /// Batchmode cross-process save readback check. A separate process (the editor) loads
    /// the save the Windows Player wrote to persistentDataPath and validates it through the
    /// real S0SaveService pipeline. Logs S0_SAVE_READBACK and exits non-zero on failure.
    /// Invoke: Unity.exe -batchmode -quit -projectPath &lt;proj&gt;
    ///   -executeMethod Aqua.EditorTools.S0SaveInspect.LoadDefault
    /// </summary>
    public static class S0SaveInspect
    {
        public static void LoadDefault()
        {
            if (!S0RuntimeConfig.Initialize(JsonUtility.ToJson(new S0ConfigData()), out var configError))
            {
                Debug.LogError("S0_SAVE_READBACK config.init.failed: " + configError);
                EditorApplication.Exit(3);
                return;
            }

            var service = new S0SaveService();
            var path = service.DefaultPath;
            var result = service.Load();
            if (!result.Succeeded || result.Data == null)
            {
                Debug.LogError("S0_SAVE_READBACK FAIL path=" + path + " code=" + result.Code + " msg=" + result.Message);
                EditorApplication.Exit(1);
                return;
            }

            var d = result.Data;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "S0_SAVE_READBACK OK path={0} scene={1} build={2} pos=({3:0.###},{4:0.###},{5:0.###}) facingLen={6:0.####} runtime={7:0.##}",
                path, d.sceneId, d.buildId, d.position.x, d.position.y, d.position.z,
                Mathf.Sqrt(d.facing.x * d.facing.x + d.facing.z * d.facing.z), d.runtimeSeconds));
            EditorApplication.Exit(0);
        }
    }
}
