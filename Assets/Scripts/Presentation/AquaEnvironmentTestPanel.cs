using System;
using Aqua.Input;
using Aqua.Core;
using Aqua.S1;
using Aqua.S2;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Presentation
{
    public enum AquaTimePreset { Morning, Day, Dusk, Night }

    /// <summary>
    /// Explicit manual acceptance tools, independent of the frozen gameplay action map.
    /// Changes the existing session clock/weather through their public APIs; speed is never saved.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(S2GameplayController))]
    public sealed class AquaEnvironmentTestPanel : AquaCanvasHud
    {
        private S1GameManager manager;
        private S2GameplayController controller;
        private S1ClockRuntime clock;
        private InputAction toggleAction;
        private InputAction pauseRateAction;
        private InputAction normalRateAction;
        private InputAction fastRateAction;
        private InputAction veryFastRateAction;
        private InputAction normalMoveAction;
        private InputAction fastMoveAction;
        private Func<bool> pointerBlock;
        private bool open;
        private bool focused = true;
        private int consumedClickFrame = -1;
        private static readonly string[] ControlLabels =
            { "暂停时钟", "正常", "5倍", "20倍", "清晨定格", "白天定格", "黄昏定格", "夜晚定格", "晴天", "暴雨预警", "暴雨" };

        protected override int CanvasSortingOrder => 60;
        protected override string PrewarmGlyphs =>
            "环境验收昼夜时钟暂停正常倍清晨白天黄昏夜晚定格晴预警暴雨关闭第日当前天气剩余秒仅移动战斗生产按原速推进切换会影响本局保存记录刻读档新恢复收起加资源补满会话与／（）·：；、。";

        private bool RuntimeReady => isActiveAndEnabled && controller != null && controller.HudReady && manager != null && clock != null;
        private bool Visible => RuntimeReady && manager.CanAct && !manager.InventoryPanelOpen;

        public bool IsOpen => open;
        public Rect ToggleRect => AquaHudLayout.InspectionToggle;
        public Rect PanelRect => AquaHudLayout.InspectionPanel;
        public Rect ResourceButtonRect => new Rect(PanelRect.x + 12f, PanelRect.y + 246f, PanelRect.width - 24f, 30f);
        public Rect NormalMoveRect => new Rect(PanelRect.x + 12f, PanelRect.y + 208f, (PanelRect.width - 30f) * .5f, 30f);
        public Rect FastMoveRect => new Rect(NormalMoveRect.xMax + 6f, NormalMoveRect.y, NormalMoveRect.width, 30f);

        public bool SetOpen(bool value)
        {
            if (value && !Visible) return false;
            open = value;
            if (value) S1GameManager.RegisterPanelCloser(CloseTopmostPanel);
            else S1GameManager.UnregisterPanelCloser(CloseTopmostPanel);
            return true;
        }

        public bool SetClockRate(float rate)
        {
            if (!Visible || clock == null) return false;
            clock.SetInspectionRate(rate);
            return true;
        }

        public bool SetTimePreset(AquaTimePreset preset)
        {
            if (!Visible || clock == null) return false;
            switch (preset)
            {
                case AquaTimePreset.Morning: SetPhase(0.06f, false); break;
                case AquaTimePreset.Day: SetPhase(0.50f, false); break;
                case AquaTimePreset.Dusk: SetPhase(0.96f, false); break;
                case AquaTimePreset.Night: SetPhase(0.50f, true); break;
                default: return false;
            }
            return true;
        }

        public bool SetWeatherPreset(S2WeatherPhase phase)
        {
            if (!Visible || clock == null) return false;
            var weather = S2ConfigRuntime.Current.weather;
            switch (phase)
            {
                case S2WeatherPhase.Clear: controller.Weather.RestorePhase(phase, weather.firstRainEarliest); break;
                case S2WeatherPhase.Warning: controller.Weather.RestorePhase(phase, weather.warnSeconds); break;
                case S2WeatherPhase.Rain: controller.Weather.RestorePhase(phase, weather.rainDurationMax); break;
                default: return false;
            }
            return true;
        }

        protected override void OnReady()
        {
            controller = GetComponent<S2GameplayController>();
            manager = FindFirstObjectByType<S1GameManager>();
            clock = manager?.Clock as S1ClockRuntime;
            // This binding belongs to a test tool, not to the gameplay action-map contract.
            toggleAction = new InputAction("EnvironmentInspection", InputActionType.Button, "<Keyboard>/f6");
            pauseRateAction = new InputAction("EnvironmentInspectionPause", InputActionType.Button, "<Keyboard>/f7");
            normalRateAction = new InputAction("EnvironmentInspectionNormal", InputActionType.Button, "<Keyboard>/f8");
            fastRateAction = new InputAction("EnvironmentInspectionFast", InputActionType.Button, "<Keyboard>/f9");
            veryFastRateAction = new InputAction("EnvironmentInspectionVeryFast", InputActionType.Button, "<Keyboard>/f10");
            normalMoveAction = new InputAction("EnvironmentInspectionNormalMove", InputActionType.Button, "<Keyboard>/f11");
            fastMoveAction = new InputAction("EnvironmentInspectionFastMove", InputActionType.Button, "<Keyboard>/f12");
            toggleAction.Enable();
            pauseRateAction.Enable(); normalRateAction.Enable(); fastRateAction.Enable(); veryFastRateAction.Enable();
            normalMoveAction.Enable(); fastMoveAction.Enable();
            pointerBlock = BlocksWorldPointer;
            InstallPointerGate();
        }

        protected override void OnTeardown()
        {
            toggleAction?.Dispose();
            pauseRateAction?.Dispose(); normalRateAction?.Dispose(); fastRateAction?.Dispose(); veryFastRateAction?.Dispose();
            normalMoveAction?.Dispose(); fastMoveAction?.Dispose();
            S1GameManager.UnregisterPointerBlocker(pointerBlock);
            S1GameManager.UnregisterPanelCloser(CloseTopmostPanel);
            clock?.SetInspectionRate(1f);
            if (manager != null) manager.DebugMovementMultiplier = 1f;
        }

        private bool CloseTopmostPanel()
        {
            if (!open) return false;
            open = false;
            consumedClickFrame = Time.frameCount;
            return true;
        }

        private void OnApplicationFocus(bool value) => focused = value;

        protected override void OnEnable()
        {
            base.OnEnable();
            toggleAction?.Enable();
            pauseRateAction?.Enable(); normalRateAction?.Enable(); fastRateAction?.Enable(); veryFastRateAction?.Enable();
            normalMoveAction?.Enable(); fastMoveAction?.Enable();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            toggleAction?.Disable();
            pauseRateAction?.Disable(); normalRateAction?.Disable(); fastRateAction?.Disable(); veryFastRateAction?.Disable();
            normalMoveAction?.Disable(); fastMoveAction?.Disable();
            clock?.SetInspectionRate(1f);
            if (manager != null) manager.DebugMovementMultiplier = 1f;
            open = false;
        }

        private void InstallPointerGate()
        {
            // S2 can install its own gate in Start after this component's Awake.
            S1GameManager.RegisterPointerBlocker(pointerBlock);
        }

        private bool BlocksWorldPointer()
        {
            if (consumedClickFrame == Time.frameCount) return true;
            if (Visible && TryGetPointer(out var point) &&
                (ToggleRect.Contains(point) || (open && PanelRect.Contains(point)))) return true;
            return false;
        }

        private static bool TryGetPointer(out Vector2 point)
        {
            var aim = S0InputService.Instance?.Aim;
            if (aim.HasValue && aim.Value.HasScreenPosition)
            {
                point = new Vector2(aim.Value.ScreenPosition.x, Screen.height - aim.Value.ScreenPosition.y);
                return true;
            }
            point = default;
            return false;
        }

        private void Update()
        {
            InstallPointerGate();
            var currentClock = manager?.Clock as S1ClockRuntime;
            if (currentClock != clock)
            {
                clock = currentClock;
                open = false;
            }
            if (!Visible || !focused) return;
            if (toggleAction.WasPressedThisFrame()) SetOpen(!open);
            if (pauseRateAction.WasPressedThisFrame()) SetClockRate(0f);
            else if (normalRateAction.WasPressedThisFrame()) SetClockRate(1f);
            else if (fastRateAction.WasPressedThisFrame()) SetClockRate(5f);
            else if (veryFastRateAction.WasPressedThisFrame()) SetClockRate(20f);
            if (normalMoveAction.WasPressedThisFrame()) manager.DebugMovementMultiplier = 1f;
            else if (fastMoveAction.WasPressedThisFrame()) manager.DebugMovementMultiplier = 3f;
            if (S0InputService.Instance?.PrimaryActionFromPointer != true || S1GameManager.PointerActionConsumed || !TryGetPointer(out var point)) return;
            if (ToggleRect.Contains(point))
            {
                consumedClickFrame = Time.frameCount;
                SetOpen(!open);
                return;
            }
            if (!open || !PanelRect.Contains(point)) return;
            consumedClickFrame = Time.frameCount;
            if (ResourceButtonRect.Contains(point))
            {
                manager.FillResourcesForTest();
                return;
            }
            if (NormalMoveRect.Contains(point)) { manager.DebugMovementMultiplier = 1f; return; }
            if (FastMoveRect.Contains(point)) { manager.DebugMovementMultiplier = 3f; return; }
            for (var index = 0; index < 11; index++)
                if (ControlRect(index).Contains(point)) { Activate(index); break; }
        }

        public Rect ControlRect(int index)
        {
            var panel = PanelRect;
            var columns = index < 8 ? 4 : 3;
            var row = index < 4 ? 0 : index < 8 ? 1 : 2;
            var column = index < 4 ? index : index < 8 ? index - 4 : index - 8;
            var width = (panel.width - 24f - (columns - 1) * 6f) / columns;
            return new Rect(panel.x + 12f + column * (width + 6f), panel.y + 66f + row * 52f, width, 30f);
        }

        private void Activate(int index)
        {
            if (!Visible || clock == null) return;
            switch (index)
            {
                case 0: SetClockRate(0f); break;
                case 1: SetClockRate(1f); break;
                case 2: SetClockRate(5f); break;
                case 3: SetClockRate(20f); break;
                case 4: SetTimePreset(AquaTimePreset.Morning); break;
                case 5: SetTimePreset(AquaTimePreset.Day); break;
                case 6: SetTimePreset(AquaTimePreset.Dusk); break;
                case 7: SetTimePreset(AquaTimePreset.Night); break;
                case 8: SetWeatherPreset(S2WeatherPhase.Clear); break;
                case 9: SetWeatherPreset(S2WeatherPhase.Warning); break;
                case 10: SetWeatherPreset(S2WeatherPhase.Rain); break;
            }
        }

        private void SetPhase(float fraction, bool night)
        {
            var cfg = S1ConfigRuntime.Current;
            var dayStart = Math.Floor(clock.GameSeconds / cfg.gameDaySeconds) * cfg.gameDaySeconds;
            var offset = night ? cfg.daySeconds + (cfg.gameDaySeconds - cfg.daySeconds) * fraction : cfg.daySeconds * fraction;
            manager.SetGameSecondsForTest(dayStart + offset);
            clock.SetInspectionRate(0f);
        }

        protected override bool TryDraw()
        {
            if (!Visible || clock == null) return false;
            var rate = clock.InspectionRate == 0f ? "时钟暂停" : clock.InspectionRate.ToString("0") + "倍";
            Button(ToggleRect, "F6 环境验收 · " + rate);
            if (!open) return true;
            var panel = PanelRect;
            Panel(panel, new Color(0.082f, 0.129f, 0.165f, 0.97f));
            Panel(new Rect(panel.x, panel.y, panel.width, 2f), new Color(0.326f, 0.388f, 0.416f));
            Label(new Rect(panel.x + 12f, panel.y + 10f, panel.width - 24f, 24f), "环境验收 · 昼夜与天气", 17, NightColor);
            var cfg = S1ConfigRuntime.Current;
            var day = (int)(clock.GameSeconds / cfg.gameDaySeconds) + 1;
            Label(new Rect(panel.x + 12f, panel.y + 38f, panel.width - 24f, 24f),
                "第 " + day + " 日 · " + (clock.IsNight ? "夜晚" : "白天") + " · " + rate, 15, TextColor);
            for (var index = 0; index < ControlLabels.Length; index++)
            {
                var rect = ControlRect(index);
                var selected = (index == 0 && clock.InspectionRate == 0f) || (index == 1 && clock.InspectionRate == 1f) ||
                    (index == 2 && clock.InspectionRate == 5f) || (index == 3 && clock.InspectionRate == 20f) ||
                    (index == 8 && controller.Weather.Phase == S2WeatherPhase.Clear) ||
                    (index == 9 && controller.Weather.Phase == S2WeatherPhase.Warning) ||
                    (index == 10 && controller.Weather.Phase == S2WeatherPhase.Rain);
                Panel(rect, selected ? ButtonSelected : ButtonColor);
                Label(rect, ControlLabels[index], 14, selected ? NightColor : TextColor, TextAnchor.MiddleCenter);
            }
            Button(ResourceButtonRect, "测试资源补满 · 仅当前会话");
            Button(NormalMoveRect, "移动 1 倍  [F11]");
            Button(FastMoveRect, "移动 3 倍  [F12]");
            Label(new Rect(panel.x + 12f, panel.y + 282f, panel.width - 24f, 22f), "测试资源增量与移动倍率不会写入存档。", 14, TextColor);
            Label(new Rect(panel.x + 12f, panel.y + 304f, panel.width - 24f, 22f), "天气按原速推进；F6 收起；F7-F12 直切。", 14, TextColor);
            Label(new Rect(panel.x + 12f, panel.y + 326f, panel.width - 24f, 22f), "读档／新局会恢复正常时钟和移动速度。", 14, TextColor);
            return true;
        }
    }
}
