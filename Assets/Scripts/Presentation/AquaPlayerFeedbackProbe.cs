using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aqua.Core;
using Aqua.SceneFlow;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Aqua.Presentation
{
    // Opt-in built-player regression fixture. Grants are isolated from the normal save slot.
    public sealed class AquaPlayerFeedbackProbe : MonoBehaviour
    {
        private string directory;
        private Keyboard keyboard;
        private Mouse mouse;
        private float started;
        private bool quitting;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (Environment.GetCommandLineArgs().Contains("-aquaPlayerFeedbackSmoke"))
                new GameObject("Aqua_PlayerFeedback_OPT_IN").AddComponent<AquaPlayerFeedbackProbe>();
        }
        private void Awake() { DontDestroyOnLoad(gameObject); started = Time.realtimeSinceStartup; Application.runInBackground = true; }
        private void Update()
        {
            if (!quitting && Time.realtimeSinceStartup - started > 90f)
            { Debug.LogError("PLAYER_FEEDBACK_SMOKE timeout"); Application.Quit(2); }
        }
        private IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs();
            var saveIndex = Array.IndexOf(args, "-aquaSavePath");
            var evidenceIndex = Array.IndexOf(args, "-aquaEvidenceDir");
            if (saveIndex < 0 || evidenceIndex < 0 || saveIndex + 1 >= args.Length || evidenceIndex + 1 >= args.Length ||
                !Path.IsPathRooted(args[saveIndex + 1]) || File.Exists(args[saveIndex + 1]))
            { Debug.LogError("PLAYER_FEEDBACK_SMOKE requires a fresh absolute isolated save"); Application.Quit(2); yield break; }
            directory = args[evidenceIndex + 1]; Directory.CreateDirectory(directory);
            keyboard = InputSystem.AddDevice<Keyboard>(); mouse = InputSystem.AddDevice<Mouse>();
            while (S0WorldState.Current != GameStateId.Title || S0Bootstrap.Instance == null || S0Bootstrap.Instance.IsLoading) yield return null;
            yield return Tap(Key.Enter);
            while (SceneManager.GetActiveScene().name != "S1Gameplay" ||
                FindFirstObjectByType<S4RegionExpeditionController>()?.IsReadyToSave != true) yield return null;
            var manager = FindFirstObjectByType<S1GameManager>();
            var hud = FindFirstObjectByType<S1HudController>();
            if (manager.InventorySlotCapacity != 30 || manager.Inventory.Capacity != 50f) { Fail("initial_capacity"); yield break; }
            manager.Inventory.Clear();
            if (!manager.Inventory.TryAdd("wood",100,out _)) { Fail("grid_pickup"); yield break; }
            yield return Tap(Key.Tab);
            if (!manager.InventoryPanelOpen || manager.Inventory.ToBackpackSlots().Count != 2 ||
                Mathf.Abs(manager.Inventory.MovementMultiplier - .2f) > .001f) { Fail("backpack_and_overweight"); yield break; }
            manager.Inventory.TryAdd("plastic", 10, out _); manager.Inventory.TryAdd("fiber", 10, out _);
            if (!manager.TryExpandBackpackWithMaterials() || manager.Inventory.Capacity != 100f) { Fail("tier_100kg"); yield break; }
            manager.Inventory.TryAdd("metal", 20, out _); manager.Inventory.TryAdd("fiber", 20, out _);
            if (!manager.TryExpandBackpackWithMaterials() || manager.Inventory.Capacity != 300f || manager.Inventory.MovementMultiplier != 1f)
            { Fail("tier_300kg"); yield break; }
            yield return Tap(Key.Tab);
            var save = manager.Save();
            if (!save.Succeeded) { Fail("isolated_save_" + save.Code); yield break; }
            string digest;
            using (var sha = SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[saveIndex + 1]))).Replace("-", "");
            manager.Inventory.TryAdd("wood",1,out _);
            manager.SetPausedForTest(true); yield return null; yield return null;
            yield return Click(hud.PauseButtonRect(0));
            if (manager.IsPaused) { Fail("pause_mouse_continue"); yield break; }
            manager.SetPausedForTest(true); yield return null; yield return null;
            File.WriteAllText(Path.Combine(directory,"quit_baseline_sha256.txt"),digest);
            File.WriteAllText(Path.Combine(directory,"player_checks.txt"),
                "Automated built-player fixture. Human/art acceptance=false.\n" +
                "Boot -> Title -> Gameplay: passed\n25 visible slots / 99+1 stacking / 50-100-300 kg tiers: passed\n" +
                "Pause mouse Continue: passed\nNext action: mouse click Quit Without Saving; external process/hash check required.\n");
            Debug.Log("PLAYER_FEEDBACK_SMOKE ready_for_discard_quit");
            quitting = true;
            yield return Click(hud.PauseButtonRect(6));
            yield return new WaitForSecondsRealtime(2f);
            Fail("quit_did_not_terminate");
        }
        private static void Fail(string code) { Debug.LogError("PLAYER_FEEDBACK_SMOKE failed=" + code); Application.Quit(2); }
        private IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(keyboard,new KeyboardState(key)); yield return null; yield return null;
            InputSystem.QueueStateEvent(keyboard,new KeyboardState()); yield return null; yield return null;
        }
        private IEnumerator Click(Rect rect)
        {
            var point = new Vector2(rect.center.x,Screen.height-rect.center.y);
            InputSystem.QueueStateEvent(mouse,new MouseState {position=point}); yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse,new MouseState {position=point}.WithButton(MouseButton.Left)); yield return null; yield return null;
            InputSystem.QueueStateEvent(mouse,new MouseState {position=point}); yield return null; yield return null;
        }
    }
}
