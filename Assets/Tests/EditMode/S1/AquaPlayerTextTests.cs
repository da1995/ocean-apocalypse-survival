using System;
using System.Text.RegularExpressions;
using Aqua.Core;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class AquaPlayerTextTests
    {
        [Serializable]
        private sealed class S2RecipeEnvelope
        {
            public S1RecipeDefinition[] recipes;
        }

        [Test]
        public void EveryConfiguredInventoryItemAndRecipeHasAChineseDisplayName()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            var config = JsonUtility.FromJson<S1ConfigData>(asset.text);
            foreach (var item in config.items) AssertChineseName(item.id);
            foreach (var recipe in config.recipes) AssertChineseName(recipe.id);
            foreach (var facility in config.facilities) AssertChineseName(facility.id);
            AssertChineseName("ammo_pack");

            var s2Asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S2/S2Config.json");
            var s2Config = JsonUtility.FromJson<S2RecipeEnvelope>(s2Asset.text);
            foreach (var recipe in s2Config.recipes) AssertChineseName(recipe.id);
        }

        [Test]
        public void InventoryRejectionsDisplayChineseWithoutChangingServiceCodesOrItems()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json");
            var inventory = new S1Inventory(JsonUtility.FromJson<S1ConfigData>(asset.text));
            Assert.That(inventory.TryRemove("wood", 6, out var insufficient), Is.False);
            Assert.That(AquaPlayerText.Localize(insufficient), Is.EqualTo("物品数量不足"));
            Assert.That(insufficient, Is.EqualTo("S1_ITEM_INSUFFICIENT"));
            Assert.That(inventory.TryAdd("wood", 50, out _), Is.True);
            Assert.That(inventory.TryAdd("metal", 1, out var full), Is.False);
            Assert.That(AquaPlayerText.Localize(full), Does.Contain("背包负重已满"));
            Assert.That(full, Is.EqualTo("S1_INVENTORY_FULL"));
            Assert.That(inventory.Count("wood"), Is.EqualTo(50));
            Assert.That(inventory.Count("metal"), Is.Zero);
        }

        [TestCase("打捞完成 · wood×6 polluted_water×1", "打捞完成 · 木材×6 污染水×1")]
        [TestCase("生产完成 · clean_water_batch", "生产完成 · 净化水")]
        [TestCase("制作中 · scrap_metal", "制作中 · 废料回收")]
        [TestCase("制作中 · ammo_pack", "制作中 · 弹药包")]
        [TestCase("弹药包已加入生产队列 · 3 秒", "弹药包已加入生产队列 · 3 秒")]
        [TestCase("制作中 · medkit_herbal", "制作中 · 草药医疗包")]
        [TestCase("草药医疗包已加入生产队列 · 8 秒", "草药医疗包已加入生产队列 · 8 秒")]
        [TestCase("制作中 · ammo_pack_electrical", "制作中 · 强化弹药包")]
        [TestCase("制作中 · alloy_reclaim", "制作中 · 合金回收")]
        [TestCase("受到伤害 · cold", "受到伤害 · 严重失温")]
        [TestCase("命中敌人 · 剩余 HP 15", "命中敌人 · 剩余 生命 15")]
        [TestCase("S1_LOAD OK", "读取成功")]
        [TestCase("LOAD OK · TestScene", "读取成功 · 操作测试海域")]
        [TestCase("换弹中 · 1.5s", "换弹中 · 1.5秒")]
        public void RuntimeFeedbackKeepsQuantitiesAndTranslatesIdentifiers(string raw, string expected)
        {
            Assert.That(AquaPlayerText.Localize(raw), Is.EqualTo(expected));
        }

        [Test]
        public void WorldStatesDevicesAndPublicErrorsNeverExposeEnumNames()
        {
            foreach (GameStateId state in Enum.GetValues(typeof(GameStateId))) AssertChineseFeedback(state.ToString());
            foreach (InputActionId action in Enum.GetValues(typeof(InputActionId))) AssertChineseFeedback(action.ToString());
            foreach (InputDeviceKind device in Enum.GetValues(typeof(InputDeviceKind))) AssertChineseFeedback(device.ToString());
            foreach (ErrorCode code in Enum.GetValues(typeof(ErrorCode))) AssertChineseFeedback(code.ToString());
        }

        [Test]
        public void PresentationIdentifiersHaveChineseFallbackNames()
        {
            foreach (var id in new[]
            {
                "facility_purifier_basic", "facility_workbench_basic", "facility_storage_basic", "recovery_crate",
                "salvage_ammo", "salvage_medkit", "danger_boat", "enemy_shark", "enemy_ambusher", "pistol", "player"
            }) AssertChineseName(id);
        }

        [Test]
        public void TranslationRespectsWholeIdentifiersAndExistingKeyboardHints()
        {
            const string unchanged = "E 交互 · WASD 移动 · Tab 仓储 · Esc 暂停 · unknown_metal_item";
            Assert.That(AquaPlayerText.Localize(unchanged), Is.EqualTo(unchanged));
            Assert.That(AquaPlayerText.Localize("木材×6 · 生命 100"), Is.EqualTo("木材×6 · 生命 100"));
            Assert.That(AquaPlayerText.ItemName("unknown_metal_item"), Is.EqualTo("未知物品"));
        }

        private static void AssertChineseName(string id)
        {
            var display = AquaPlayerText.ItemName(id);
            Assert.That(display, Is.Not.EqualTo("未知物品"), id);
            Assert.That(Regex.IsMatch(display, "[A-Za-z_]"), Is.False, id + " => " + display);
        }

        private static void AssertChineseFeedback(string raw)
        {
            var display = AquaPlayerText.Localize(raw);
            Assert.That(Regex.IsMatch(display, "[A-Za-z_]"), Is.False, raw + " => " + display);
        }
    }
}
