using System.Collections.Generic;
using Aqua.Data;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S2
{
    public sealed class S2DataAndRuntimeTests
    {
        [SetUp]
        public void SetUp()
        {
            var s0 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0, out var s0Error), Is.True, s0Error);
            var s1 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1, out var s1Error), Is.True, s1Error);
            var s2 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json");
            Assert.That(S2ConfigRuntime.Initialize(s2, out var s2Error), Is.True, s2Error);
        }

        private static S1GameManager CreateAwakenedManager(string name)
        {
            var obj = new GameObject(name);
            var manager = obj.AddComponent<S1GameManager>();
            typeof(S1GameManager).GetMethod("Awake", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(manager, null);
            return manager;
        }

        [Test]
        public void S2ConfigAcceptsFrozenAssetAndRejectsOutOfRangeTuning()
        {
            Assert.That(S2ConfigRuntime.IsReady, Is.True);
            var invalid = JsonUtility.FromJson<S2ConfigData>(
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json").text);
            invalid.ambusher.windupSeconds = 0.5f;
            Assert.That(S2ConfigValidator.Validate(invalid), Does.Contain("ambusher.windup"));
            var invalid2 = JsonUtility.FromJson<S2ConfigData>(
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json").text);
            invalid2.weather.rainDurationMin = 30f;
            Assert.That(S2ConfigValidator.Validate(invalid2), Does.Contain("weather.rainDuration"));
        }

        [Test]
        public void WeatherMachineWalksClearWarningRainClear()
        {
            var weather = new S2WeatherController(S2ConfigRuntime.Current.weather, 10f);
            weather.Tick(11f);
            Assert.That(weather.Phase, Is.EqualTo(S2WeatherPhase.Warning));
            weather.Tick(31f);
            Assert.That(weather.Phase, Is.EqualTo(S2WeatherPhase.Rain));
            Assert.That(weather.IsRaining, Is.True);
            weather.ForcePhaseForTest(S2WeatherPhase.Rain, 1f);
            weather.Tick(2f);
            Assert.That(weather.Phase, Is.EqualTo(S2WeatherPhase.Clear));
            Assert.That(weather.IsRaining, Is.False);
        }

        [Test]
        public void ColdDrainsInRainHalvesWithCoatAndRecoversNearFire()
        {
            var manager = CreateAwakenedManager("S2_ColdTest");
            try
            {
                var fires = new List<Vector3> { new Vector3(-2f, 0.3f, 3f) };
                var cold = new S2ColdController(S2ConfigRuntime.Current.cold, manager,
                    () => new Vector3(8f, 0.15f, 5f), () => fires); // 远离火堆
                cold.Tick(30f, true, false); // 暴雨 30s：-1.0
                Assert.That(cold.Temperature, Is.EqualTo(99f).Within(0.01f));
                cold.Tick(30f, true, true); // 雨衣 30s：-0.5
                Assert.That(cold.Temperature, Is.EqualTo(98.5f).Within(0.01f));
                cold.Tick(20f, false, true); // 非暴雨 20s：+0.17
                Assert.That(cold.Temperature, Is.GreaterThan(98.5f));
                manager.Vitals.temperature = 89f;
                cold.Tick(1f, false, false);
                Assert.That(cold.IsCold, Is.True, "低于寒冷阈值 90 应进入寒冷");
            }
            finally { Object.DestroyImmediate(manager.gameObject); }
        }

        [Test]
        public void SevereColdDrainsHealthThroughSharedVitals()
        {
            var manager = CreateAwakenedManager("S2_SevereTest");
            try
            {
                var cold = new S2ColdController(S2ConfigRuntime.Current.cold, manager,
                    () => Vector3.zero, () => System.Array.Empty<Vector3>());
                manager.Vitals.temperature = 60f;
                var hpBefore = manager.Vitals.hp;
                cold.Tick(60f, true, false);
                Assert.That(cold.IsSevere, Is.True);
                Assert.That(manager.Vitals.hp, Is.LessThan(hpBefore), "严重阈值下必须扣生命");
            }
            finally { Object.DestroyImmediate(manager.gameObject); }
        }

        [Test]
        public void PistolConsumesMagazineAndReloadsFromInventory()
        {
            var manager = CreateAwakenedManager("S2_WeaponTest");
            try
            {
                var weapons = new S2WeaponRuntime(S2ConfigRuntime.Current.weapons, manager, null, null, null, () => null);
                weapons.GiveStartingAmmo();
                Assert.That(manager.Inventory.Count("ammo"), Is.EqualTo(
                    S2ConfigRuntime.Current.weapons.startingAmmo - Mathf.Min(S2ConfigRuntime.Current.weapons.magSize, S2ConfigRuntime.Current.weapons.startingAmmo)));
                Assert.That(weapons.MagRemaining, Is.EqualTo(S2ConfigRuntime.Current.weapons.magSize));
                Assert.That(weapons.SwitchSlot(), Is.True);
                Assert.That(weapons.Slot, Is.EqualTo(2));
                manager.Inventory.TryAdd("ammo", 6, out _); // 备弹
                weapons.HandlePrimary(); // 无鼠标瞄准也应消耗一发
                Assert.That(weapons.MagRemaining, Is.EqualTo(S2ConfigRuntime.Current.weapons.magSize - 1));
                for (var i = 0; i < S2ConfigRuntime.Current.weapons.magSize; i++)
                {
                    weapons.Tick(S2ConfigRuntime.Current.weapons.fireInterval); // 推进射击间隔
                    weapons.HandlePrimary();
                }
                Assert.That(weapons.IsReloading, Is.True, "弹匣打空必须自动换弹");
                Assert.That(manager.Inventory.Count("ammo"), Is.GreaterThan(0), "库存有备弹时换弹可用");
            }
            finally { Object.DestroyImmediate(manager.gameObject); }
        }

        [Test]
        public void SaveCurrentSchemaRoundTripsS2FieldsAndAcceptsLegacy100()
        {
            var service = new S1SaveService(System.IO.Path.Combine(Application.temporaryCachePath, "s2-save-test.json"));
            var data = new S1SaveData
            {
                buildId = "S2-LOCAL", facing = Vector3.forward,
                weatherPhase = "Rain", weatherRemaining = 42f, weaponSlot = 2,
                shallowsDiscovered = true, poiDiscovered = true, campfireBuilt = true
            };
            data.vitals.temperature = 84.5f;
            Assert.That(service.Save(data).Succeeded, Is.True);
            var loaded = service.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            Assert.That(loaded.Data.schemaVersion, Is.EqualTo(S1SaveService.CurrentSchemaVersion));
            Assert.That(loaded.Data.weatherPhase, Is.EqualTo("Rain"));
            Assert.That(loaded.Data.vitals.temperature, Is.EqualTo(84.5f).Within(0.01f));
            Assert.That(loaded.Data.campfireBuilt, Is.True);
            Assert.That(loaded.Data.poiDiscovered, Is.True);

            var legacy = new S1SaveData { buildId = "S1-LOCAL", facing = Vector3.forward };
            legacy.schemaVersion = 100;
            legacy.vitals.temperature = 100f;
            Assert.That(service.Save(legacy).Succeeded, Is.True, "100 旧档应可写入以便迁移测试");
            var legacyLoaded = service.Load();
            Assert.That(legacyLoaded.Succeeded, Is.True, "schema 100 必须被接受（自动补默认值）");
            Assert.That(legacyLoaded.Data.schemaVersion, Is.EqualTo(S1SaveService.CurrentSchemaVersion));
            Assert.That(legacyLoaded.Data.playerDead, Is.False);
            Assert.That(legacyLoaded.Data.storage, Is.Empty);
            Assert.That(legacyLoaded.Data.weatherPhase, Is.EqualTo("Clear"), "旧档新字段补默认晴天");
            var unknown = new S1SaveData { buildId = "X", facing = Vector3.forward };
            unknown.schemaVersion = 999;
            Assert.That(service.Validate(unknown).Code, Is.EqualTo("S1_SAVE_VERSION_UNSUPPORTED"));
        }
    }
}
