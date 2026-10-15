using System;
using UnityEngine;

namespace Aqua.Core
{
    public enum GameStateId { Boot, Title, Loading, Gameplay, PauseMenu, Error }
    public enum InputActionId { Move, Aim, Interact, PrimaryAction, Dodge, Inventory, Build, BuildRotate, BuildNext, BuildRemove, Pause, Weapon, UseFood, UseWater, UseMedicine }
    public enum InputDeviceKind { Unknown, KeyboardMouse, Gamepad }
    public enum ErrorCode
    {
        OK,
        INPUT_IGNORED_STATE,
        TARGET_NONE,
        TARGET_OUT_OF_RANGE,
        TARGET_UNAVAILABLE,
        SCENE_LOAD_FAILED,
        SAVE_REJECTED,
        SAVE_CORRUPT,
        SAVE_VERSION_UNSUPPORTED,
        FOCUS_LOST
    }

    public readonly struct AimSample
    {
        public readonly Vector2 ScreenPosition;
        public readonly Vector2 StickDirection;
        public readonly bool HasScreenPosition;
        public readonly bool HasStickDirection;
        public readonly InputDeviceKind Device;

        public AimSample(Vector2 screenPosition, Vector2 stickDirection, bool hasScreenPosition,
            bool hasStickDirection, InputDeviceKind device)
        {
            ScreenPosition = screenPosition;
            StickDirection = stickDirection;
            HasScreenPosition = hasScreenPosition;
            HasStickDirection = hasStickDirection;
            Device = device;
        }
    }

    public readonly struct MoveResult
    {
        public readonly ErrorCode Code;
        public readonly Vector3 Position;
        public readonly bool ClampedToBoundary;

        public MoveResult(ErrorCode code, Vector3 position, bool clampedToBoundary)
        {
            Code = code;
            Position = position;
            ClampedToBoundary = clampedToBoundary;
        }
    }

    public interface IInputService
    {
        Vector2 Move { get; }
        AimSample Aim { get; }
        InputDeviceKind Device { get; }
        bool WasPressed(InputActionId action);
        bool IsHeld(InputActionId action);
        bool WasReleased(InputActionId action);
        void SetWorldInputEnabled(bool enabled);
        event Action<InputActionId, InputDeviceKind> ActionObserved;
    }

    public interface IPlayerMotor
    {
        Vector3 Position { get; }
        Vector3 Facing { get; }
        bool TryMove(Vector2 normalizedMove, float deltaTime, out MoveResult result);
        void StopImmediate();
    }

    public interface IAimProvider
    {
        Vector3 Facing { get; }
        bool HasValidAim { get; }
        void ApplyAim(AimSample sample);
    }

    public interface ICameraTarget
    {
        Transform FollowTarget { get; }
    }

    public static class S0WorldState
    {
        public static GameStateId Current = GameStateId.Gameplay;
        public static bool AcceptsWorldInput => Current == GameStateId.Gameplay;
    }
}
