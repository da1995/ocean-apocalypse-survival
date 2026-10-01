using System.Collections;
using Aqua.Core;
using Aqua.Data;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Aqua.Tests.S2
{
    public sealed class S2GameplaySmokeTests
    {
        private IEnumerator LoadS1WithS2()
        {
            var s0 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0, out var s0Error), Is.True, s0Error);
            var s1 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1, out var s1Error), Is.True, s1Error);
            var s2 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json");
            Assert.That(S2ConfigRuntime.Initialize(s2, out var s2Error), Is.True, s2Error);
            SceneManager.LoadScene("S1Gameplay");
            for (var i = 0; i < 240; i++)
            {
                if (SceneManager.GetActiveScene().name == "S1Gameplay" &&
                    Object.FindFirstObjectByType<S1GameManager>() != null &&
                    S2GameplayController.Current != null &&
                    S2GameplayController.Current.Weapons != null)
                    break;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator S2SystemsRunWeatherVisionDiscoveryAndWeaponsInScene()
        {
            yield return LoadS1WithS2();
            var root = S2GameplayController.Current;
            Assert.That(root, Is.Not.Null, "S1Gameplay 场景必须承载 S2 根");
            Assert.That(Object.FindFirstObjectByType<S2Ambusher>(), Is.Not.Null, "伏击型必须在兴趣点潜伏");
            Assert.That(S1GameManager.PrimaryActionOverride, Is.Not.Null, "S1 主操作钩子必须被 S2 注册");
            Assert.That(S1GameManager.BuildActionOverride, Is.Not.Null, "S1 建造钩子必须被 S2 注册");

            var manager = Object.FindFirstObjectByType<S1GameManager>();
            Assert.That(manager, Is.Not.Null);

            // 暴雨 → 体温下降 → 雾/暗罩激活
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Rain, S2ConfigRuntime.Current.weather.rainDurationMax);
            yield return null;
            Assert.That(root.Weather.IsRaining, Is.True);
            root.Cold.Tick(60f, true, false);
            Assert.That(manager.Vitals.temperature, Is.LessThan(100f), "暴雨 60s 必须降温 2 度");
            Assert.That(manager.Vitals.temperature, Is.EqualTo(98f).Within(0.01f));

            // 武器切换与射击消耗
            Assert.That(root.Weapons.SwitchSlot(), Is.True);
            Assert.That(root.Weapons.Slot, Is.EqualTo(2));
            var magBefore = root.Weapons.MagRemaining;
            S1GameManager.PrimaryActionOverride.Invoke();
            Assert.That(root.Weapons.MagRemaining, Is.EqualTo(magBefore - 1), "射击必须消耗一发");

            // 区域发现
            manager.Player.SetSpawnState(new Vector3(3f, 0.15f, 4f), Vector3.forward);
            yield return null;
            Assert.That(root.Areas.ShallowsDiscovered, Is.True, "进入浅滩必须触发发现标记");
            manager.Player.SetSpawnState(new Vector3(8f, 0.15f, 8f), Vector3.forward);
            yield return null;
            Assert.That(root.Areas.PoiDiscovered, Is.True, "进入兴趣点必须触发发现标记");

            // 暴雨结束
            root.Weather.ForcePhaseForTest(S2WeatherPhase.Clear, S2ConfigRuntime.Current.weather.clearDurationMax);
            yield return null;
            Assert.That(root.Weather.IsRaining, Is.False);
        }
    }
}
