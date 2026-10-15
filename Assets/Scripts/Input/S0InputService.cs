using System;
using Aqua.Core;
using Aqua.Data;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Input
{
    public sealed class S0InputService : MonoBehaviour, IInputService
    {
        [SerializeField] private InputActionAsset actionsAsset;
        private InputActionMap actionMap;
        private InputAction moveAction;
        private InputAction aimAction;
        private InputAction interactAction;
        private InputAction primaryAction;
        private InputAction dodgeAction;
        private InputAction inventoryAction;
        private InputAction buildAction;
        private InputAction buildRotateAction;
        private InputAction buildNextAction;
        private InputAction buildRemoveAction;
        private InputAction pauseAction;
        private InputAction weaponAction;
        private InputAction foodAction, waterAction, medicineAction;
        private bool worldInputEnabled = true;
        private bool applicationFocused = true;
        /// <summary>
        /// Automated acceptance fixtures can run without window focus. When set,
        /// the service treats itself as focused so injected devices reach actions.
        /// It is opt-in and never changed during normal play.
        /// </summary>
        public static bool ForceFocusedForTest;
        public static void SetForceFocusedForTest(bool value)
        {
            ForceFocusedForTest = value;
            if (Instance != null && value) Instance.applicationFocused = true;
        }
        private bool requireMoveRelease;
        private bool awakeCompleted;
        private bool deviceChangeSubscribed;
        private InputDeviceKind lastDevice = InputDeviceKind.KeyboardMouse;

        public static S0InputService Instance { get; private set; }
        public bool IsReady => actionMap != null && moveAction != null && aimAction != null &&
                               interactAction != null && primaryAction != null && dodgeAction != null &&
                               inventoryAction != null && buildAction != null && pauseAction != null;
        public InputActionAsset ActionsAsset => actionsAsset;
        public int RequestedWeaponSlot => weaponAction?.activeControl?.name switch
        {
            "1" => 1,
            "2" => 2,
            _ => 0
        };
        public Vector2 Move
        {
            get
            {
                if (!IsReady || !applicationFocused)
                    return Vector2.zero;

                var menuState = S0WorldState.Current == GameStateId.Title || S0WorldState.Current == GameStateId.PauseMenu;
                if (!worldInputEnabled && !menuState)
                    return Vector2.zero;

                var value = Vector2.ClampMagnitude(moveAction.ReadValue<Vector2>(), 1f);
                if (requireMoveRelease)
                {
                    if (value.sqrMagnitude < 0.0001f)
                        requireMoveRelease = false;
                    else
                        return Vector2.zero;
                }
                return value;
            }
        }

        public AimSample Aim
        {
            get
            {
                var config = S0RuntimeConfig.Current;
                if (!IsReady || config == null || !worldInputEnabled || !applicationFocused ||
                    !S0WorldState.AcceptsWorldInput)
                    return new AimSample(Vector2.zero, Vector2.zero, false, false, lastDevice);

                var value = aimAction.ReadValue<Vector2>();
                if (aimAction.activeControl?.device is Gamepad)
                {
                    var hasStick = value.sqrMagnitude >= config.stickDeadZone * config.stickDeadZone;
                    return new AimSample(Vector2.zero, value, false, hasStick, InputDeviceKind.Gamepad);
                }

                if (aimAction.activeControl?.device is Mouse && Mouse.current != null)
                {
                    var insideWindow = value.x >= 0f && value.x < Screen.width && value.y >= 0f && value.y < Screen.height;
                    return new AimSample(value, Vector2.zero, insideWindow, false, InputDeviceKind.KeyboardMouse);
                }

                return new AimSample(Vector2.zero, Vector2.zero, false, false, lastDevice);
            }
        }

        public InputDeviceKind Device => lastDevice;
        // Menu pointer coordinates remain available while gameplay aim is suppressed.
        public Vector2 PointerPosition => applicationFocused && Mouse.current != null
            ? Mouse.current.position.ReadValue() : Vector2.zero;
        public bool PrimaryActionFromPointer => primaryAction?.WasPressedThisFrame() == true &&
                                                primaryAction.activeControl?.device is Mouse;
        public event Action<InputActionId, InputDeviceKind> ActionObserved;

        public void ConfigureActionsAsset(InputActionAsset asset)
        {
            if (actionsAsset == asset && (actionMap != null || !Application.isPlaying))
                return;

            DisposeActionMap();
            actionsAsset = asset;
            if (Application.isPlaying && awakeCompleted && isActiveAndEnabled)
                InitializeActions();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            awakeCompleted = true;
            InitializeActions();
        }

        private void OnEnable()
        {
            EnableActionMap();
        }

        private void OnDisable()
        {
            if (deviceChangeSubscribed)
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                deviceChangeSubscribed = false;
            }
            actionMap?.Disable();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            DisposeActionMap();
        }

        private void InitializeActions()
        {
            if (actionMap != null)
                return;

            if (actionsAsset == null)
                return;

            var sourceMap = actionsAsset.FindActionMap("S0", false);
            if (sourceMap == null)
            {
                Debug.LogError("S0 input disabled: action map 'S0' is missing.", this);
                return;
            }

            actionMap = sourceMap.Clone();
            moveAction = actionMap.FindAction("Move", false);
            aimAction = actionMap.FindAction("Aim", false);
            interactAction = actionMap.FindAction("Interact", false);
            primaryAction = actionMap.FindAction("PrimaryAction", false);
            dodgeAction = actionMap.FindAction("Dodge", false);
            inventoryAction = actionMap.FindAction("Inventory", false);
            buildAction = actionMap.FindAction("Build", false);
            buildRotateAction = actionMap.FindAction("BuildRotate", false);
            buildNextAction = actionMap.FindAction("BuildNext", false);
            buildRemoveAction = actionMap.FindAction("BuildRemove", false);
            pauseAction = actionMap.FindAction("Pause", false);
            weaponAction = actionMap.FindAction("Weapon", false);
            foodAction = actionMap.FindAction("UseFood", false);
            waterAction = actionMap.FindAction("UseWater", false);
            medicineAction = actionMap.FindAction("UseMedicine", false);

            if (moveAction == null || aimAction == null || interactAction == null || primaryAction == null ||
                dodgeAction == null || inventoryAction == null || buildAction == null || pauseAction == null)
            {
                Debug.LogError("S0 input disabled: one or more frozen S0 actions are missing.", this);
                DisposeActionMap();
                return;
            }

            actionMap.actionTriggered += OnActionTriggered;
            EnableActionMap();
        }

        private void EnableActionMap()
        {
            if (actionMap == null || !isActiveAndEnabled)
                return;

            actionMap.Enable();
            if (!deviceChangeSubscribed)
            {
                InputSystem.onDeviceChange += OnDeviceChange;
                deviceChangeSubscribed = true;
            }
        }

        private void DisposeActionMap()
        {
            if (deviceChangeSubscribed)
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                deviceChangeSubscribed = false;
            }
            if (actionMap == null)
                return;

            actionMap.actionTriggered -= OnActionTriggered;
            actionMap.Disable();
            actionMap.Dispose();
            actionMap = null;
            moveAction = null;
            aimAction = null;
            interactAction = null;
            primaryAction = null;
            dodgeAction = null;
            inventoryAction = null;
            buildAction = null;
            buildRotateAction = null;
            buildNextAction = null;
            buildRemoveAction = null;
            pauseAction = null;
            weaponAction = null;
        }

        private void OnActionTriggered(InputAction.CallbackContext context)
        {
            if (context.phase != InputActionPhase.Started && context.phase != InputActionPhase.Performed)
                return;

            lastDevice = context.control?.device is Gamepad ? InputDeviceKind.Gamepad : InputDeviceKind.KeyboardMouse;
            ActionObserved?.Invoke(ToActionId(context.action), lastDevice);
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Disconnected && change != InputDeviceChange.Removed)
                return;

            if (device is Gamepad)
            {
                moveAction?.Reset();
                aimAction?.Reset();
                if (lastDevice == InputDeviceKind.Gamepad)
                    lastDevice = InputDeviceKind.Unknown;
                requireMoveRelease = true;
            }
        }

        private static InputActionId ToActionId(InputAction action)
        {
            return action.name switch
            {
                "Move" => InputActionId.Move,
                "Aim" => InputActionId.Aim,
                "Interact" => InputActionId.Interact,
                "PrimaryAction" => InputActionId.PrimaryAction,
                "Dodge" => InputActionId.Dodge,
                "Inventory" => InputActionId.Inventory,
                "Build" => InputActionId.Build,
                "BuildRotate" => InputActionId.BuildRotate,
                "BuildNext" => InputActionId.BuildNext,
                "BuildRemove" => InputActionId.BuildRemove,
                "Pause" => InputActionId.Pause,
                "Weapon" => InputActionId.Weapon,
                "UseFood" => InputActionId.UseFood,
                "UseWater" => InputActionId.UseWater,
                "UseMedicine" => InputActionId.UseMedicine,
                _ => InputActionId.Move
            };
        }

        private bool CanReadAction(InputActionId action)
        {
            if (!applicationFocused)
                return false;
            if (worldInputEnabled || action == InputActionId.Pause)
                return true;

            var menuState = S0WorldState.Current == GameStateId.Title || S0WorldState.Current == GameStateId.PauseMenu;
            return menuState && (action == InputActionId.Move || action == InputActionId.Interact ||
                                 action == InputActionId.PrimaryAction);
        }

        public bool WasPressed(InputActionId action) => CanReadAction(action) && GetAction(action)?.WasPressedThisFrame() == true;
        public bool IsHeld(InputActionId action) => CanReadAction(action) && GetAction(action)?.IsPressed() == true;
        public bool WasReleased(InputActionId action) => CanReadAction(action) && GetAction(action)?.WasReleasedThisFrame() == true;

        public void SetWorldInputEnabled(bool enabled)
        {
            worldInputEnabled = enabled;
            if (!enabled)
            {
                moveAction?.Reset();
                requireMoveRelease = true;
            }
        }

        private InputAction GetAction(InputActionId action)
        {
            return action switch
            {
                InputActionId.Move => moveAction,
                InputActionId.Aim => aimAction,
                InputActionId.Interact => interactAction,
                InputActionId.PrimaryAction => primaryAction,
                InputActionId.Dodge => dodgeAction,
                InputActionId.Inventory => inventoryAction,
                InputActionId.Build => buildAction,
                InputActionId.BuildRotate => buildRotateAction,
                InputActionId.BuildNext => buildNextAction,
                InputActionId.BuildRemove => buildRemoveAction,
                InputActionId.Pause => pauseAction,
                InputActionId.Weapon => weaponAction,
                InputActionId.UseFood => foodAction,
                InputActionId.UseWater => waterAction,
                InputActionId.UseMedicine => medicineAction,
                _ => null
            };
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (ForceFocusedForTest) hasFocus = true;
            applicationFocused = hasFocus;
            if (!hasFocus)
            {
                moveAction?.Reset();
                aimAction?.Reset();
                requireMoveRelease = true;
            }
        }
    }
}
