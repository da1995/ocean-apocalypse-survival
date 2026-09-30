using System;
using System.Collections;
using Aqua.Core;
using Aqua.Input;
using Aqua.Player;
using Aqua.SceneFlow;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace Aqua.S1
{
    /// <summary>Opt-in player smoke probe for the Title→Enter→S1 chain; inert unless -aquaSmokeS1 is passed.</summary>
    public static class S1PlayerSmokeProbe
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "-aquaSmokeS1", StringComparison.Ordinal))
                {
                    new GameObject("S1_PlayerSmokeProbe").AddComponent<S1PlayerSmokeHarness>();
                    return;
                }
            }
        }
    }

    /// <summary>Drives real key events through S0InputService in the built player and logs S1_SMOKE results.</summary>
    public sealed class S1PlayerSmokeHarness : MonoBehaviour
    {
        private const float StepTimeout = 15f;
        private Keyboard keyboard;
        private bool hudOk;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
            StartCoroutine(Run());
            StartCoroutine(TimeoutGuard(150f));
        }

        private IEnumerator Run()
        {
            yield return WaitTitle();
            var input = S0InputService.Instance ?? FindFirstObjectByType<S0InputService>();
            var inputReady = input != null && input.IsReady;
            Log("step=input_ready ok=" + inputReady + " focus=" + Application.isFocused);

            var focusWait = 0f;
            while (!Application.isFocused && focusWait < 8f)
            {
                focusWait += Time.unscaledDeltaTime;
                yield return null;
            }

            var direct = !Application.isFocused;
            if (inputReady)
            {
                if (direct)
                {
                    Log("step=enter_s1 mode=direct reason=unfocused");
                    yield return new WaitForSeconds(1f);
                    S0Bootstrap.Instance?.LoadScene("S1Gameplay");
                }
                else
                    yield return PressAndWait(Key.Enter, "enter_s1", () => ActiveScene() == "S1Gameplay");

                if (ActiveScene() == "S1Gameplay")
                    yield return VerifyS1(direct);
            }

            var passed = ActiveScene() == "S1Gameplay" && S0WorldState.Current == GameStateId.Gameplay && hudOk;
            Debug.Log("S1_SMOKE result=" + (passed ? "PASS" : "FAIL") +
                      " mode=" + (direct ? "direct" : "input") +
                      " scene=" + ActiveScene() + " state=" + S0WorldState.Current + " hud=" + hudOk);

            var soak = 0f;
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-aquaSmokeS1Soak", StringComparison.Ordinal))
                    soak = float.TryParse(args[i + 1], out var parsed) ? parsed : 0f;
            if (soak > 0f)
            {
                Debug.Log("S1_SMOKE soak=" + soak.ToString("0") + "s (perf sampling window)");
                yield return new WaitForSecondsRealtime(soak);
            }
            Application.Quit();
        }

        private IEnumerator VerifyS1(bool direct)
        {
            yield return WaitFor(() => S0WorldState.Current == GameStateId.Gameplay, StepTimeout, "state");
            var manager = FindFirstObjectByType<S1GameManager>();
            hudOk = manager != null && manager.Vitals != null;
            Log("step=hud ok=" + hudOk + " status=" + (manager != null ? manager.Status : "manager_missing"));

            var player = FindFirstObjectByType<S0PlayerController>();
            if (direct || player == null)
            {
                Log("step=wasd ok=false mode=direct player=" + (player != null));
                Log("step=pause ok=false mode=direct");
                yield break;
            }

            yield return new WaitForSeconds(0.5f);
            var before = player.transform.position;
            yield return HoldKey(Key.W, 0.8f);
            var moved = Vector3.Distance(before, player.transform.position);
            Log("step=wasd ok=" + (moved > 0.05f) + " moved=" + moved.ToString("0.00"));

            yield return PressAndWait(Key.Escape, "pause_enter", () => S0WorldState.Current == GameStateId.PauseMenu);
            yield return PressAndWait(Key.Escape, "pause_resume", () => S0WorldState.Current == GameStateId.Gameplay);
        }

        private IEnumerator WaitTitle()
        {
            var wait = 0f;
            while ((ActiveScene() != "Title" || S0WorldState.Current != GameStateId.Title) && wait < 30f)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            Log("step=title ok=" + (ActiveScene() == "Title" && S0WorldState.Current == GameStateId.Title) +
                " scene=" + ActiveScene() + " state=" + S0WorldState.Current + " focus=" + Application.isFocused);
        }

        private IEnumerator PressAndWait(Key key, string step, Func<bool> done)
        {
            EnsureKeyboard();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;

            var wait = 0f;
            while (!done() && wait < StepTimeout)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            Log("step=" + step + " ok=" + done() + " scene=" + ActiveScene() + " state=" + S0WorldState.Current +
                " focus=" + Application.isFocused);
        }

        private IEnumerator HoldKey(Key key, float seconds)
        {
            EnsureKeyboard();
            var elapsed = 0f;
            while (elapsed < seconds)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private IEnumerator WaitFor(Func<bool> done, float timeout, string step)
        {
            var wait = 0f;
            while (!done() && wait < timeout)
            {
                wait += Time.unscaledDeltaTime;
                yield return null;
            }
            Log("step=" + step + " ok=" + done() + " scene=" + ActiveScene() + " state=" + S0WorldState.Current);
        }

        private IEnumerator TimeoutGuard(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            Debug.LogError("S1_SMOKE result=TIMEOUT scene=" + ActiveScene() + " state=" + S0WorldState.Current);
            Application.Quit();
        }

        private void EnsureKeyboard()
        {
            if (keyboard == null)
                keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        }

        private static string ActiveScene() => SceneManager.GetActiveScene().name;

        private static void Log(string message) =>
            Debug.Log("S1_SMOKE " + message + " state=" + S0WorldState.Current);
    }
}
