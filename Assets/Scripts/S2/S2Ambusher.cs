using Aqua.Core;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>伏击型变异体：潜伏 → 预警前摇 → 扑击 → 短追击 → 回归潜伏（S2_ProductRules §6）。</summary>
    public sealed class S2Ambusher : MonoBehaviour
    {
        private enum State { Lurk, Windup, Pounce, Chase, Return }

        private S2AmbusherConfig cfg;
        private S1GameManager manager;
        private Vector3 anchor;
        private State state = State.Lurk;
        private float timer;
        private float contactCooldown;
        private float health;
        private bool dead;
        private Vector3 pounceDirection;
        private Renderer bodyRenderer;
        private Color baseColor;

        public bool IsDead => dead;

        public void Configure(S2AmbusherConfig config, S1GameManager owner, Vector3 anchorPosition)
        {
            cfg = config;
            manager = owner;
            anchor = anchorPosition;
            health = config.hp;
            transform.position = anchorPosition;
            bodyRenderer = GetComponentInChildren<Renderer>();
            if (bodyRenderer != null) baseColor = bodyRenderer.material.color;
        }

        private void Update()
        {
            if (dead || manager == null || manager.Player == null || S0WorldState.Current != GameStateId.Gameplay || manager.IsPaused) return;
            var playerPosition = manager.Player.Position;
            var flat = playerPosition - transform.position;
            flat.y = 0f;
            var distance = flat.magnitude;

            switch (state)
            {
                case State.Lurk:
                    if (distance <= cfg.alertRadius)
                    {
                        state = State.Windup;
                        timer = cfg.windupSeconds;
                        manager.SetCombatStatus("危险 · 伏击型苏醒！");
                    }
                    break;
                case State.Windup:
                    timer -= Time.deltaTime;
                    if (bodyRenderer != null)
                        bodyRenderer.material.color = Color.Lerp(baseColor, Color.white, Mathf.PingPong(Time.time * 6f, 1f));
                    if (timer <= 0f)
                    {
                        if (bodyRenderer != null) bodyRenderer.material.color = baseColor;
                        pounceDirection = distance > 0.01f ? flat.normalized : Vector3.forward;
                        state = State.Pounce;
                        timer = cfg.pounceSeconds;
                    }
                    break;
                case State.Pounce:
                    timer -= Time.deltaTime;
                    transform.position += pounceDirection * (cfg.pounceSpeed * Time.deltaTime);
                    if (distance <= 1.3f)
                    {
                        manager.ApplyEnemyDamage(cfg.damage);
                        BeginChase();
                    }
                    else if (timer <= 0f)
                    {
                        BeginChase();
                    }
                    break;
                case State.Chase:
                    timer -= Time.deltaTime;
                    if (contactCooldown > 0f) contactCooldown -= Time.deltaTime;
                    if (distance > 0.01f)
                    {
                        transform.position += flat.normalized * (cfg.chaseSpeed * Time.deltaTime);
                        transform.forward = flat.normalized;
                    }
                    if (distance <= 1.3f && contactCooldown <= 0f)
                    {
                        manager.ApplyEnemyDamage(cfg.damage);
                        contactCooldown = 1f;
                    }
                    if (timer <= 0f) state = State.Return;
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
                        transform.position += back.normalized * (cfg.chaseSpeed * Time.deltaTime);
                        transform.forward = back.normalized;
                    }
                    break;
            }
        }

        private void BeginChase()
        {
            state = State.Chase;
            timer = cfg.chaseSeconds;
            contactCooldown = 0f;
        }

        public void ApplyDamage(float amount)
        {
            if (dead || amount <= 0f) return;
            health = Mathf.Max(0f, health - amount);
            if (health <= 0f)
            {
                dead = true;
                manager.SetCombatStatus("伏击型已被击杀 · 掉落弹药与废料");
                manager.Inventory.TryAdd("ammo", 3, out _);
                manager.Inventory.TryAdd("enemy_scrap", 1, out _);
                Destroy(gameObject);
            }
        }
    }
}
