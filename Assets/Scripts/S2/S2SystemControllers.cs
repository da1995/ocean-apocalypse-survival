using System;
using System.Collections.Generic;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S2
{
    /// <summary>体温：暴雨降温/雨衣减半/火堆恢复/阈值惩罚（S2_NumericSpec §1）。HP 死亡检测沿用 S1 TickVitals。</summary>
    public sealed class S2ColdController
    {
        private readonly S2ColdConfig cfg;
        private readonly S1GameManager manager;
        private readonly Func<Vector3> playerPosition;
        private readonly Func<IEnumerable<Vector3>> firePositions;
        private string lastWarn = "";

        public S2ColdController(S2ColdConfig config, S1GameManager owner,
            Func<Vector3> playerPos, Func<IEnumerable<Vector3>> fires)
        {
            cfg = config; manager = owner; playerPosition = playerPos; firePositions = fires;
        }

        public float Temperature => manager != null && manager.Vitals != null ? manager.Vitals.temperature : cfg.tempMax;
        public bool IsCold => Temperature < cfg.coldThreshold;
        public bool IsSevere => Temperature < cfg.severeThreshold;

        public void Tick(float dt, bool raining, bool hasCoat)
        {
            if (manager == null || manager.Vitals == null || manager.IsDead) return;
            var rate = 0f;
            if (raining) rate -= (hasCoat ? cfg.coatDrainPerMin : cfg.rainDrainPerMin) / 60f;
            else rate += cfg.recoverPerMin / 60f;
            var pos = playerPosition();
            var nearFire = false;
            foreach (var fire in firePositions())
            {
                if (Vector3.Distance(pos, fire) <= cfg.fireRadius) { nearFire = true; break; }
            }
            if (nearFire) rate += cfg.fireRecoverPerMin / 60f;

            manager.Vitals.temperature = Mathf.Clamp(manager.Vitals.temperature + rate * dt, 0f, cfg.tempMax);
            if (IsSevere)
            {
                manager.Vitals.hp = Mathf.Max(0f, manager.Vitals.hp - cfg.severeHpPerMin / 60f * dt);
                if (lastWarn != "severe") { manager.SetCombatStatus("体温过低 · 生命流失中，寻找火堆"); lastWarn = "severe"; }
            }
            else if (IsCold)
            {
                if (lastWarn != "cold") { manager.SetCombatStatus("体温下降 · 耐力恢复减半"); lastWarn = "cold"; }
            }
            else
            {
                lastWarn = "";
            }
        }
    }

    /// <summary>武器位/手枪射击/换弹/伏击型近战；经 S1 PrimaryActionOverride 接入。</summary>
    public sealed class S2WeaponRuntime
    {
        private readonly S2WeaponsConfig cfg;
        private readonly S1GameManager manager;
        private readonly S0InputService input;
        private readonly Camera camera;
        private readonly Action shotFired;
        private readonly Func<S2Ambusher> findAmbusher;

        public int Slot { get; private set; } = 1;
        public int MagRemaining { get; private set; }
        public float FireCooldown { get; private set; }
        public float ReloadRemaining { get; private set; } = -1f;
        public bool IsReloading => ReloadRemaining >= 0f;
        public int AmmoInInventory => manager.Inventory.Count("ammo");

        public S2WeaponRuntime(S2WeaponsConfig config, S1GameManager owner, S0InputService inputService,
            Camera aimCamera, Action onShotFired, Func<S2Ambusher> ambusherLookup)
        {
            cfg = config; manager = owner; input = inputService; camera = aimCamera;
            shotFired = onShotFired; findAmbusher = ambusherLookup;
        }

        public void GiveStartingAmmo()
        {
            manager.Inventory.TryAdd("ammo", cfg.startingAmmo, out _);
            MagRemaining = Mathf.Min(cfg.magSize, cfg.startingAmmo);
            manager.Inventory.TryRemove("ammo", MagRemaining, out _);
        }

        public void Tick(float dt)
        {
            if (FireCooldown > 0f) FireCooldown -= dt;
            if (ReloadRemaining >= 0f)
            {
                ReloadRemaining -= dt;
                if (ReloadRemaining < 0f)
                {
                    var take = Mathf.Min(cfg.magSize - MagRemaining, AmmoInInventory);
                    if (take > 0)
                    {
                        manager.Inventory.TryRemove("ammo", take, out _);
                        MagRemaining += take;
                    }
                    manager.SetCombatStatus("换弹完成 · 弹匣 " + MagRemaining + "/" + cfg.magSize);
                }
            }
        }

        public bool SwitchSlot()
        {
            Slot = Slot == 1 ? 2 : 1;
            manager.SetCombatStatus(Slot == 1 ? "武器 · 抓钩/工具" : "武器 · 简易手枪（备弹 " + AmmoInInventory + "）");
            return true;
        }

        /// <summary>PrimaryActionOverride：2 号位射击总是消费；1 号位仅命中伏击型时消费，其余落回 S1 近战/打捞。</summary>
        public bool HandlePrimary()
        {
            if (Slot == 2)
            {
                TryFirePistol();
                return true;
            }
            return TryMeleeAmbusher();
        }

        private void TryFirePistol()
        {
            if (IsReloading) { manager.SetCombatStatus("换弹中 · " + ReloadRemaining.ToString("0.0") + "s"); return; }
            if (FireCooldown > 0f) return;
            if (MagRemaining <= 0) { StartReload(); return; }

            FireCooldown = cfg.fireInterval;
            MagRemaining--;
            shotFired?.Invoke();
            var hitSomething = false;
            var aim = input != null ? input.Aim : default;
            if (aim.HasScreenPosition && camera != null)
            {
                var ray = camera.ScreenPointToRay(aim.ScreenPosition);
                if (Physics.Raycast(ray, out var hit, cfg.pistolRange + 40f))
                {
                    if (Vector3.Distance(manager.Player.Position, hit.point) <= cfg.pistolRange)
                    {
                        var shark = hit.collider.GetComponentInParent<S1Enemy>();
                        var ambusher = hit.collider.GetComponentInParent<S2Ambusher>();
                        if (shark != null && !shark.IsDead) { shark.ApplyDamage(cfg.pistolDamage); hitSomething = true; }
                        else if (ambusher != null && !ambusher.IsDead) { ambusher.ApplyDamage(cfg.pistolDamage); hitSomething = true; }
                    }
                }
            }
            manager.SetCombatStatus((hitSomething ? "命中 · " : "射击 · ") + "弹匣 " + MagRemaining + "/" + cfg.magSize);
            if (MagRemaining == 0) StartReload();
        }

        private void StartReload()
        {
            if (ReloadRemaining >= 0f) return;
            if (AmmoInInventory <= 0)
            {
                manager.SetCombatStatus("弹药耗尽 · 工作台制作或兴趣点补给");
                return;
            }
            ReloadRemaining = cfg.reloadSeconds;
            manager.SetCombatStatus("换弹中 · " + cfg.reloadSeconds.ToString("0.0") + "s");
        }

        private bool TryMeleeAmbusher()
        {
            var ambusher = findAmbusher?.Invoke();
            if (ambusher == null || ambusher.IsDead) return false;
            if (Vector3.Distance(manager.Player.Position, ambusher.transform.position) > 2.3f) return false;
            ambusher.ApplyDamage(S1ConfigRuntime.Current.weaponDamage);
            return true;
        }

        public void RestoreFromSave(int ammoCount, int magEstimate)
        {
            MagRemaining = Mathf.Clamp(magEstimate, 0, cfg.magSize);
            ReloadRemaining = -1f;
        }
    }

    /// <summary>闪避短冲刺：耐力消耗/冷却/寒冷恢复减半；位移直接叠加在 S0 马达之上。</summary>
    public sealed class S2DodgeController
    {
        private readonly S2DodgeConfig cfg;
        private readonly S1GameManager manager;
        private readonly S0InputService input;
        private readonly Func<bool> isCold;
        private float cooldownRemaining;
        private float dashRemaining = -1f;
        private Vector3 dashDirection;

        public S2DodgeController(S2DodgeConfig config, S1GameManager owner, S0InputService inputService, Func<bool> cold)
        {
            cfg = config; manager = owner; input = inputService; isCold = cold;
        }

        public bool IsDashing => dashRemaining >= 0f;

        public void Tick(float dt)
        {
            if (cooldownRemaining > 0f) cooldownRemaining -= dt;
            if (manager.Vitals != null && !manager.IsDead)
                manager.Vitals.stamina = Mathf.Min(100f, manager.Vitals.stamina + cfg.staminaRegenPerSec * (isCold() ? 0.5f : 1f) * dt);

            if (input != null && input.WasPressed(InputActionId.Dodge) && cooldownRemaining <= 0f &&
                !IsDashing && !manager.IsDead && manager.Vitals != null && manager.Vitals.stamina >= cfg.staminaCost)
            {
                var move = input.Move;
                var facing = manager.Player != null ? manager.Player.Facing : Vector3.forward;
                var dir = move.sqrMagnitude > 0.01f
                    ? new Vector3(move.x, 0f, move.y).normalized
                    : new Vector3(facing.x, 0f, facing.z).normalized;
                if (dir.sqrMagnitude > 0.01f)
                {
                    dashDirection = dir;
                    dashRemaining = cfg.duration;
                    cooldownRemaining = cfg.cooldown;
                    manager.Vitals.stamina -= cfg.staminaCost;
                    manager.SetCombatStatus("闪避冲刺 · 耐力 " + manager.Vitals.stamina.ToString("0"));
                }
            }

            if (IsDashing && manager.Player != null)
            {
                dashRemaining -= dt;
                var speed = S0RuntimeConfig.Current.playerMoveSpeed * cfg.speedFactor;
                manager.Player.GetComponent<CharacterController>()?.Move(dashDirection * (speed * dt));
                if (dashRemaining < 0f) dashRemaining = -1f;
            }
        }
    }

    /// <summary>区域发现：浅滩/危险兴趣点首次进入提示并入档。</summary>
    public sealed class S2AreaController
    {
        private readonly S2AreasConfig cfg;
        private readonly S1GameManager manager;
        private readonly Func<Vector3> playerPosition;

        public bool ShallowsDiscovered { get; private set; }
        public bool PoiDiscovered { get; private set; }

        public S2AreaController(S2AreasConfig config, S1GameManager owner, Func<Vector3> playerPos)
        {
            cfg = config; manager = owner; playerPosition = playerPos;
        }

        public void Tick()
        {
            if (manager == null) return;
            var p = playerPosition();
            if (!ShallowsDiscovered && Within(p, cfg.shallowsCenter, cfg.shallowsRadius))
            {
                ShallowsDiscovered = true;
                manager.SetCombatStatus("发现 · 浅滩资源区");
            }
            if (!PoiDiscovered && Within(p, cfg.poiCenter, cfg.poiRadius))
            {
                PoiDiscovered = true;
                manager.SetCombatStatus("发现 · 危险兴趣点（半沉维修船）");
            }
        }

        public void Restore(bool shallows, bool poi)
        {
            ShallowsDiscovered = shallows;
            PoiDiscovered = poi;
        }

        private static bool Within(Vector3 p, Vector2 center, float radius) =>
            new Vector2(p.x - center.x, p.z - center.y).sqrMagnitude <= radius * radius;
    }
}
