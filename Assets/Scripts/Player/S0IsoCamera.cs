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
        private Vector3 panOffset;
        private bool dragging;
        private Vector2 lastDragPosition;
        public Vector3 PanOffset => panOffset;
        public System.Func<bool> InterfacePointerBlocked { get; set; }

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
            // Exploration keeps the default framing and allows zooming in only;
            // zooming out would reveal unsupported playable space and break readability.
            maxDistance = config.cameraDistance;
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

            if (Mouse.current != null && S0WorldState.AcceptsWorldInput && InterfacePointerBlocked?.Invoke() != true)
            {
                var scroll = Mouse.current.scroll.ReadValue().y;
                if (scroll != 0f && !AquaHudLayout.IsHudPoint(new Vector2(Mouse.current.position.ReadValue().x, Screen.height - Mouse.current.position.ReadValue().y)))
                    distance = Mathf.Clamp(distance - Mathf.Sign(scroll) * .65f,
                        minDistance, maxDistance);

                if (Mouse.current.middleButton.wasPressedThisFrame)
                {
                    dragging = true;
                    lastDragPosition = Mouse.current.position.ReadValue();
                }
                if (!Mouse.current.middleButton.isPressed) dragging = false;
                if (dragging)
                {
                    var current = Mouse.current.position.ReadValue();
                    var plane = new Plane(Vector3.up, followTarget.position);
                    if (targetCamera != null &&
                        plane.Raycast(targetCamera.ScreenPointToRay(lastDragPosition), out var previousDistance) &&
                        plane.Raycast(targetCamera.ScreenPointToRay(current), out var currentDistance))
                        panOffset += targetCamera.ScreenPointToRay(lastDragPosition).GetPoint(previousDistance) -
                            targetCamera.ScreenPointToRay(current).GetPoint(currentDistance);
                    lastDragPosition = current;
                }
            }
            else dragging = false;

            if (targetCamera != null)
            {
                targetCamera.orthographic = true;
                targetCamera.orthographicSize = OrthographicSize;
            }

            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            var desiredPosition = followTarget.position + panOffset + rotation * Vector3.back * distance;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref followVelocity,
                S0NumericConstants.CameraFollowSmoothTime);
            transform.rotation = rotation;
        }

        public void SetTarget(Transform target) => followTarget = target;
    }
}
