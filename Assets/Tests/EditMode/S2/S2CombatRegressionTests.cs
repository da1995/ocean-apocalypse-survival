using System;
using System.Collections.Generic;
using System.Reflection;
using Aqua.Core;
using Aqua.Data;
using Aqua.Input;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S2
{
    public sealed class S2CombatRegressionTests : InputTestFixture
    {
        // 只改运行时配置副本；避开编辑器当前打开场景的碰撞体，不加载/保存游戏场景或存档。
        private static readonly Vector3 Origin = new Vector3(1000f, 0.15f, 1000f);
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly List<InputDevice> devices = new List<InputDevice>();
        private GameObject fixture;
        private S1GameManager manager;
        private S0PlayerController player;
        private S2DodgeController dodge;
        private S2WeaponsConfig weaponsConfig;
        private S2AmbusherConfig enemyConfig;
        private GameStateId oldState;
        private InputSettings.UpdateMode oldUpdateMode;
        private TextAsset s0Asset;

        [SetUp]
        public override void Setup()
        {
            base.Setup();
            oldState = S0WorldState.Current;
            oldUpdateMode = InputSystem.settings.updateMode;
            s0Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            var s1Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            var s2Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0Asset, out var error0), Is.True, error0);
            Assert.That(S1ConfigRuntime.Initialize(s1Asset, out var error1), Is.True, error1);
            Assert.That(S2ConfigRuntime.Initialize(s2Asset, out var error2), Is.True, error2);
            weaponsConfig = JsonUtility.FromJson<S2WeaponsConfig>(JsonUtility.ToJson(S2ConfigRuntime.Current.weapons));
            enemyConfig = JsonUtility.FromJson<S2AmbusherConfig>(JsonUtility.ToJson(S2ConfigRuntime.Current.ambusher));
            var bounds = S0RuntimeConfig.Current;
            bounds.minX += Origin.x; bounds.maxX += Origin.x;
            bounds.minZ += Origin.z; bounds.maxZ += Origin.z;
            S0WorldState.Current = GameStateId.Gameplay;

            fixture = new GameObject("S2_Combat_Regression_Fixture");
            var playerObject = Child("Player", Origin);
            player = playerObject.AddComponent<S0PlayerController>();
            InvokePrivate(player, "Awake");
            Assert.That(player.SetSpawnState(Origin, Vector3.right), Is.True);
            manager = Child("Manager", Origin).AddComponent<S1GameManager>();
            manager.Configure(s1Asset, player, null, fixture.transform, fixture.transform, fixture.transform);
            InvokePrivate(manager, "Awake");
            dodge = new S2DodgeController(S2ConfigRuntime.Current.dodge, manager, null, () => false);
        }

        [TearDown]
        public override void TearDown()
        {
            dodge?.Reset();
            if (fixture != null) Object.DestroyImmediate(fixture);
            foreach (var device in devices) if (device.added) InputSystem.RemoveDevice(device);
            devices.Clear();
            InputSystem.settings.updateMode = oldUpdateMode;
            S0WorldState.Current = oldState;
            if (s0Asset != null) S0RuntimeConfig.Initialize(s0Asset, out _);
            base.TearDown();
        }

        [Test]
        public void PauseDoesNotAttemptAutomaticSave()
        {
            typeof(S1GameManager).GetField("saveService", PrivateInstance).SetValue(manager,
                new S1SaveService(commandLineArgs: new[] { "-aquaSavePath", "relative.json" }));
            var scale = Time.timeScale;
            try
            {
                manager.SetPausedForTest(true);
                Assert.That(manager.IsPaused, Is.True);
                Assert.That(manager.Status, Does.Contain("可选择保存或不保存退出"));
                Assert.That(manager.Status, Does.Not.Contain("已保存"));
            }
            finally { manager.SetPausedForTest(false); Time.timeScale = scale; }
        }

        [Test]
        public void CollectedCrateHidesChildMarkingsAndRefreshRestoresThemWithoutMaterialClone()
        {
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.transform.SetParent(fixture.transform);
            var marking = GameObject.CreatePrimitive(PrimitiveType.Cube);
            marking.transform.SetParent(crate.transform);
            var body = crate.GetComponent<Renderer>();
            var shared = body.sharedMaterial;
            var target = crate.AddComponent<S1SalvageTarget>();
            target.Configure("regression_crate", new[] { new S1Amount { itemId = "wood", quantity = 1 } }, false);
            Assert.That(target.TryBeginClaim(manager), Is.True);
            Assert.That(body.sharedMaterial, Is.SameAs(shared), "Highlight must not clone a material");
            Assert.That(target.CompleteClaim(manager), Is.True);
            Assert.That(body.enabled, Is.False);
            Assert.That(marking.GetComponent<Renderer>().enabled, Is.False);
            target.TickRefresh(S1ConfigRuntime.Current.salvageCooldown + 1f);
            Assert.That(body.enabled, Is.True);
            Assert.That(marking.GetComponent<Renderer>().enabled, Is.True);
            Assert.That(body.sharedMaterial, Is.SameAs(shared));
        }

        [Test]
        public void KeyboardSelectsExactSlotThroughTickAndBeforeSameFrameAttack()
        {
            var keyboard = AddDevice<Keyboard>();
            var input = CreateInput();
            var weapon = Weapon(null, input);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit2));
            InputSystem.Update();
            Assert.That(input.WasPressed(InputActionId.Weapon), Is.True, "必须经过输入动作，不能直接调用切枪代替按键");
            weapon.Tick(0f);
            Assert.That(weapon.Slot, Is.EqualTo(2));
            weapon.Tick(0f);
            Assert.That(weapon.Slot, Is.EqualTo(2), "重复消费同一数字键不得切回工具");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit1));
            InputSystem.Update();
            weapon.Tick(0f);
            Assert.That(weapon.Slot, Is.EqualTo(1));

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit2));
            InputSystem.Update();
            var before = weapon.MagRemaining;
            weapon.HandlePrimary(); // 模拟 S1 Update 先于 S2 Update。
            Assert.That(weapon.Slot, Is.EqualTo(2));
            Assert.That(weapon.MagRemaining, Is.EqualTo(before - 1));
        }

        [Test]
        public void GamepadWeaponToggleIsConsumedOnceAcrossTickAndPrimary()
        {
            var pad = AddDevice<Gamepad>();
            var input = CreateInput();
            var weapon = Weapon(null, input);
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
            InputSystem.Update();
            Assert.That(input.WasPressed(InputActionId.Weapon), Is.True);
            Assert.That(input.RequestedWeaponSlot, Is.Zero);
            weapon.Tick(0f);
            weapon.HandlePrimary();
            Assert.That(weapon.Slot, Is.EqualTo(2));
            Assert.That(weapon.MagRemaining, Is.EqualTo(weaponsConfig.startingAmmo - 1));
        }

        [Test]
        public void DisabledWorldInputCannotSwitchWeapons()
        {
            var keyboard = AddDevice<Keyboard>();
            var input = CreateInput();
            var weapon = Weapon(null, input);
            input.SetWorldInputEnabled(false);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit2));
            InputSystem.Update();
            weapon.Tick(0f);
            Assert.That(weapon.Slot, Is.EqualTo(1));
        }

        [Test]
        public void PistolCannotDamageEnemiesBeyondCounterattackRange()
        {
            Assert.That(new S2WeaponsConfig().pistolRange, Is.EqualTo(4f));
            Assert.That(weaponsConfig.pistolRange, Is.EqualTo(4f));
            Assert.That(weaponsConfig.pistolRange, Is.LessThanOrEqualTo(enemyConfig.alertRadius));
            var enemy = Ambusher(new Vector3(weaponsConfig.pistolRange + 1f, 0.4f, 0f));
            var weapon = Weapon(enemy);
            weapon.SelectSlot(2);
            Assert.That(weapon.HandlePrimary(), Is.True);
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
        }

        [Test]
        public void FirstHitWakesDormantEnemyWithoutImmediateUntelegraphedDamage()
        {
            var enemy = Ambusher(new Vector3(3.5f, 0.4f, 0f));
            var weapon = Weapon(enemy);
            weapon.SelectSlot(2);
            var playerHealth = manager.Vitals.hp;
            var start = enemy.transform.position;
            Assert.That(weapon.HandlePrimary(), Is.True);
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
            enemy.Tick(0.3f);
            Assert.That(Vector3.Distance(enemy.transform.position, start), Is.GreaterThan(0.1f));
            Assert.That(manager.Vitals.hp, Is.EqualTo(playerHealth));
            Assert.That(player.SetSpawnState(Origin + Vector3.left * 6f, Vector3.forward), Is.True);
            enemy.Tick(0.1f);
            enemy.Tick(2f);
            Assert.That(Vector3.Distance(enemy.transform.position, start), Is.LessThan(0.31f));
            Assert.That(manager.Vitals.hp, Is.EqualTo(playerHealth));
        }

        [Test]
        public void MouseAimShootsFromPlayerAndHitsFirstEnemyAlongPath()
        {
            var mouse = AddDevice<Mouse>();
            var input = CreateInput();
            var camera = Child("AimCamera", Origin + new Vector3(4f, 20f, 0f)).AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 10f;
            camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            camera.pixelRect = new Rect(0f, 0f, Screen.width, Screen.height);
            var near = Ambusher(new Vector3(3f, 0.4f, 0f));
            var far = Ambusher(new Vector3(7f, 0.4f, 0f));
            var weapon = Weapon(near, input, camera);
            var aimPoint = camera.WorldToScreenPoint(far.transform.position);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(aimPoint.x, aimPoint.y) });
            InputSystem.Update();
            Assert.That(input.Aim.HasScreenPosition, Is.True);
            Physics.SyncTransforms();
            var traces = 0;
            var start = Vector3.zero;
            var end = Vector3.zero;
            weapon.ShotTraced += (a, b) => { traces++; start = a; end = b; };
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            Assert.That(near.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
            Assert.That(far.Health, Is.EqualTo(enemyConfig.hp), "不能用相机射线跨过前方敌人命中鼠标下的远敌");
            Assert.That(traces, Is.EqualTo(1));
            Assert.That(start.x, Is.EqualTo(player.Position.x).Within(0.001f));
            Assert.That(end.x, Is.LessThan(near.transform.position.x));
        }

        [Test]
        public void PistolStopsAtWallAndTraceReportsWallInsteadOfEnemy()
        {
            var enemy = Ambusher(new Vector3(3.6f, 0.4f, 0f));
            Box("Wall", new Vector3(2f, 0.8f, 0f), new Vector3(0.5f, 2f, 3f));
            var weapon = Weapon(enemy);
            Vector3 traceEnd = default;
            weapon.ShotTraced += (_, b) => traceEnd = b;
            Physics.SyncTransforms();
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
            Assert.That(traceEnd.x - Origin.x, Is.EqualTo(1.75f).Within(0.01f));
            Assert.That(weapon.MagRemaining, Is.EqualTo(weaponsConfig.startingAmmo - 1));
        }

        [Test]
        public void LooseSalvageDoesNotShieldDormantOrReturningAmbusherFromPistol()
        {
            var enemy = Ambusher(new Vector3(3.6f, 0.4f, 0f));
            var crate = Box("AmmoCrate", new Vector3(2f, 0.4f, 0f), Vector3.one);
            crate.gameObject.AddComponent<S1SalvageTarget>().Configure("combat_crate", new[] { new S1Amount { itemId = "ammo", quantity = 1 } }, false);
            var weapon = Weapon(enemy);
            var health = manager.Vitals.hp;
            Physics.SyncTransforms();
            weapon.SelectSlot(2);
            Assert.That(enemy.IsWindingUp, Is.False);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
            Assert.That(player.SetSpawnState(enemy.transform.position + Vector3.right, Vector3.left), Is.True);
            enemy.Tick(enemyConfig.windupSeconds);
            Assert.That(enemy.IsWindingUp, Is.True);
            Assert.That(player.SetSpawnState(Origin - Vector3.right * 3f, Vector3.right), Is.True);
            enemy.Tick(0f);
            Assert.That(enemy.IsWindingUp, Is.False);
            Assert.That(player.SetSpawnState(Origin, Vector3.right), Is.True);
            weapon.Tick(weaponsConfig.fireInterval);
            Physics.SyncTransforms();
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage * 2f));
            Assert.That(manager.Vitals.hp, Is.EqualTo(health), "Enemy contact must not be required to enable outgoing damage.");
        }

        [Test]
        public void LooseSalvageDoesNotBlockToolAttack()
        {
            Assert.That(manager.Inventory.TryAdd("basic_tool", 1, out _), Is.True);
            var enemy = Ambusher(new Vector3(2f, 0.4f, 0f));
            Box("Salvage", new Vector3(1f, 0.4f, 0f), Vector3.one * 0.5f)
                .gameObject.AddComponent<S1SalvageTarget>().Configure("melee_crate", new[] { new S1Amount { itemId = "wood", quantity = 1 } }, false);
            Physics.SyncTransforms();
            Assert.That(Weapon(enemy).HandlePrimary(), Is.True);
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - S1ConfigRuntime.Current.weaponDamage));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MouseAimHitsLowEnemyColliderOrVisibleSpriteWithoutPriorContact(bool aimAtSprite)
        {
            var mouse = AddDevice<Mouse>();
            var input = CreateInput();
            var camera = Child("LowAimCamera", Origin + new Vector3(4f, 20f, -12f)).AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 10f;
            camera.transform.LookAt(Origin + Vector3.right * 4f);
            camera.pixelRect = new Rect(0f, 0f, Screen.width, Screen.height);
            var collider = Box("LowAmbusher", new Vector3(3.6f, 0.02f, 0f), new Vector3(0.8f, 0.1f, 0.6f));
            var enemy = collider.gameObject.AddComponent<S2Ambusher>();
            enemy.Configure(enemyConfig, manager, enemy.transform.position);
            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                var aimWorld = collider.bounds.center;
                if (aimAtSprite)
                {
                    texture = new Texture2D(2, 2);
                    sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.one * 0.5f, 2f);
                    var visual = Child("VisibleEnemySprite", aimWorld + Vector3.up * 1.2f);
                    visual.transform.SetParent(enemy.transform, true);
                    visual.transform.rotation = camera.transform.rotation;
                    visual.AddComponent<SpriteRenderer>().sprite = sprite;
                    aimWorld = visual.transform.position;
                }
                var screen = camera.WorldToScreenPoint(aimWorld);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(screen.x, screen.y) });
                InputSystem.Update();
                Physics.SyncTransforms();
                var weapon = Weapon(enemy, input, camera);
                weapon.SelectSlot(2);
                weapon.HandlePrimary();
                Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
                Assert.That(enemy.IsWindingUp, Is.False);
            }
            finally
            {
                if (sprite != null) Object.DestroyImmediate(sprite);
                if (texture != null) Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void PointerOnEmptyWaterDoesNotAutoAimAtEnemyAndHookRemainsAvailable()
        {
            var mouse = AddDevice<Mouse>();
            var input = CreateInput();
            var camera = Child("EmptyAimCamera", Origin + Vector3.up * 20f).AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 10f;
            camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var enemy = Ambusher(new Vector3(6f, 0.4f, 0f));
            typeof(S1GameManager).GetField("input", PrivateInstance).SetValue(manager, input);
            typeof(S1GameManager).GetField("targetCamera", PrivateInstance).SetValue(manager, camera);
            var screen = camera.WorldToScreenPoint(Origin + new Vector3(6f, 0.4f, 3f));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(screen.x, screen.y) });
            InputSystem.Update();
            var weapon = Weapon(enemy, input, camera);
            Physics.SyncTransforms();
            Assert.That(weapon.HandlePrimary(), Is.True);
            StringAssert.Contains("没有可打捞物", manager.Status);
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
        }

        [Test]
        public void TriggerAndPlayerChildCollidersDoNotBlockShot()
        {
            var trigger = Box("Trigger", new Vector3(1.5f, 0.4f, 0f), Vector3.one);
            trigger.isTrigger = true;
            var child = Box("PlayerAttachment", new Vector3(0.8f, 0.4f, 0f), Vector3.one * 0.3f);
            child.transform.SetParent(player.transform, true);
            var enemy = Ambusher(new Vector3(4f, 0.4f, 0f));
            var weapon = Weapon(enemy);
            Physics.SyncTransforms();
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
        }

        [Test]
        public void MissTraceUsesConfiguredRangeAndCooldownProducesNoExtraTraceOrSound()
        {
            var sounds = 0;
            var weapon = new S2WeaponRuntime(weaponsConfig, manager, null, null, () => sounds++, () => null);
            weapon.GiveStartingAmmo();
            var traces = 0;
            var length = 0f;
            weapon.ShotTraced += (a, b) => { traces++; length = Vector3.Distance(a, b); };
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            weapon.HandlePrimary();
            Assert.That(traces, Is.EqualTo(1));
            Assert.That(sounds, Is.EqualTo(1));
            Assert.That(length, Is.EqualTo(weaponsConfig.pistolRange).Within(0.001f));
            weapon.RestoreFromSave(2, 0, 1f);
            weapon.HandlePrimary();
            Assert.That(traces, Is.EqualTo(1), "换弹期间不能产生虚假枪线");
        }

        [Test]
        public void ShotTraceFollowsBallisticDropAndMeetsItsAimAtBothEnds()
        {
            var start = new Vector3(1f, 1f, 2f);
            var end = new Vector3(1f, 1f, 16f);
            var midpoint = S2ShotTrajectory.Sample(start, end, 0.5f);

            Assert.That(S2ShotTrajectory.Sample(start, end, 0f), Is.EqualTo(start));
            Assert.That(S2ShotTrajectory.Sample(start, end, 1f), Is.EqualTo(end));
            Assert.That(midpoint.y, Is.LessThan(1f));
            Assert.That(midpoint.y, Is.EqualTo(0.65f).Within(0.001f));
        }

        [Test]
        public void GamepadAimCanActuallyDamageEnemy()
        {
            var pad = AddDevice<Gamepad>();
            var input = CreateInput();
            var enemy = Ambusher(new Vector3(0f, 0.4f, 4f));
            var weapon = Weapon(enemy, input);
            InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.up });
            InputSystem.Update();
            Assert.That(input.Aim.HasStickDirection, Is.True);
            Physics.SyncTransforms();
            weapon.SelectSlot(2);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp - weaponsConfig.pistolDamage));
        }

        [Test]
        public void RestorePreservesMagazineTimersAndNeverTreatsReserveAsLoadedAmmo()
        {
            Assert.That(manager.Inventory.TryAdd("ammo", 12, out _), Is.True);
            var weapon = Weapon();
            weapon.RestoreFromSave(2, 2, 0.75f, 0.4f, 0.6f);
            Assert.That(weapon.Slot, Is.EqualTo(2));
            Assert.That(weapon.MagRemaining, Is.EqualTo(2));
            Assert.That(weapon.AmmoInInventory, Is.EqualTo(12));
            Assert.That(weapon.ReloadRemaining, Is.EqualTo(0.75f));
            Assert.That(weapon.FireCooldown, Is.EqualTo(0.4f));
            Assert.That(weapon.MeleeCooldown, Is.EqualTo(0.6f));
            weapon.Tick(0.75f);
            Assert.That(weapon.IsReloading, Is.False, "恰好到零必须完成换弹");
            Assert.That(weapon.MagRemaining, Is.EqualTo(weaponsConfig.magSize));
            Assert.That(weapon.AmmoInInventory, Is.EqualTo(12 - (weaponsConfig.magSize - 2)));
            weapon.Tick(10f);
            Assert.That(weapon.MagRemaining + weapon.AmmoInInventory, Is.EqualTo(14));
        }

        [Test]
        public void CancelAndSlotSelectionPreserveAmmoAndAttackCooldowns()
        {
            manager.Inventory.TryAdd("ammo", 6, out _);
            var weapon = Weapon();
            weapon.RestoreFromSave(2, 2, 0.5f, 0.4f, 0.6f);
            Assert.That(weapon.SelectSlot(2), Is.True);
            Assert.That(weapon.ReloadRemaining, Is.EqualTo(0.5f), "重复选择不能重置换弹");
            Assert.That(weapon.SelectSlot(3), Is.False);
            weapon.SelectSlot(1);
            weapon.SelectSlot(2);
            weapon.CancelTransientActions();
            Assert.That(weapon.IsReloading, Is.False);
            Assert.That(weapon.FireCooldown, Is.EqualTo(0.4f));
            Assert.That(weapon.MeleeCooldown, Is.EqualTo(0.6f));
            weapon.HandlePrimary();
            Assert.That(weapon.MagRemaining, Is.EqualTo(2));
            weapon.Tick(1f);
            Assert.That(weapon.AmmoInInventory, Is.EqualTo(6));
        }

        [Test]
        public void ReloadCannotConjureRoundsIfReserveWasRemoved()
        {
            manager.Inventory.TryAdd("ammo", 6, out _);
            var weapon = Weapon();
            weapon.RestoreFromSave(2, 0, 0.5f);
            manager.Inventory.TryRemove("ammo", 6, out _);
            weapon.Tick(0.5f);
            Assert.That(weapon.IsReloading, Is.False);
            Assert.That(weapon.MagRemaining, Is.Zero);
        }

        [Test]
        public void DeathReturnsMagazineExactlyOnceAndCannotRegrantStartingAmmo()
        {
            var weapon = Weapon();
            weapon.GiveStartingAmmo();
            Assert.That(weapon.MagRemaining, Is.EqualTo(weaponsConfig.startingAmmo));
            weapon.RestoreFromSave(2, 4, 0.5f, 0.4f, 0.6f);
            Assert.That(weapon.ResetForDeath(), Is.EqualTo(4));
            Assert.That(weapon.ResetForDeath(), Is.Zero);
            Assert.That(weapon.MagRemaining, Is.Zero);
            Assert.That(weapon.AmmoInInventory, Is.Zero, "死亡库存/掉落由外部钩子接收，武器不得重复入包");
            Assert.That(weapon.Slot, Is.EqualTo(1));
            Assert.That(weapon.IsReloading, Is.False);
            Assert.That(weapon.FireCooldown + weapon.MeleeCooldown, Is.Zero);
            weapon.GiveStartingAmmo();
            Assert.That(weapon.MagRemaining, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NeitherEnemyTypeTakesToolDamageWithoutTool(bool shark)
        {
            var ambusher = shark ? null : Ambusher(new Vector3(1.5f, 0.4f, 0f));
            var sharkEnemy = shark ? Shark(new Vector3(1.5f, 0.4f, 0f)) : null;
            var before = shark ? sharkEnemy.Health : ambusher.Health;
            var weapon = Weapon(ambusher);
            Physics.SyncTransforms();
            Assert.That(weapon.HandlePrimary(), Is.True, "缺工具必须消费动作，不能落回 S1 造成伤害");
            Assert.That(shark ? sharkEnemy.Health : ambusher.Health, Is.EqualTo(before));
        }

        [Test]
        public void ToolCooldownIsSharedBetweenAmbusherAndSharkAndSurvivesSwitching()
        {
            manager.Inventory.TryAdd("basic_tool", 1, out _);
            var ambusher = Ambusher(new Vector3(1f, 0.4f, 0f));
            var shark = Shark(new Vector3(2f, 0.4f, 0f));
            var weapon = Weapon(ambusher);
            Physics.SyncTransforms();
            weapon.HandlePrimary();
            Assert.That(ambusher.Health, Is.EqualTo(enemyConfig.hp - S1ConfigRuntime.Current.weaponDamage));
            Assert.That(weapon.MeleeCooldown, Is.EqualTo(weaponsConfig.meleeInterval));
            ambusher.transform.position = Origin + new Vector3(5f, 0.4f, 0f);
            Physics.SyncTransforms();
            var before = shark.Health;
            weapon.SelectSlot(2); weapon.SelectSlot(1);
            Assert.That(weapon.HandlePrimary(), Is.True);
            Assert.That(shark.Health, Is.EqualTo(before));
            weapon.Tick(weaponsConfig.meleeInterval);
            weapon.HandlePrimary();
            Assert.That(shark.Health, Is.EqualTo(before - S1ConfigRuntime.Current.weaponDamage));
        }

        [Test]
        public void MeleeHonorsRangeAndCannotHitThroughWall()
        {
            manager.Inventory.TryAdd("basic_tool", 1, out _);
            var enemy = Ambusher(new Vector3(weaponsConfig.meleeRange + 1f, 0.4f, 0f));
            var weapon = Weapon(enemy);
            weapon.HandlePrimary();
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
            enemy.transform.position = Origin + new Vector3(2f, 0.4f, 0f);
            Box("Wall", new Vector3(1f, 0.8f, 0f), new Vector3(0.3f, 2f, 3f));
            Physics.SyncTransforms();
            Assert.That(weapon.HandlePrimary(), Is.True);
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
        }

        [Test]
        public void PounceAndChaseCannotDoubleHitAndEachChaseAttackHasWindup()
        {
            var enemy = Ambusher(new Vector3(1f, 0.4f, 0f));
            var before = manager.Vitals.hp;
            enemy.Tick(0f);
            Assert.That(enemy.IsWindingUp, Is.True);
            enemy.Tick(enemyConfig.windupSeconds * 0.5f);
            Assert.That(manager.Vitals.hp, Is.EqualTo(before));
            enemy.Tick(enemyConfig.windupSeconds * 0.5f);
            enemy.Tick(0.01f);
            Assert.That(manager.Vitals.hp, Is.EqualTo(before - enemyConfig.damage));
            enemy.Tick(0.01f);
            Assert.That(manager.Vitals.hp, Is.EqualTo(before - enemyConfig.damage), "扑击后下一帧不能补一次接触伤害");
            enemy.Tick(enemyConfig.windupSeconds);
            Assert.That(enemy.IsWindingUp, Is.True);
            Assert.That(manager.Vitals.hp, Is.EqualTo(before - enemyConfig.damage));
            Assert.That(player.SetSpawnState(Origin + Vector3.right * 5f, Vector3.right), Is.True);
            enemy.Tick(enemyConfig.windupSeconds);
            Assert.That(manager.Vitals.hp, Is.EqualTo(before - enemyConfig.damage), "前摇期间撤出距离必须躲开伤害");
        }

        [Test]
        public void PounceUsesSweptContactAndLimitsMovementOnLongFrame()
        {
            var enemy = Ambusher(new Vector3(2f, 0.4f, 0f));
            enemy.Tick(0f);
            enemy.Tick(enemyConfig.windupSeconds);
            var start = enemy.transform.position;
            var hp = manager.Vitals.hp;
            enemy.Tick(10f);
            Assert.That(Vector3.Distance(start, enemy.transform.position),
                Is.LessThanOrEqualTo(enemyConfig.pounceSpeed * enemyConfig.pounceSeconds + 0.001f));
            Assert.That(manager.Vitals.hp, Is.EqualTo(hp - enemyConfig.damage));
        }

        [Test]
        public void PounceCannotMoveOrDamageThroughNewObstacle()
        {
            var enemy = Ambusher(new Vector3(4f, 0.4f, 0f));
            enemy.Tick(0f);
            enemy.Tick(enemyConfig.windupSeconds);
            Box("NewObstacle", new Vector3(2f, 0.8f, 0f), new Vector3(0.5f, 2f, 3f));
            Physics.SyncTransforms();
            var hp = manager.Vitals.hp;
            enemy.Tick(enemyConfig.pounceSeconds);
            Assert.That(enemy.transform.position.x, Is.GreaterThan(Origin.x + 2.25f));
            Assert.That(manager.Vitals.hp, Is.EqualTo(hp));
        }

        [Test]
        public void LooseSalvageDoesNotBlockAmbusherAlertPounceOrDamage()
        {
            var enemy = Ambusher(new Vector3(4f, 0.4f, 0f));
            var cargo = Box("LooseSalvage", new Vector3(2f, 0.4f, 0f), new Vector3(0.6f, 1f, 2f));
            cargo.gameObject.AddComponent<S1SalvageTarget>().Configure("ambusher_loose_cargo",
                new[] { new S1Amount { itemId = "wood", quantity = 1 } }, false);
            Physics.SyncTransforms();
            enemy.Tick(0f);
            Assert.That(enemy.IsWindingUp, Is.True);
            enemy.Tick(enemyConfig.windupSeconds);
            var health = manager.Vitals.hp;
            enemy.Tick(enemyConfig.pounceSeconds);
            Assert.That(enemy.transform.position.x, Is.LessThan(cargo.transform.position.x));
            Assert.That(manager.Vitals.hp, Is.EqualTo(health - enemyConfig.damage));
        }

        [Test]
        public void StructuralWallStillBlocksAmbusherWithLooseSalvageInFront()
        {
            var enemy = Ambusher(new Vector3(4f, 0.4f, 0f));
            var cargo = Box("LooseSalvage", new Vector3(3f, 0.4f, 0f), new Vector3(0.6f, 1f, 2f));
            cargo.gameObject.AddComponent<S1SalvageTarget>().Configure("ambusher_wall_cargo",
                new[] { new S1Amount { itemId = "wood", quantity = 1 } }, false);
            Box("StructuralWall", new Vector3(2f, 0.8f, 0f), new Vector3(0.5f, 2f, 3f));
            Physics.SyncTransforms();
            var start = enemy.transform.position;
            var health = manager.Vitals.hp;
            enemy.Tick(0f);
            Assert.That(enemy.IsWindingUp, Is.False);
            enemy.Tick(10f);
            Assert.That(enemy.transform.position, Is.EqualTo(start));
            Assert.That(manager.Vitals.hp, Is.EqualTo(health));
        }

        [Test]
        public void AmbusherUsesConfiguredDropsOnceAndRejectsNonFiniteDamage()
        {
            enemyConfig.dropAmmo = 2;
            enemyConfig.dropScrap = 2;
            var enemy = Ambusher(new Vector3(4f, 0.4f, 0f));
            enemy.ApplyDamage(float.NaN);
            enemy.ApplyDamage(float.PositiveInfinity);
            Assert.That(enemy.Health, Is.EqualTo(enemyConfig.hp));
            enemy.ApplyDamage(1f);
            Assert.That(manager.Status, Does.Contain("剩余 HP"));
            enemy.ApplyDamage(enemyConfig.hp);
            enemy.ApplyDamage(enemyConfig.hp);
            Assert.That(enemy.IsDead, Is.True);
            Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(2));
            Assert.That(manager.Inventory.Count("enemy_scrap"), Is.EqualTo(2));
        }

        [TestCase(1f, 0f)]
        [TestCase(-1f, 0f)]
        [TestCase(0f, 1f)]
        [TestCase(0f, -1f)]
        public void DodgeClampsEveryWorldBoundaryAndRestoresMotor(float x, float z)
        {
            var bounds = S0RuntimeConfig.Current;
            var start = Origin;
            if (x != 0f) start.x = x > 0 ? bounds.maxX - bounds.boundaryMargin - 0.05f : bounds.minX + bounds.boundaryMargin + 0.05f;
            if (z != 0f) start.z = z > 0 ? bounds.maxZ - bounds.boundaryMargin - 0.05f : bounds.minZ + bounds.boundaryMargin + 0.05f;
            Assert.That(player.SetSpawnState(start, Vector3.right), Is.True);
            Assert.That(dodge.TryDodge(new Vector2(x, z)), Is.True);
            Assert.That(player.enabled, Is.False, "冲刺期间不得叠加普通移动");
            dodge.Tick(1f);
            Assert.That(player.Position.x, Is.InRange(bounds.minX + bounds.boundaryMargin, bounds.maxX - bounds.boundaryMargin));
            Assert.That(player.Position.z, Is.InRange(bounds.minZ + bounds.boundaryMargin, bounds.maxZ - bounds.boundaryMargin));
            Assert.That(dodge.IsDashing, Is.False);
            Assert.That(player.enabled, Is.True);
        }

        [Test]
        public void DodgeDistanceUsesDurationRatherThanLongFrameAndSpendsStaminaOnce()
        {
            var config = S2ConfigRuntime.Current.dodge;
            var before = manager.Vitals.stamina;
            Assert.That(dodge.TryDodge(Vector2.right), Is.True);
            Assert.That(dodge.TryDodge(Vector2.right), Is.False);
            Assert.That(manager.Vitals.stamina, Is.EqualTo(before - config.staminaCost));
            dodge.Tick(1f);
            Assert.That(player.Position.x - Origin.x,
                Is.EqualTo(S0RuntimeConfig.Current.playerMoveSpeed * config.speedFactor * config.duration).Within(0.01f));
            Assert.That(dodge.CooldownRemaining, Is.EqualTo(Mathf.Max(0f, config.cooldown - 1f)));
            Assert.That(dodge.TryDodge(Vector2.right), Is.False);
            dodge.Reset();
            Assert.That(dodge.CooldownRemaining, Is.Zero);
            Assert.That(player.enabled, Is.True);
        }

        [Test]
        public void DodgeResetCancelsMotionAndLowStaminaRejectsWithoutCost()
        {
            manager.Vitals.stamina = S2ConfigRuntime.Current.dodge.staminaCost - 1f;
            var before = manager.Vitals.stamina;
            Assert.That(dodge.TryDodge(Vector2.right), Is.False);
            Assert.That(manager.Vitals.stamina, Is.EqualTo(before));
            manager.Vitals.stamina = S1ConfigRuntime.Current.staminaMax;
            Assert.That(dodge.TryDodge(Vector2.right), Is.True);
            dodge.Reset();
            dodge.Tick(1f);
            Assert.That(player.Position, Is.EqualTo(Origin));
            Assert.That(player.enabled, Is.True);
        }

        [Test]
        public void StaminaRecoveryHonorsColdAndHungerThirstCap()
        {
            var survival = S1ConfigRuntime.Current;
            dodge = new S2DodgeController(S2ConfigRuntime.Current.dodge, manager, null, () => true);
            manager.Vitals.stamina = 0f;
            dodge.Tick(1f);
            Assert.That(manager.Vitals.stamina, Is.EqualTo(S2ConfigRuntime.Current.dodge.staminaRegenPerSec * 0.5f));
            manager.Vitals.hunger = survival.dangerThreshold;
            manager.Vitals.stamina = survival.staminaMax;
            dodge.Tick(0f);
            Assert.That(manager.Vitals.stamina, Is.EqualTo(survival.staminaMax * 0.5f));
            manager.Vitals.hunger = survival.hungerMax;
            manager.Vitals.thirst = survival.dangerThreshold;
            manager.Vitals.stamina = survival.staminaMax;
            dodge.Tick(10f);
            Assert.That(manager.Vitals.stamina, Is.EqualTo(survival.staminaMax * 0.5f));
        }

        [Test]
        public void ColdThresholdIncludesExactBoundary()
        {
            var config = S2ConfigRuntime.Current.cold;
            var cold = new S2ColdController(config, manager, () => player.Position, () => Array.Empty<Vector3>());
            manager.Vitals.temperature = config.coldThreshold;
            Assert.That(cold.IsCold, Is.True);
            manager.Vitals.temperature = config.coldThreshold + 0.01f;
            Assert.That(cold.IsCold, Is.False);
        }

        [Test]
        public void AmbusherHitFlashUsesPropertyBlockWithoutChangingSharedMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader) { color = Color.magenta };
            var go = Child("VisibleAmbusher", Origin + new Vector3(4f, 0.4f, 0f));
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            try
            {
                var enemy = go.AddComponent<S2Ambusher>();
                enemy.Configure(enemyConfig, manager, go.transform.position);
                enemy.ApplyDamage(1f);
                var properties = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(properties);
                Assert.That(properties.GetColor("_BaseColor"), Is.EqualTo(Color.white));
                Assert.That(renderer.sharedMaterial, Is.SameAs(material));
                Assert.That(material.color, Is.EqualTo(Color.magenta));
            }
            finally { Object.DestroyImmediate(material); }
        }

        private S2WeaponRuntime Weapon(S2Ambusher enemy = null, S0InputService input = null, Camera camera = null)
        {
            var weapon = new S2WeaponRuntime(weaponsConfig, manager, input, camera, null, () => enemy);
            weapon.GiveStartingAmmo();
            return weapon;
        }

        private S2Ambusher Ambusher(Vector3 offset)
        {
            var box = Box("Ambusher", offset, new Vector3(0.8f, 0.6f, 0.6f));
            var enemy = box.gameObject.AddComponent<S2Ambusher>();
            enemy.Configure(enemyConfig, manager, box.transform.position);
            Physics.SyncTransforms();
            return enemy;
        }

        private S1Enemy Shark(Vector3 offset)
        {
            var box = Box("Shark", offset, new Vector3(0.8f, 0.6f, 0.6f));
            var enemy = box.gameObject.AddComponent<S1Enemy>();
            enemy.Configure(manager);
            return enemy;
        }

        private BoxCollider Box(string name, Vector3 offset, Vector3 size)
        {
            var box = Child(name, Origin + offset).AddComponent<BoxCollider>();
            box.size = size;
            return box;
        }

        private GameObject Child(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.SetParent(fixture.transform, true);
            go.transform.position = position;
            return go;
        }

        private T AddDevice<T>() where T : InputDevice
        {
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            var device = InputSystem.AddDevice<T>();
            devices.Add(device);
            return device;
        }

        private S0InputService CreateInput()
        {
            var input = Child("Input", Origin).AddComponent<S0InputService>();
            input.ConfigureActionsAsset(AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/InputSystem_Actions.inputactions"));
            // 不调用 Awake/DontDestroyOnLoad，不接管全局单例；只初始化当前 fixture 的输入动作副本。
            InvokePrivate(input, "InitializeActions");
            var map = (InputActionMap)typeof(S0InputService).GetField("actionMap", PrivateInstance).GetValue(input);
            map.devices = devices.ToArray();
            Assert.That(input.IsReady, Is.True);
            InputSystem.Update();
            return input;
        }

        private static void InvokePrivate(object target, string method)
        {
            var info = target.GetType().GetMethod(method, PrivateInstance);
            Assert.That(info, Is.Not.Null, method);
            info.Invoke(target, null);
        }
    }
}
