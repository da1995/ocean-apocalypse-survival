using System.Linq;
using Aqua.Core;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>伏击型变异体：潜伏 → 预警前摇 → 扑击 → 短追击 → 回归潜伏（S2_ProductRules §6）。</summary>
    public sealed class S2Ambusher : MonoBehaviour
    {
        private enum State { Lurk, Windup, Pounce, Chase, ChaseWindup, Return }

        private S2AmbusherConfig cfg;
        private S1GameManager manager;
        private Vector3 anchor;
        private State state = State.Lurk;
        private float timer;
        private float contactCooldown;
        private float chaseRemaining;
        private float health;
        private bool dead;
        private Vector3 pounceDirection;
        private Renderer bodyRenderer;
        private Color baseColor;
        private MaterialPropertyBlock visualProperties;
        private Material ownedMaterial;
        private float flashRemaining;
        private float visualTime;

        public bool IsDead => dead;
        public float Health => health;
        public bool IsWindingUp => state == State.Windup || state == State.ChaseWindup;

        public void Configure(S2AmbusherConfig config, S1GameManager owner, Vector3 anchorPosition)
        {
            cfg = config;
            manager = owner;
            anchor = anchorPosition;
            health = config.hp;
            dead = false;
            state = State.Lurk;
            timer = contactCooldown = chaseRemaining = flashRemaining = visualTime = 0f;
            transform.position = anchorPosition;
            bodyRenderer = GetComponentInChildren<Renderer>();
            if (bodyRenderer != null && bodyRenderer.sharedMaterial != null)
            {
                // 接管根创建的实例材质；若来自共享资产，Unity 在此只克隆一次。
                var material = Application.isPlaying ? bodyRenderer.material : bodyRenderer.sharedMaterial;
                if (Application.isPlaying) ownedMaterial = material;
                baseColor = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.color;
                visualProperties = new MaterialPropertyBlock();
                UpdateVisual(0f);
            }
        }

        private void Update() => Tick(Time.deltaTime);

        private void OnDestroy()
        {
            if (ownedMaterial != null) Destroy(ownedMaterial);
        }

        /// <summary>运行时与回归测试共用状态推进；每次伤害都有独立前摇，结算时重验距离及遮挡。</summary>
        public void Tick(float dt)
        {
            if (dead || cfg == null || manager == null || !manager.CanAct ||
                S0WorldState.Current != GameStateId.Gameplay || manager.IsPaused || !S2CombatPhysics.ValidDelta(dt)) return;
            if (manager.IsDead) { BeginReturn(); UpdateVisual(dt); return; }
            var playerPosition = manager.Player.Position;
            var flat = playerPosition - transform.position;
            flat.y = 0f;
            var distance = flat.magnitude;

            switch (state)
            {
                case State.Lurk:
                    if (distance <= cfg.alertRadius && CanReachPlayer(transform.position, playerPosition))
                    {
                        state = State.Windup;
                        timer = cfg.windupSeconds;
                        manager.SetCombatStatus("危险 · 伏击型苏醒！");
                    }
                    break;
                case State.Windup:
                    if (distance > cfg.alertRadius) { BeginReturn(); break; }
                    timer -= dt;
                    if (timer <= 0f)
                    {
                        pounceDirection = distance > 0.01f ? flat.normalized : Vector3.forward;
                        state = State.Pounce;
                        timer = cfg.pounceSeconds;
                    }
                    break;
                case State.Pounce:
                    var start = transform.position;
                    var stepTime = Mathf.Min(dt, Mathf.Max(0f, timer));
                    Move(pounceDirection, cfg.pounceSpeed * stepTime);
                    timer -= stepTime;
                    // 用实际移动段检测接触，避免低帧率下穿过玩家而漏伤，也不打到障碍后的玩家。
                    var closest = ClosestOnSegment(start, transform.position, playerPosition);
                    if (FlatDistance(closest, playerPosition) <= cfg.contactRange && CanReachPlayer(closest, playerPosition))
                    {
                        manager.ApplyEnemyDamage(cfg.damage);
                        manager.TriggerPresentationEffect(S1PresentationEffect.SharkBiteSplash,
                            transform.position, playerPosition - transform.position);
                        BeginChase();
                    }
                    else if (timer <= 0f)
                    {
                        BeginChase();
                    }
                    break;
                case State.Chase:
                    chaseRemaining -= dt;
                    contactCooldown = Mathf.Max(0f, contactCooldown - dt);
                    if (chaseRemaining <= 0f || distance > cfg.alertRadius) { BeginReturn(); break; }
                    if (distance <= cfg.contactRange && contactCooldown <= 0f && CanReachPlayer(transform.position, playerPosition))
                    {
                        state = State.ChaseWindup;
                        timer = cfg.windupSeconds;
                        manager.SetCombatStatus("危险 · 伏击型近战前摇！");
                    }
                    else if (distance > cfg.contactRange)
                    {
                        Move(flat.normalized, Mathf.Min(cfg.chaseSpeed * dt, distance - cfg.contactRange));
                    }
                    break;
                case State.ChaseWindup:
                    chaseRemaining -= dt;
                    if (chaseRemaining <= 0f || distance > cfg.alertRadius) { BeginReturn(); break; }
                    timer -= dt;
                    if (timer <= 0f)
                    {
                        if (distance <= cfg.contactRange && CanReachPlayer(transform.position, playerPosition))
                        {
                            manager.ApplyEnemyDamage(cfg.damage);
                            manager.TriggerPresentationEffect(S1PresentationEffect.SharkBiteSplash,
                                transform.position, playerPosition - transform.position);
                        }
                        contactCooldown = cfg.windupSeconds;
                        state = State.Chase;
                    }
                    break;
                case State.Return:
                    var back = anchor - transform.position;
                    back.y = 0f;
                    if (back.magnitude <= 0.3f)
                    {
                        state = State.Lurk;
                    }
                    else
                    {
                        Move(back.normalized, Mathf.Min(back.magnitude, cfg.chaseSpeed * dt));
                    }
                    break;
            }
            UpdateVisual(dt);
        }

        private void BeginChase()
        {
            state = State.Chase;
            chaseRemaining = cfg.chaseSeconds;
            contactCooldown = cfg.windupSeconds;
        }

        private void BeginReturn()
        {
            state = State.Return;
            timer = contactCooldown = chaseRemaining = 0f;
        }

        private void Move(Vector3 direction, float distance)
        {
            if (distance <= 0f) return;
            // 不引入寻路；扫掠现有灰盒碰撞体，防止扑击/追击穿过船体和设施。
            var collider = GetComponent<Collider>();
            var origin = collider != null ? collider.bounds.center : transform.position;
            var extents = collider != null ? collider.bounds.extents : Vector3.one * 0.1f;
            var radius = Mathf.Max(0.01f, Mathf.Min(extents.x, Mathf.Min(extents.y, extents.z)) * 0.9f);
            foreach (var hit in Physics.SphereCastAll(origin, radius, direction, distance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform) || hit.collider.transform.IsChildOf(manager.Player.transform)) continue;
                if (hit.collider.GetComponentInParent<S1SalvageTarget>() != null) continue;
                distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - 0.01f));
            }
            transform.position += direction * distance;
            transform.forward = direction;
        }

        private bool CanReachPlayer(Vector3 origin, Vector3 playerPosition)
        {
            var delta = playerPosition - origin;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.0001f) return true;
            return !Physics.RaycastAll(new Ray(origin, delta.normalized), delta.magnitude,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(hit => !hit.collider.transform.IsChildOf(transform) &&
                    !hit.collider.transform.IsChildOf(manager.Player.transform) &&
                    hit.collider.GetComponentInParent<S1SalvageTarget>() == null);
        }

        private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static Vector3 ClosestOnSegment(Vector3 start, Vector3 end, Vector3 point)
        {
            var segment = end - start;
            segment.y = 0f;
            var offset = point - start;
            offset.y = 0f;
            var t = segment.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(offset, segment) / segment.sqrMagnitude) : 0f;
            return start + segment * t;
        }

        private void UpdateVisual(float dt)
        {
            visualTime += dt;
            flashRemaining = Mathf.Max(0f, flashRemaining - dt);
            if (bodyRenderer == null || visualProperties == null) return;
            var color = flashRemaining > 0f ? Color.white : IsWindingUp
                ? Color.Lerp(baseColor, Color.white, 0.35f + Mathf.PingPong(visualTime * 6f, 0.65f)) : baseColor;
            bodyRenderer.GetPropertyBlock(visualProperties);
            visualProperties.SetColor("_BaseColor", color);
            visualProperties.SetColor("_Color", color);
            bodyRenderer.SetPropertyBlock(visualProperties);
        }

        public void ApplyDamage(float amount)
        {
            if (dead || !S2CombatPhysics.Finite(amount) || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            if (health <= 0f)
            {
                dead = true;
                var ammoGranted = cfg.dropAmmo == 0 || manager.Inventory.TryAdd("ammo", cfg.dropAmmo, out _);
                var scrapGranted = cfg.dropScrap == 0 || manager.Inventory.TryAdd("enemy_scrap", cfg.dropScrap, out _);
                manager.SetCombatStatus(ammoGranted && scrapGranted
                    ? "伏击型已被击杀 · 获得弹药与废料" : "伏击型已被击杀 · 背包已满，部分掉落未收取");
                gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(gameObject);
            }
            else
            {
                if (state == State.Lurk || state == State.Return) BeginChase();
                flashRemaining = 0.08f; // 延续 S1 命中白闪时长。
                UpdateVisual(0f);
                manager.SetCombatStatus("命中伏击型 · 剩余 HP " + health.ToString("0"));
            }
        }
    }
}
