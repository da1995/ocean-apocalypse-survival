using Aqua.Core;
using Aqua.Data;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.Player
{
    public sealed class S0IsoCamera : MonoBehaviour
    {
        [SerializeField] private Transform followTarget;
        private float yaw;
        private float pitch;
        private float distance;
        private float minDistance;
        private float maxDistance;
        private float baseOrthographicSize;
        private float configuredDistance = 1f;
        private Camera targetCamera;
        private Vector3 followVelocity;

        public void Configure(Transform target) => followTarget = target;

        private void Start()
        {
            var config = S0RuntimeConfig.Current;
            if (config == null)
            {
                Debug.LogError("S0 camera disabled: runtime configuration is not initialized.", this);
                enabled = false;
                return;
            }
            yaw = config.cameraYaw;
            pitch = config.cameraPitch;
            distance = config.cameraDistance;
            minDistance = config.cameraMinDistance;
            maxDistance = config.cameraMaxDistance;
            targetCamera = GetComponent<Camera>();
            if (targetCamera != null)
            {
                // The project is 2.5D: keep the frozen S0/S1 angle while removing
                // perspective distortion. Zoom is applied through orthographic size.
                targetCamera.orthographic = true;
                configuredDistance = Mathf.Max(0.01f, config.cameraDistance);
                baseOrthographicSize = Mathf.Max(1f, configuredDistance * 0.75f);
                targetCamera.orthographicSize = OrthographicSize;
            }
            if (followTarget == null)
                followTarget = FindFirstObjectByType<S0PlayerController>()?.transform;
        }

        private float OrthographicSize => baseOrthographicSize * (distance / configuredDistance);

        private void LateUpdate()
        {
            if (followTarget == null)
                return;

            if (Mouse.current != null && S0WorldState.AcceptsWorldInput)
            {
                var scroll = Mouse.current.scroll.ReadValue().y;
                if (scroll != 0f)
                    distance = Mathf.Clamp(distance - Mathf.Sign(scroll) * S0NumericConstants.CameraZoomSpeed * Time.unscaledDeltaTime,
                        minDistance, maxDistance);
            }

            if (targetCamera != null)
            {
                targetCamera.orthographic = true;
                targetCamera.orthographicSize = OrthographicSize;
            }

            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            var desiredPosition = followTarget.position + rotation * Vector3.back * distance;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref followVelocity,
                S0NumericConstants.CameraFollowSmoothTime);
            transform.rotation = Quaternion.LookRotation(followTarget.position - transform.position, Vector3.up);
        }

        public void SetTarget(Transform target) => followTarget = target;
    }
}
