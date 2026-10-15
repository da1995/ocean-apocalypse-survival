using System.Linq;
using Aqua.Data;
using Aqua.S1;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Aqua.Tests.S1
{
    public sealed class S1BackpackGridTests
    {
        [SetUp] public void Configure()
        {
            S0RuntimeConfig.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S0/S0Config.json"),out _);
            S1ConfigRuntime.Initialize(AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Data/S1/S1Config.json"),out _);
        }
        private S1Inventory Bag(int slots = 30) => new S1Inventory(S1ConfigRuntime.Current,null,slots,false,true,true);
        [Test] public void SameItemSpans99ItemStacksAndSlotOverflowIsAtomic()
        {
            var bag = Bag();
            Assert.That(bag.TryAdd("wood",2970,out _),Is.True);
            Assert.That(bag.UsedSlots,Is.EqualTo(30));
            Assert.That(bag.ToBackpackSlots().All(slot=>slot.quantity==99),Is.True);
            Assert.That(bag.TryAdd("wood",1,out var error),Is.False);
            Assert.That(error,Is.EqualTo("S1_INVENTORY_SLOTS_FULL"));
            Assert.That(bag.Count("wood"),Is.EqualTo(2970));
            Assert.That(bag.TrySetSlotCapacity(50,out _),Is.True);
            Assert.That(bag.TryAdd("wood",1,out _),Is.True);
            Assert.That(bag.ToBackpackSlots().Last().quantity,Is.EqualTo(1));
        }
        [Test] public void OverweightRemainsCollectibleAndSpeedRecoversAfterUnloading()
        {
            var bag=Bag(); bag.TryAdd("wood",50,out _);
            Assert.That(bag.MovementMultiplier,Is.EqualTo(1f));
            Assert.That(bag.TryAdd("wood",25,out _),Is.True);
            Assert.That(bag.MovementMultiplier,Is.EqualTo(.6f).Within(.001f));
            bag.TryAdd("wood",25,out _); Assert.That(bag.MovementMultiplier,Is.EqualTo(.2f).Within(.001f));
            bag.TryAdd("wood",100,out _); Assert.That(bag.MovementMultiplier,Is.EqualTo(.2f).Within(.001f));
            bag.TryRemove("wood",150,out _); Assert.That(bag.MovementMultiplier,Is.EqualTo(1f));
        }
        [Test] public void ConsumablesUseTheSame99ItemStackRuleAndRestoreAggregates()
        {
            var bag=Bag(); Assert.That(bag.TryAdd("medkit_basic",100,out _),Is.True);
            Assert.That(bag.ToBackpackSlots().Select(slot=>slot.quantity),Is.EqualTo(new[]{99,1}));
            var restored=Bag(); Assert.That(restored.TryRestore(bag.ToEntries(),out _),Is.True);
            Assert.That(restored.UsedSlots,Is.EqualTo(2)); Assert.That(restored.CurrentWeight,Is.EqualTo(50f));
        }
        [Test] public void SaveAcceptsMultiStackTotalsAndRejectsMoreThanUnlockedSpace()
        {
            var data=new S1SaveData {buildId="grid-test",facing=Vector3.forward,inventorySlotCapacity=30};
            data.inventory.Add(new S1InventoryEntry("wood",2970));
            var service=new S1SaveService(); Assert.That(service.Validate(data).Succeeded,Is.True);
            data.inventory[0].quantity++;
            Assert.That(service.Validate(data).Message,Is.EqualTo("save.inventory"));
        }
    }
}
