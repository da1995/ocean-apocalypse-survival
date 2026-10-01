using System;
using System.Collections.Generic;
using System.IO;
using Aqua.Core;
using Aqua.Data;
using Aqua.Player;
using Aqua.S1;
using Aqua.S2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S2
{
    /// <summary>Cold-controller/S1-death integration fixture; not a player acceptance run.</summary>
    public sealed class S2ColdDeathIntegrationTests
    {
        [Test]
        public void SevereColdHpZeroUsesSharedDeathRecoveryAndRespawn()
        {
            Assert.That(S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"), out var e0), Is.True, e0);
            var s1 = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            Assert.That(S1ConfigRuntime.Initialize(s1, out var e1), Is.True, e1);
            Assert.That(S2ConfigRuntime.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json"), out var e2), Is.True, e2);
            var priorDeath = S1GameManager.DeathExtender;
            var priorSave = S1GameManager.SaveExtender;
            var priorReady = S1GameManager.SaveReady;
            var root = new GameObject("S2_ColdDeath_IndependentFixture");
            var savePath = Path.Combine(Path.GetTempPath(), "aqua-cold-death-" + Guid.NewGuid().ToString("N") + ".json");
            S1GameManager.DeathExtender = null;
            S1GameManager.SaveExtender = null;
            S1GameManager.SaveReady = null;
            S0WorldState.Current = GameStateId.Gameplay;
            try
            {
                var playerObject = new GameObject("Player"); playerObject.transform.SetParent(root.transform);
                var player = playerObject.AddComponent<S0PlayerController>(); player.enabled = false;
                var raft = new GameObject("Raft").transform; raft.SetParent(root.transform); raft.position = S1ConfigRuntime.Current.playerSpawnPosition;
                var facilities = new GameObject("Facilities").transform; facilities.SetParent(root.transform);
                var enemies = new GameObject("Enemies").transform; enemies.SetParent(root.transform);
                var manager = root.AddComponent<S1GameManager>(); manager.enabled = false;
                manager.Configure(s1, player, null, raft, facilities, enemies, new S1SaveService(savePath));
                Assert.That(player.SetSpawnState(new Vector3(7f, .15f, 5f), Vector3.forward), Is.True);
                Assert.That(manager.Inventory.TryAdd("wood", 8, out _), Is.True);
                manager.Vitals.hp = .01f;
                manager.Vitals.temperature = 0f;
                var cold = new S2ColdController(S2ConfigRuntime.Current.cold, manager, () => player.Position, () => Array.Empty<Vector3>());
                cold.Tick(1f, true, false);
                Assert.That(manager.DeathCount, Is.EqualTo(1));
                Assert.That(manager.IsDead, Is.False);
                Assert.That(manager.Vitals.hp, Is.EqualTo(S1ConfigRuntime.Current.respawnHp));
                Assert.That(manager.Vitals.temperature, Is.EqualTo(S1ConfigRuntime.Current.respawnTemperature));
                Assert.That(Vector3.Distance(player.Position, manager.PlayerBirthPosition), Is.LessThan(.01f));
                Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(4));
                Assert.That(manager.RecoveryItemCount, Is.EqualTo(4));
                Assert.That(manager.FirstDeathTime, Is.GreaterThanOrEqualTo(0d));
                Assert.That(player.SetSpawnState(manager.RecoveryPosition, Vector3.forward), Is.True);
                Assert.That(manager.TryClaimRecoveryForTest(), Is.True);
                Assert.That(manager.RecoveryItemCount, Is.Zero);
                Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(8));
                Assert.That(manager.CanAct, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
                S1GameManager.DeathExtender = priorDeath;
                S1GameManager.SaveExtender = priorSave;
                S1GameManager.SaveReady = priorReady;
                if (File.Exists(savePath)) File.Delete(savePath);
                if (File.Exists(savePath + ".tmp")) File.Delete(savePath + ".tmp");
                if (File.Exists(savePath + ".bak")) File.Delete(savePath + ".bak");
            }
        }
    }
}
