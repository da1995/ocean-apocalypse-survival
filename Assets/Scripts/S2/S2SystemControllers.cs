using System;
using System.Collections.Generic;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S2
{
    public static class S2ShotTrajectory
    {
        public static Vector3 Sample(Vector3 start, Vector3 end, float progress)
        {
            var t = Mathf.Clamp01(progress);
            var distance = Vector3.Distance(start, end);
            var drop = Mathf.Clamp(distance * 0.025f, 0.12f, 0.4f);
            return Vector3.Lerp(start, end, t) + Vector3.down * (4f * drop * t * (1f - t));
        }
    }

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
        public bool IsCold => Temperature <= cfg.coldThreshold;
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
                manager.SurvivalService.ApplyDamage(cfg.severeHpPerMin / 60f * dt, "cold");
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
        private bool initialized;
        private int lastToggleFrame = -1;

        public event Action<Vector3, Vector3> ShotTraced;

        public int Slot { get; private set; } = 1;
        public int MagRemaining { get; private set; }
        public float FireCooldown { get; private set; }
        public float MeleeCooldown { get; private set; }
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
            if (initialized) return;
            var loaded = Mathf.Clamp(cfg.startingAmmo, 0, cfg.magSize);
            var reserve = Mathf.Max(0, cfg.startingAmmo - loaded);
            if (reserve > 0 && !manager.Inventory.TryAdd("ammo", reserve, out _))
            {
                manager.SetCombatStatus("初始弹药领取失败 · 背包空间不足");
                return;
            }
            MagRemaining = loaded;
            initialized = true;
        }

        public void Tick(float dt)
        {
            if (manager == null || manager.IsDead || manager.IsPaused || !S2CombatPhysics.ValidDelta(dt)) return;
            ReadWeaponSelection();
            FireCooldown = Mathf.Max(0f, FireCooldown - dt);
            MeleeCooldown = Mathf.Max(0f, MeleeCooldown - dt);
            if (ReloadRemaining >= 0f)
            {
                ReloadRemaining -= dt;
                if (ReloadRemaining <= 0f)
                {
                    ReloadRemaining = -1f;
                    var take = Mathf.Min(cfg.magSize - MagRemaining, AmmoInInventory);
                    if (take > 0 && manager.Inventory.TryRemove("ammo", take, out _))
                        MagRemaining += take;
                    manager.SetCombatStatus("换弹完成 · 弹匣 " + MagRemaining + "/" + cfg.magSize);
                }
            }
        }

        public bool SelectSlot(int slot)
        {
            if (slot != 1 && slot != 2) return false;
            if (slot == Slot) return true;
            CancelTransientActions();
            Slot = slot;
            manager.SetCombatStatus(Slot == 1 ? "武器 · 抓钩/工具" : "武器 · 简易手枪（备弹 " + AmmoInInventory + "）");
            return true;
        }

        public bool SwitchSlot() => SelectSlot(Slot == 1 ? 2 : 1);

        private void ReadWeaponSelection()
        {
            if (manager?.BaseExtension?.BlocksWorldActions == true || manager?.InventoryPanelOpen == true) return;
            if (input == null || !S0WorldState.AcceptsWorldInput || !input.WasPressed(InputActionId.Weapon)) return;
            var slot = input.RequestedWeaponSlot;
            if (slot != 0) SelectSlot(slot);
            else if (lastToggleFrame != Time.frameCount)
            {
                lastToggleFrame = Time.frameCount;
                SwitchSlot();
            }
        }

        /// <summary>统一拦截两类敌人的工具攻击，防止冷却/无工具时落回 S1 无条件伤害。</summary>
        public bool HandlePrimary()
        {
            if (manager?.BaseExtension?.BlocksWorldActions == true || manager?.InventoryPanelOpen == true) return true;
            if (manager == null || manager.IsDead || manager.IsPaused) return true;
            // S1 的 Update 可能先于 S2，同帧切枪必须先于攻击。
            ReadWeaponSelection();
            if (Slot == 2)
            {
                TryFirePistol();
                return true;
            }
            if (input != null && input.Aim.HasScreenPosition && camera != null)
            {
                if (TryGetPointerEnemyPoint(camera.ScreenPointToRay(input.Aim.ScreenPosition), out _, out var pointedEnemy))
                    return TryMelee(pointedEnemy);
                manager.TrySalvageNearest();
                return true;
            }
            return TryMelee();
        }

        private void TryFirePistol()
        {
            if (IsReloading) { manager.SetCombatStatus("换弹中 · " + ReloadRemaining.ToString("0.0") + "s"); return; }
            if (FireCooldown > 0f) return;
            if (MagRemaining <= 0) { StartReload(); return; }

            FireCooldown = cfg.fireInterval;
            MagRemaining--;
            manager.TriggerPresentationAction(S1PresentationAction.Firearm);
            shotFired?.Invoke();
            var feedback = "射击 · ";
            if (TryGetShotRay(out var ray))
            {
                var end = ray.GetPoint(cfg.pistolRange);
                if (S2CombatPhysics.FirstSolidHit(ray, cfg.pistolRange, manager.Player.transform, out var hit))
                {
                    end = hit.point;
                    var shark = hit.collider.GetComponentInParent<S1Enemy>();
                    var ambusher = hit.collider.GetComponentInParent<S2Ambusher>();
                    if (shark != null && !shark.IsDead)
                    {
                        shark.ApplyDamage(cfg.pistolDamage);
                        manager.TriggerPresentationEffect(S1PresentationEffect.HitFlash, hit.point, ray.direction);
                        feedback = shark.IsDead ? "击杀 · " : "命中 · 剩余 HP " + shark.Health.ToString("0") + " · ";
                    }
                    else if (ambusher != null && !ambusher.IsDead)
                    {
                        ambusher.ApplyDamage(cfg.pistolDamage);
                        manager.TriggerPresentationEffect(S1PresentationEffect.HitFlash, hit.point, ray.direction);
                        feedback = ambusher.IsDead ? "击杀 · " : "命中 · 剩余 HP " + ambusher.Health.ToString("0") + " · ";
                    }
                }
                manager.TriggerPresentationEffect(S1PresentationEffect.FirearmMuzzle,
                    ray.origin + ray.direction * 0.35f, ray.direction);
                ShotTraced?.Invoke(ray.origin, end);
            }
            manager.SetCombatStatus(feedback + "弹匣 " + MagRemaining + "/" + cfg.magSize);
            if (MagRemaining == 0) StartReload();
        }

        private bool TryGetShotRay(out Ray ray)
        {
            ray = default;
            if (manager.Player == null) return false;
            var origin = manager.Player.Position + Vector3.up * S0NumericConstants.CharacterRadius;
            var direction = manager.Player.Facing;
            var aim = input != null ? input.Aim : default;
            if (aim.HasScreenPosition && camera != null)
            {
                var pointerRay = camera.ScreenPointToRay(aim.ScreenPosition);
                if (TryGetPointerEnemyPoint(pointerRay, out var enemyPoint, out _)) direction = enemyPoint - origin;
                else
                {
                    var plane = new Plane(Vector3.up, origin);
                    if (plane.Raycast(pointerRay, out var distance)) direction = pointerRay.GetPoint(distance) - origin;
                }
            }
            else if (aim.HasStickDirection)
                direction = new Vector3(aim.StickDirection.x, 0f, aim.StickDirection.y);
            if (direction.sqrMagnitude < 0.0001f) return false;
            ray = new Ray(origin, direction.normalized);
            return true;
        }

        private static bool TryGetPointerEnemyPoint(Ray pointerRay, out Vector3 point, out Transform target)
        {
            point = default;
            target = null;
            var nearest = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(pointerRay, 100f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var shark = hit.collider.GetComponentInParent<S1Enemy>();
                var ambusher = hit.collider.GetComponentInParent<S2Ambusher>();
                if ((shark == null || shark.IsDead) && (ambusher == null || ambusher.IsDead)) continue;
                if (hit.distance >= nearest) continue;
                nearest = hit.distance;
                point = hit.collider.bounds.center;
                target = shark != null ? shark.transform : ambusher.transform;
            }
            foreach (var sprite in UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
            {
                if (!sprite.enabled || !sprite.bounds.IntersectRay(pointerRay, out var distance) || distance >= nearest) continue;
                var shark = sprite.GetComponentInParent<S1Enemy>();
                var ambusher = sprite.GetComponentInParent<S2Ambusher>();
                if ((shark == null || shark.IsDead) && (ambusher == null || ambusher.IsDead)) continue;
                var collider = shark != null ? shark.GetComponentInChildren<Collider>() : ambusher.GetComponentInChildren<Collider>();
                if (collider == null || !collider.enabled) continue;
                nearest = distance;
                point = collider.bounds.center;
                target = shark != null ? shark.transform : ambusher.transform;
            }
            return nearest < float.PositiveInfinity;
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

        private bool TryMelee(Transform pointedTarget = null)
        {
            if (manager.Player == null) return false;
            Transform target = null;
            S1Enemy sharkTarget = null;
            var ambusher = pointedTarget != null ? pointedTarget.GetComponent<S2Ambusher>() : findAmbusher?.Invoke();
            var nearest = cfg.meleeRange;
            if (ambusher != null && !ambusher.IsDead)
            {
                var distance = Vector3.Distance(manager.Player.Position, ambusher.transform.position);
                if (distance <= nearest) { nearest = distance; target = ambusher.transform; }
            }
            var hasShark = false;
            foreach (var shark in UnityEngine.Object.FindObjectsByType<S1Enemy>(FindObjectsSortMode.None))
            {
                if (shark.IsDead) continue;
                if (pointedTarget != null && shark.transform != pointedTarget) continue;
                hasShark = true;
                var distance = Vector3.Distance(manager.Player.Position, shark.transform.position);
                if (distance <= nearest) { nearest = distance; target = shark.transform; sharkTarget = shark; }
            }
            if (target == null)
            {
                var hasEnemy = pointedTarget != null || hasShark || ambusher != null && !ambusher.IsDead;
                if (hasEnemy) manager.SetCombatStatus("敌人超出近战范围 · 靠近至 " + cfg.meleeRange.ToString("0.0") + " 米内，或按 2 使用手枪");
                return hasEnemy;
            }
            if (manager.Inventory.Count("basic_tool") == 0)
            {
                manager.SetCombatStatus("缺少近战工具 · 返回工作台制作");
                return true;
            }
            if (MeleeCooldown > 0f) return true;
            MeleeCooldown = cfg.meleeInterval;
            var origin = manager.Player.Position + Vector3.up * S0NumericConstants.CharacterRadius;
            var delta = target.position - origin;
            if (S2CombatPhysics.FirstSolidHit(new Ray(origin, delta.normalized), delta.magnitude,
                    manager.Player.transform, out var obstacle) && !obstacle.collider.transform.IsChildOf(target))
            {
                manager.SetCombatStatus("近战被遮挡");
                return true;
            }
            manager.TriggerPresentationAction(S1PresentationAction.Attack);
            if (sharkTarget != null) sharkTarget.ApplyDamage(S1ConfigRuntime.Current.weaponDamage);
            else ambusher.ApplyDamage(S1ConfigRuntime.Current.weaponDamage);
            manager.TriggerPresentationEffect(S1PresentationEffect.ToolSwing,
                target.position, delta.normalized);
            return true;
        }

        public void RestoreFromSave(int slot, int mag, float reload, float fireCooldown = 0f, float meleeCooldown = 0f)
        {
            Slot = slot == 2 ? 2 : 1;
            MagRemaining = Mathf.Clamp(mag, 0, cfg.magSize);
            ReloadRemaining = S2CombatPhysics.Finite(reload) && reload >= 0f && MagRemaining < cfg.magSize
                ? Mathf.Min(reload, cfg.reloadSeconds) : -1f;
            FireCooldown = S2CombatPhysics.Finite(fireCooldown) ? Mathf.Clamp(fireCooldown, 0f, cfg.fireInterval) : 0f;
            MeleeCooldown = S2CombatPhysics.Finite(meleeCooldown)
                ? Mathf.Clamp(meleeCooldown, 0f, cfg.meleeInterval) : 0f;
            initialized = true;
        }

        /// <summary>换弹未完成前备弹一直留在库存；取消无需退款，也不重置攻击冷却。</summary>
        public void CancelTransientActions()
        {
            ReloadRemaining = -1f;
        }

        /// <summary>返回待交给死亡库存/掉落钩子的弹匣弹数；重复调用返回 0，不自行发放备弹。</summary>
        public int ResetForDeath()
        {
            var unloaded = MagRemaining;
            MagRemaining = 0;
            Slot = 1;
            CancelTransientActions();
            FireCooldown = 0f;
            MeleeCooldown = 0f;
            initialized = true;
            return unloaded;
        }
    }

    /// <summary>闪避期间暂时接管 S0 马达，防止基础移动叠加；根销毁/死亡时须调用 Reset。</summary>
    public sealed class S2DodgeController
    {
        private readonly S2DodgeConfig cfg;
        private readonly S1GameManager manager;
        private readonly S0InputService input;
        private readonly Func<bool> isCold;
        private float dashRemaining = -1f;
        private Vector3 dashDirection;
        private S0PlayerController dashPlayer;

        public S2DodgeController(S2DodgeConfig config, S1GameManager owner, S0InputService inputService, Func<bool> cold)
        {
            cfg = config; manager = owner; input = inputService; isCold = cold;
        }

        public bool IsDashing => dashRemaining >= 0f;
        public float CooldownRemaining { get; private set; }

        public void Tick(float dt)
        {
            if (manager == null || manager.IsDead) { Reset(); return; }
            if (manager.BaseExtension?.BlocksWorldActions == true || manager.InventoryPanelOpen) EndDash();
            if (manager.IsPaused || !S0WorldState.AcceptsWorldInput || !S2CombatPhysics.ValidDelta(dt)) return;
            CooldownRemaining = Mathf.Max(0f, CooldownRemaining - dt);
            if (manager.Vitals != null)
            {
                var survival = S1ConfigRuntime.Current;
                var hungryOrThirsty = manager.Vitals.hunger <= survival.dangerThreshold || manager.Vitals.thirst <= survival.dangerThreshold;
                var cap = survival.staminaMax * (hungryOrThirsty ? 0.5f : 1f);
                manager.Vitals.stamina = Mathf.Min(cap,
                    manager.Vitals.stamina + cfg.staminaRegenPerSec * (isCold?.Invoke() == true ? 0.5f : 1f) * dt);
            }

            if (input != null && input.WasPressed(InputActionId.Dodge)) TryDodge(input.Move);

            if (IsDashing)
            {
                if (dashPlayer == null) { Reset(); return; }
                var controller = dashPlayer.GetComponent<CharacterController>();
                if (controller == null || !controller.enabled) { Reset(); return; }
                if (input != null) dashPlayer.ApplyAim(input.Aim);
                var stepTime = Mathf.Min(dt, dashRemaining);
                var config = S0RuntimeConfig.Current;
                var destination = dashPlayer.Position + dashDirection * (config.playerMoveSpeed * dashPlayer.MovementSpeedMultiplier * cfg.speedFactor * stepTime);
                destination.x = Mathf.Clamp(destination.x, config.minX + config.boundaryMargin, config.maxX - config.boundaryMargin);
                destination.z = Mathf.Clamp(destination.z, config.minZ + config.boundaryMargin, config.maxZ - config.boundaryMargin);
                controller.Move(destination - dashPlayer.Position);
                // 碰撞解穿透也可能把角色推过边界，复用 S0 的最终坐标约束。
                var actual = dashPlayer.Position;
                var clamped = new Vector3(
                    Mathf.Clamp(actual.x, config.minX + config.boundaryMargin, config.maxX - config.boundaryMargin), actual.y,
                    Mathf.Clamp(actual.z, config.minZ + config.boundaryMargin, config.maxZ - config.boundaryMargin));
                if ((clamped - actual).sqrMagnitude > 0.000001f)
                {
                    controller.enabled = false;
                    dashPlayer.transform.position = clamped;
                    controller.enabled = true;
                }
                dashRemaining -= stepTime;
                if (dashRemaining <= 0f) EndDash();
            }
        }

        public bool TryDodge(Vector2 move)
        {
            if (manager?.BaseExtension?.BlocksWorldActions == true || manager?.InventoryPanelOpen == true) return false;
            if (manager == null || manager.Player == null || manager.Vitals == null || manager.IsDead || manager.IsPaused ||
                !S0WorldState.AcceptsWorldInput || !S0RuntimeConfig.IsReady || IsDashing || CooldownRemaining > 0f ||
                manager.Vitals.stamina < cfg.staminaCost || !manager.Player.enabled ||
                !S2CombatPhysics.Finite(move.x) || !S2CombatPhysics.Finite(move.y) || cfg.duration <= 0f) return false;
            var controller = manager.Player.GetComponent<CharacterController>();
            if (controller == null || !controller.enabled) return false;
            var facing = manager.Player.Facing;
            var direction = move.sqrMagnitude > 0.01f
                ? new Vector3(move.x, 0f, move.y).normalized
                : new Vector3(facing.x, 0f, facing.z).normalized;
            if (direction.sqrMagnitude < 0.0001f) return false;
            dashDirection = direction;
            dashRemaining = cfg.duration;
            CooldownRemaining = cfg.cooldown;
            manager.Vitals.stamina -= cfg.staminaCost;
            dashPlayer = manager.Player;
            dashPlayer.StopImmediate();
            dashPlayer.enabled = false;
            manager.SetCombatStatus("闪避冲刺 · 耐力 " + manager.Vitals.stamina.ToString("0"));
            return true;
        }

        public void Reset()
        {
            EndDash();
            CooldownRemaining = 0f;
        }

        private void EndDash()
        {
            dashRemaining = -1f;
            dashDirection = Vector3.zero;
            if (dashPlayer != null) dashPlayer.enabled = true;
            dashPlayer = null;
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
                manager.SetCombatStatus("发现 · 半沉废船危险打捞点（不可维修）");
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

    internal static class S2CombatPhysics
    {
        internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static bool ValidDelta(float value) => Finite(value) && value >= 0f;

        internal static bool FirstSolidHit(Ray ray, float distance, Transform ignoredRoot, out RaycastHit first,
            Transform otherIgnoredRoot = null)
        {
            first = default;
            var nearest = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(ray, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(ignoredRoot) ||
                    (otherIgnoredRoot != null && hit.collider.transform.IsChildOf(otherIgnoredRoot)) ||
                    hit.collider.GetComponentInParent<S1SalvageTarget>() != null) continue;
                if (hit.distance >= nearest) continue;
                nearest = hit.distance;
                first = hit;
            }
            return nearest < float.PositiveInfinity;
        }
    }
}
