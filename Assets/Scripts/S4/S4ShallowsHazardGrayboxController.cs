using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aqua.S4
{
    /// <summary>Isolated technical harness; the test hull is NOT the production S3 boat.</summary>
    [DisallowMultipleComponent]
    public sealed class S4ShallowsHazardGrayboxController : MonoBehaviour
    {
        [SerializeField] private TextAsset hazardData;
        [SerializeField] private TextAsset regionData;
        [SerializeField] private InputActionAsset controls;
        [SerializeField] private S4GrayboxRegion region;
        [SerializeField] private CharacterController actor;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private bool previewTimings = true;
        [SerializeField] private string status = "Technical Graybox - not final art";
        private S4TideHazardDefinition definition;
        private S4RegionLifecycle lifecycle;
        private S4DamageTarget hull;
        private S4TideHazardRuntime hazard;
        private Transform entry, danger, highValue, exit;
        private InputActionAsset inputInstance;
        private InputAction move, interact, pause;
        private AudioSource alert;
        private AudioClip alertClip;
        private Font guiFont;
        private string failure;
        private bool focused = true;
        private bool ready;
        private bool requireMoveRelease;

        public S4TideHazardRuntime Hazard => hazard;
        public IS4DamageTarget Hull => hull;
        public CharacterController Actor => actor;
        public bool Paused { get; private set; }
        public bool Evacuated { get; private set; }
        public bool Ready => ready;
        public string Status => status;
        public bool PreviewTimings => previewTimings;
        public Vector3 DangerPosition => danger.position;
        public Vector3 ExitPosition => exit.position;

        public void Configure(TextAsset configuredHazardData, TextAsset configuredRegionData,
            InputActionAsset configuredControls, S4GrayboxRegion configuredRegion,
            CharacterController configuredActor, Camera configuredCamera)
        {
            hazardData = configuredHazardData; regionData = configuredRegionData;
            controls = configuredControls; region = configuredRegion;
            actor = configuredActor; viewCamera = configuredCamera;
        }

        private void Awake()
        {
            try
            {
                if (hazardData == null || regionData == null || controls == null || region == null ||
                    actor == null || viewCamera == null) throw new InvalidOperationException("Missing technical harness references.");
                definition = JsonUtility.FromJson<S4TideHazardDefinition>(hazardData.text);
                var content = JsonUtility.FromJson<S4RegionContentDatabase>(regionData.text);
                if (definition == null || content == null || S4RegionContentValidator.Validate(content).Count != 0 ||
                    definition.Validate(content).Count != 0 || region.RegionId != definition.regionId)
                    throw new InvalidOperationException("Invalid S4-003 config/content linkage.");
                var points = region.GetComponentsInChildren<S4GrayboxPoi>(true);
                entry = points.Single(point => point.NodeId == region.EntryNodeId).transform;
                danger = points.Single(point => point.NodeId == definition.dangerNodeId).transform;
                highValue = points.Single(point => point.NodeId == definition.highValueNodeId).transform;
                exit = points.Single(point => point.NodeId == definition.escapeNodeId).transform;
                // Preview only shortens the quiet/tide phases. Contact warning and damage timings remain real-time.
                if (previewTimings)
                {
                    definition.profileId += ".preview";
                    definition.normalSeconds = 12f; definition.warningSeconds = 8f; definition.lowTideSeconds = 30f;
                }
                inputInstance = Instantiate(controls);
                var map = inputInstance.FindActionMap("S0", true);
                move = map.FindAction("Move", true); interact = map.FindAction("Interact", true);
                pause = map.FindAction("Pause", true);
                alert = gameObject.AddComponent<AudioSource>();
                alert.playOnAwake = false; alert.spatialBlend = 0f; alert.volume = 0.25f;
                alertClip = BuildTechnicalAlert(); alert.clip = alertClip;
                guiFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Arial" }, 16);
                ready = true;
                RestartTechnicalSession();
            }
            catch (Exception exception)
            {
                failure = exception.Message;
                Debug.LogException(exception, this);
                enabled = false;
            }
        }

        private void OnEnable() { if (inputInstance != null) inputInstance.FindActionMap("S0", true).Enable(); }
        private void OnDisable() { if (inputInstance != null) inputInstance.Disable(); }
        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (!hasFocus) requireMoveRelease = true;
        }
        private void Update()
        {
            if (!ready || !focused) return;
            if (pause.WasPressedThisFrame()) SetPaused(!Paused);
            if (Paused || Evacuated || hull.IsDead) return;
            var movement = move.ReadValue<Vector2>();
            if (requireMoveRelease)
            {
                if (movement.sqrMagnitude < 0.0001f) requireMoveRelease = false;
                else movement = Vector2.zero;
            }
            AdvanceFrame(Mathf.Min(Time.deltaTime, 0.25f), movement);
            if (interact.WasPressedThisFrame()) TryEvacuate();
        }

        public void SetPaused(bool value)
        {
            if (Paused != value) requireMoveRelease = true;
            Paused = value;
        }

        public void RestartTechnicalSession()
        {
            if (!ready) return;
            // Only the isolated test hull is reset; no player save/inventory or production service is touched.
            lifecycle = new S4RegionLifecycle();
            lifecycle.BeginLoad(definition.regionId); lifecycle.CompleteLoad(definition.regionId);
            lifecycle.Activate(definition.regionId);
            hull = new S4DamageTarget("s4.tech.shallows.hull", definition.testHullHealth);
            hazard = new S4TideHazardRuntime(definition, lifecycle, hull);
            Paused = false; Evacuated = false; requireMoveRelease = true;
            var wasEnabled = actor.enabled;
            actor.enabled = false;
            actor.transform.position = new Vector3(entry.position.x, 0.12f, entry.position.z - 1.5f);
            actor.enabled = wasEnabled;
            Physics.SyncTransforms();
        }

        public void AdvanceFrame(float deltaSeconds, Vector2 input)
        {
            if (!ready || !focused || Paused || Evacuated || hull.IsDead) return;
            if (float.IsNaN(deltaSeconds) || float.IsInfinity(deltaSeconds) || deltaSeconds < 0f ||
                deltaSeconds > S4TideHazardRuntime.MaxStepSeconds || float.IsNaN(input.x) || float.IsNaN(input.y) ||
                float.IsInfinity(input.x) || float.IsInfinity(input.y)) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            var beforePhase = hazard.Phase;
            var beforeContact = hazard.ContactWarningSeconds;
            var cameraForward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up).normalized;
            var cameraRight = Vector3.ProjectOnPlane(viewCamera.transform.right, Vector3.up).normalized;
            input = Vector2.ClampMagnitude(input, 1f);
            var direction = cameraRight * input.x + cameraForward * input.y;
            actor.Move(direction * (definition.baseMoveSpeed * hazard.MovementMultiplier * deltaSeconds) +
                Vector3.down * (2f * deltaSeconds));
            // Bounds retain the external safe route instead of trapping a grounded hull in the danger circle.
            var position = actor.transform.position;
            var bounded = new Vector3(Mathf.Clamp(position.x, -10f, 10f), position.y, Mathf.Clamp(position.z, -7.8f, 7.8f));
            actor.Move(bounded - position);
            var exposed = HorizontalDistance(actor.transform.position, danger.position) <= definition.dangerRadius ||
                HorizontalDistance(actor.transform.position, highValue.position) <= definition.dangerRadius;
            if (!hazard.TryAdvance(deltaSeconds, exposed, out var error)) Debug.LogError(error, this);
            if (alert != null && (beforePhase != hazard.Phase && hazard.Phase != S4TidePhase.Normal ||
                beforeContact == 0d && hazard.ContactWarningSeconds > 0d)) alert.PlayOneShot(alertClip);
        }

        public bool TryEvacuate()
        {
            if (!ready || Paused || Evacuated || hull.IsDead ||
                HorizontalDistance(actor.transform.position, exit.position) > 1.8f) return false;
            var transition = lifecycle.Hibernate(definition.regionId);
            if (!transition.Succeeded) return false;
            Evacuated = true;
            return true;
        }

        private void OnGUI()
        {
            var style = new GUIStyle(GUI.skin.label) { font = guiFont, fontSize = 16, wordWrap = true };
            GUI.Box(new Rect(10, 10, Math.Min(490, Screen.width - 20), 245), GUIContent.none);
            GUILayout.BeginArea(new Rect(22, 18, Math.Min(465, Screen.width - 40), 228));
            GUILayout.Label("S4-003 潮差搁浅 | TECHNICAL GRAYBOX - NOT FINAL ART", style);
            if (!ready) { GUILayout.Label(failure ?? "等待初始化", style); GUILayout.EndArea(); return; }
            GUILayout.Label(previewTimings ? "快速演示：正常12秒 / 预警8秒 / 低潮30秒（不是探索计时）" :
                "基线：正常300秒 / 预警60秒 / 低潮90秒", style);
            GUILayout.Label($"状态 {hazard.Phase}  下一阶段 {hazard.SecondsUntilPhaseChange:F1}s  测试船壳 {hull.Health:F0}/{hull.MaxHealth:F0}", style);
            style.normal.textColor = hazard.Phase == S4TidePhase.Normal ? Color.white : new Color(1f, 0.65f, 0.3f);
            var message = hull.IsDead ? "测试船壳损毁：失败已结算，无掉落/存档改写。" : Evacuated ? "已撤离，区域休眠；本次测试结束。" :
                hazard.ContactWarningSeconds > 0 ? $"浅水接触预警 {hazard.ContactWarningSeconds:F1}s：立即驶离红圈！" :
                hazard.Phase == S4TidePhase.Warning || hazard.Phase == S4TidePhase.LowTide ? "潮位下降：避开红圈，沿青色外圈撤离；搁浅仍可移动。" :
                "WASD/方向键/左摇杆移动。红圈为浅水危险区，青线为安全撤离路线。";
            GUILayout.Label(message, style);
            GUILayout.Label($"撤离口：{definition.escapeNodeId}  距离 {HorizontalDistance(actor.transform.position, exit.position):F1}m（靠近按 E / 交互键）", style);
            var buttonStyle = new GUIStyle(GUI.skin.button) { font = guiFont, fontSize = 14 };
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Paused ? "继续技术演示" : "暂停技术演示", buttonStyle)) SetPaused(!Paused);
            if (GUILayout.Button("重开测试船壳（不读写存档）", buttonStyle)) RestartTechnicalSession();
            GUILayout.EndHorizontal(); GUILayout.EndArea();
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
        private static AudioClip BuildTechnicalAlert()
        {
            const int sampleRate = 8000;
            var samples = new float[1600];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = 0.2f * Mathf.Sin(2f * Mathf.PI * 660f * i / sampleRate) * Mathf.Sin(Mathf.PI * i / samples.Length);
            var clip = AudioClip.Create("S4_TECH_WARNING_not_final_audio", samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
        private void OnDestroy()
        {
            if (inputInstance != null) { inputInstance.Disable(); Destroy(inputInstance); }
            if (alertClip != null) Destroy(alertClip);
            if (guiFont != null) Destroy(guiFont);
        }
    }
}
