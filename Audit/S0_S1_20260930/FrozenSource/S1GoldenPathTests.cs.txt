using System.Collections;
using Aqua.Data;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Aqua.Tests.S1
{
    public sealed class S1GoldenPathTests
    {
        private IEnumerator LoadS1()
        {
            var s0 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json");
            Assert.That(S0RuntimeConfig.Initialize(s0, out var s0Error), Is.True, s0Error);
            var s1 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1, out var s1Error), Is.True, s1Error);
            SceneManager.LoadScene("S1Gameplay");
            for (var i = 0; i < 120; i++)
            {
                if (SceneManager.GetActiveScene().name == "S1Gameplay" && Object.FindFirstObjectByType<S1GameManager>() != null) break;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SalvagePurifyCraftFightNightAndSaveRoundTrip()
        {
            yield return LoadS1();
            var manager = Object.FindFirstObjectByType<S1GameManager>();
            Assert.That(manager, Is.Not.Null);
            for (var i = 1; i <= 5; i++)
                Assert.That(GameObject.Find("S1_Salvage_0" + i)?.GetComponent<S1SalvageTarget>(), Is.Not.Null, "missing salvage target " + i);
            Assert.That(manager.Inventory.Count("hook"), Is.EqualTo(1));
            var player = manager.Player;
            Assert.That(player, Is.Not.Null);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            Assert.That(manager.TrySalvageNearest(), Is.False, "3 秒吟唱期间重复按键必须无效");
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.SalvageChannelRemaining, Is.LessThan(0f), "3 秒吟唱完成后必须回到空闲");
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1));
            Assert.That(manager.TryUseItem("polluted_water").Code, Is.EqualTo("S1_POLLUTED_WATER_UNSAFE"));
            Assert.That(manager.Inventory.Count("polluted_water"), Is.EqualTo(1));
            player.SetSpawnState(new Vector3(4f, 0.15f, 5f), Vector3.forward);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            player.SetSpawnState(new Vector3(7f, 0.15f, 5f), Vector3.forward);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.SalvageCount, Is.EqualTo(3));
            Assert.That(manager.TryBuildNextFacility(), Is.True);
            Assert.That(manager.HasFacility("purifier_basic"), Is.True);
            Assert.That(manager.TryStartPurification(), Is.True);
            manager.AdvanceGameTimeForTest(31f);
            Assert.That(manager.Inventory.Count("clean_water"), Is.EqualTo(1));
            Assert.That(manager.TryStartPurification(), Is.False);
            player.SetSpawnState(new Vector3(10f, 0.15f, 4f), Vector3.forward);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            player.SetSpawnState(new Vector3(11f, 0.15f, 9f), Vector3.forward);
            Assert.That(manager.TrySalvageNearest(), Is.True);
            manager.AdvanceGameTimeForTest(3f);
            Assert.That(manager.TryBuildNextFacility(), Is.True);
            var woodBeforeFailedCraft = manager.Inventory.Count("wood");
            Assert.That(manager.Inventory.TryRemove("metal", manager.Inventory.Count("metal"), out _), Is.True);
            Assert.That(manager.TryCraftTool(), Is.False);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBeforeFailedCraft));
            Assert.That(manager.Inventory.TryAdd("metal", 1, out _), Is.True);
            Assert.That(manager.TryCraftTool(), Is.True);
            manager.SpawnEnemyForTest();
            yield return null;
            Assert.That(manager.ActiveEnemyCount, Is.EqualTo(1));
            player.SetSpawnState(new Vector3(-4f, 0.15f, 2f), Vector3.forward);
            Assert.That(manager.TryReturnToRaft(), Is.True);
            Assert.That(manager.ReturnCount, Is.EqualTo(1));
            Assert.That(manager.TryReturnToRaft(), Is.False);
            var pausedAt = manager.GameSeconds;
            manager.SetPausedForTest(true);
            Assert.That(manager.IsPaused, Is.True);
            manager.AdvanceGameTimeForTest(20f);
            Assert.That(manager.GameSeconds, Is.EqualTo(pausedAt));
            manager.SetPausedForTest(false);
            Assert.That(manager.IsPaused, Is.False);
            var save = manager.Save();
            Assert.That(save.Succeeded, Is.True, save.Message);
            Assert.That(manager.GameSeconds, Is.GreaterThan(30d));
            manager.SetGameSecondsForTest(850d);
            Assert.That(manager.IsNight, Is.True);
            manager.SetGameSecondsForTest(1450d);
            Assert.That(manager.IsNight, Is.False);
            manager.ApplyEnemyDamage(1000f);
            Assert.That(manager.IsDead, Is.True);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
            Assert.That(manager.TryClaimRecoveryForTest(), Is.False);
            var firstTarget = GameObject.Find("S1_Salvage_01")?.GetComponent<S1SalvageTarget>();
            Assert.That(firstTarget, Is.Not.Null);
            Assert.That(firstTarget.Claimed, Is.True, "首次打捞完成后目标应进入 15 秒刷新冷却");
            firstTarget.TickRefresh(16f);
            Assert.That(firstTarget.Claimed, Is.False, "刷新冷却结束后漂浮物应重新可用");
            Assert.That(firstTarget.IsAvailable, Is.True);
            yield return null;
        }
    }
}
