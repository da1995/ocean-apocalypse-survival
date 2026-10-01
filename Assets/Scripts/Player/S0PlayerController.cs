using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using UnityEngine;

namespace Aqua.Player
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class S0PlayerController : MonoBehaviour, IPlayerMotor, IAimProvider, ICameraTarget
    {
        [SerializeField] private S0InputService input;
        [SerializeField] private Camera targetCamera;
        private CharacterController controller;
        private S0ConfigData config;
        private Vector3 velocity;
        private Vector3 facing = Vector3.forward;
        private bool hasValidAim;

        public Vector3 Position => transform.position;
        public Vector3 Facing => facing;
        public bool HasValidAim => hasValidAim;
        public Transform FollowTarget => transform;
        public bool InputSuppressed { get; set; }

        public void Configure(S0InputService inputService, Camera camera)
        {
            input = inputService;
            targetCamera = camera;
        }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            controller.radius = S0NumericConstants.CharacterRadius;
            controller.height = S0NumericConstants.CharacterHeight;
            controller.center = new Vector3(0f, S0NumericConstants.CharacterHeight * 0.5f, 0f);
            controller.minMoveDistance = 0f;
            config = S0RuntimeConfig.Current;
            if (config == null)
            {
                Debug.LogError("S0 player disabled: runtime configuration is not initialized.", this);
                enabled = false;
                return;
            }
            if (input == null)
                input = FindFirstObjectByType<S0InputService>();
            if (targetCamera == null)
                targetCamera = Camera.main;
        }

        private void Update()
        {
            if (input == null || InputSuppressed || !S0WorldState.AcceptsWorldInput)
            {
                StopImmediate();
                return;
            }

            var move = Vector2.ClampMagnitude(input.Move, 1f);
            TryMove(move, Time.deltaTime, out _);
            ApplyAim(input.Aim);
        }

        public bool TryMove(Vector2 normalizedMove, float deltaTime, out MoveResult result)
        {
            if (config == null || controller == null)
            {
                StopImmediate();
                result = new MoveResult(ErrorCode.SCENE_LOAD_FAILED, transform.position, false);
                return false;
            }
            if (InputSuppressed || !S0WorldState.AcceptsWorldInput)
            {
                StopImmediate();
                result = new MoveResult(ErrorCode.INPUT_IGNORED_STATE, transform.position, false);
                return false;
            }

            normalizedMove = Vector2.ClampMagnitude(normalizedMove, 1f);
            var desired = new Vector3(normalizedMove.x, 0f, normalizedMove.y) * config.playerMoveSpeed;
            var rate = normalizedMove.sqrMagnitude > 0.0001f ? config.playerAcceleration : config.playerDeceleration;
            velocity = Vector3.MoveTowards(velocity, desired, rate * Mathf.Max(0f, deltaTime));
            var before = transform.position;
            controller.Move(velocity * Mathf.Max(0f, deltaTime));
            var clamped = ClampPosition(transform.position);
            var wasClamped = (clamped - transform.position).sqrMagnitude > 0.000001f;
            if (wasClamped)
            {
                transform.position = clamped;
                velocity = Vector3.zero;
            }
            result = new MoveResult(ErrorCode.OK, transform.position, wasClamped);
            return (transform.position - before).sqrMagnitude > 0.0000001f || wasClamped;
        }

        public void StopImmediate()
        {
            velocity = Vector3.zero;
            if (controller != null)
                controller.Move(Vector3.zero);
        }

        public void ApplyAim(AimSample sample)
        {
            if (config == null || !S0WorldState.AcceptsWorldInput)
                return;

            if (sample.HasStickDirection && sample.StickDirection.sqrMagnitude > config.stickDeadZone * config.stickDeadZone)
            {
                SetFacing(new Vector3(sample.StickDirection.x, 0f, sample.StickDirection.y));
                return;
            }

            if (!sample.HasScreenPosition || targetCamera == null || Screen.width <= 0 || Screen.height <= 0)
                return;

            var ray = targetCamera.ScreenPointToRay(sample.ScreenPosition);
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (plane.Raycast(ray, out var distance) && distance >= 0f)
            {
                var hit = ray.GetPoint(distance);
                var direction = hit - transform.position;
                direction.y = 0f;
                if (direction.sqrMagnitude > 0.0001f)
                    SetFacing(direction);
            }
        }

        private void SetFacing(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;
            facing = direction.normalized;
            transform.forward = facing;
            hasValidAim = true;
        }

        private Vector3 ClampPosition(Vector3 value)
        {
            return new Vector3(
                Mathf.Clamp(value.x, config.minX + config.boundaryMargin, config.maxX - config.boundaryMargin),
                value.y,
                Mathf.Clamp(value.z, config.minZ + config.boundaryMargin, config.maxZ - config.boundaryMargin));
        }

        public bool SetSpawnState(Vector3 position, Vector3 restoredFacing)
        {
            if (config == null || controller == null || !IsFinite(position.x) || !IsFinite(position.y) ||
                !IsFinite(position.z) || position.x < config.minX + config.boundaryMargin - S0NumericConstants.PositionTolerance ||
                position.x > config.maxX - config.boundaryMargin + S0NumericConstants.PositionTolerance ||
                position.z < config.minZ + config.boundaryMargin - S0NumericConstants.PositionTolerance ||
                position.z > config.maxZ - config.boundaryMargin + S0NumericConstants.PositionTolerance)
                return false;

            restoredFacing.y = 0f;
            if (!IsFinite(restoredFacing.x) || !IsFinite(restoredFacing.z) || restoredFacing.sqrMagnitude < 0.0001f)
                return false;

            controller.enabled = false;
            transform.position = position;
            controller.enabled = true;
            Physics.SyncTransforms();
            velocity = Vector3.zero;
            SetFacing(restoredFacing);
            return true;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
