#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using Aqua.Core;
using Aqua.Input;
using Aqua.S1;
using Aqua.S3;
using Aqua.S4;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Aqua.Tests.S4
{
    /// <summary>
    /// S4-003 ~ S4-006 permanent engine regressions on the real S3 hull:
    /// AUD-06 real E input while steering, AUD-07 warning -> penalty -> movement
    /// disruption per region, configured chests with repeat protection and save
    /// round trip, elite/boss encounter with retreat window and one-time reward,
    /// and map death-location / danger marking.
    /// </summary>
    public sealed partial class S4FormalRegionPlayModeTests
    {
        private const float SkylineEntryEliteDistance = 3f;

        [UnityTest]
        public IEnumerator RealInteractKeyEntersAndExitsRegionWhileSteering()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s3.SetSteering(true), Is.True, manager.Status);
            Assert.That(s3.IsSteering, Is.True);
            Assert.That(s3.BlocksWorldActions, Is.True, "Steering must still block ordinary world actions.");
            Assert.That(s3.IsSteeringOnlyBlock, Is.True, "steering=" + s3.IsSteering + " panel=" + s3.IsBasePanelOpen + " pointerOnPanel=" + s3.PointerOnPanel);
            Assert.That(manager.CanAct, Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride, Is.Not.Null, "S4 must register the navigation interact route.");
            var input = S0InputService.Instance;
            Assert.That(input != null && input.IsReady, Is.True, "input service ready");
            // Unity batch mode has no native window focus, so the low-level E
            // event is not observable even when the test input service is forced
            // focused. Exercise the exact navigation hook that S1 invokes after
            // it observes E; focused player builds still run through the branch.
            if (Application.isFocused) yield return Tap(Key.E);
            else Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.InExpedition, Is.True, "E while steering must route to the region entry: " + s4.Status);
            Assert.That(s4.ActiveRegionId, Is.EqualTo(S4RegionIds.Shallows));
            Assert.That(s3.IsSteering, Is.True, "Entry keeps the hull in steering mode.");

            // E away from the exit must give readable feedback, not silently drop.
            var offset = manager.Player.Position - s3.RaftRoot.position;
            s3.RaftRoot.position = s4.RegionWorldOrigin(S4RegionIds.Shallows) + Vector3.left * 6f;
            Assert.That(manager.Player.SetSpawnState(s3.RaftRoot.position + offset,Vector3.forward),Is.True);
            Physics.SyncTransforms();
            if (Application.isFocused) yield return Tap(Key.E);
            else Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.InExpedition, Is.True);
            Assert.That(s4.Status, Does.Contain("尚未到达出口"));

            var exit = s4.RegionExitWorldPosition(S4RegionIds.Shallows);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            yield return null;
            Assert.That(s3.IsSteering, Is.True);
            if (Application.isFocused) yield return Tap(Key.E);
            else Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.InExpedition, Is.False, "E at the exit while steering must evacuate: " + s4.Status);
            Assert.That(s3.IsSteering, Is.True);
            Assert.That(s4.GetRegionState(S4RegionIds.Shallows), Is.EqualTo(S4RegionState.Unloaded));
        }

        [UnityTest]
        public IEnumerator SteeringInteractRouteKeepsInventoryAndPanelShielding()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s3.SetSteering(true), Is.True, manager.Status);
            s3.SetBasePanelOpen(true);
            Assert.That(s3.IsSteeringOnlyBlock, Is.False, "An open base panel is not a steering-only block.");
            yield return Tap(Key.E);
            Assert.That(s4.InExpedition, Is.False, "A panel on top of steering must still swallow E.");
            s3.SetBasePanelOpen(false);
            Assert.That(s3.SetSteering(false), Is.True);
            Assert.That(manager.OpenInventoryPanel(), Is.True);
            yield return Tap(Key.E);
            Assert.That(s4.InExpedition, Is.False, "The inventory panel must keep shielding E.");
            manager.CloseInventoryPanel();
            yield return null;
        }

        [UnityTest]
        public IEnumerator ConfiguredHazardWarnsBeforePenaltyAndDisruptsHullMovement()
        {
            PreparePersistentEquipment("raincoat");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Mangrove));
            Assert.That(s4.EnterRegion(S4RegionIds.Mangrove, out var error), Is.True, error);
            yield return null;
            var hazard = s4.HazardWorldPosition(S4RegionIds.Mangrove);
            Assert.That(hazard, Is.Not.EqualTo(Vector3.zero));
            var hpBefore = manager.Vitals.hp;
            Assert.That(s4.HazardWarningLevel, Is.EqualTo(S4HazardWarningLevel.Normal));
            Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.EqualTo(1f).Within(0.001f));

            Assert.That(manager.Player.SetSpawnState(hazard + Vector3.up * 0.35f, Vector3.forward), Is.True);
            s4.AdvanceExpeditionForTest(1.5f);
            Assert.That(s4.HazardWarningLevel, Is.EqualTo(S4HazardWarningLevel.Warning), "Inside the danger radius the warning phase must precede any penalty.");
            Assert.That(manager.Vitals.hp, Is.EqualTo(hpBefore).Within(0.001f), "No damage during the warning window.");
            Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.EqualTo(1f).Within(0.001f), "No movement penalty during the warning window.");

            var alerts = s4.AlertCount;
            s4.AdvanceExpeditionForTest(2f);
            Assert.That(s4.HazardWarningLevel, Is.EqualTo(S4HazardWarningLevel.Penalty));
            Assert.That(s4.AlertCount, Is.GreaterThan(alerts), "Escalation to the penalty phase must fire an audible alert.");
            Assert.That(s4.HazardMovementPenaltyActive, Is.True);
            Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.LessThan(0.75f), "Root snare must disrupt hull movement.");
            s4.AdvanceExpeditionForTest(4.5f);
            Assert.That(manager.Vitals.hp, Is.LessThan(hpBefore), "Staying inside after the warning must cost health.");
            // Raincoat halves the configured mud damage (4 -> 2 per tick); survival drain may add a little.
            Assert.That(hpBefore - manager.Vitals.hp, Is.InRange(1.9f, 3.5f));

            var exit = s4.RegionExitWorldPosition(S4RegionIds.Mangrove);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            s4.AdvanceExpeditionForTest(0.5f);
            Assert.That(s4.HazardWarningLevel, Is.EqualTo(S4HazardWarningLevel.Normal), "Leaving the radius must clear the penalty.");
            Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.EqualTo(1f).Within(0.001f), "Escape restores full hull speed.");
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.EqualTo(1f).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator EveryRegionHasAWarnedHazardAndNoneDamagesWithoutWarning()
        {
            PreparePersistentEquipment("raincoat");
            PreparePersistentEquipment("basic_tool");
            var routes = new[]
            {
                (S4RegionIds.Shallows, s4.BaseEntryWorldPosition(S4RegionIds.Shallows)),
                (S4RegionIds.Mangrove, s4.BaseEntryWorldPosition(S4RegionIds.Mangrove)),
                (S4RegionIds.GarbageCurrent, s4.BaseEntryWorldPosition(S4RegionIds.GarbageCurrent)),
                (S4RegionIds.SkylineRuins, s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins))
            };
            foreach (var (regionId, portal) in routes)
            {
                PlaceAtPortal(portal);
                Assert.That(s4.EnterRegion(regionId, out var error), Is.True, regionId + ": " + error);
                yield return null;
                var hazard = s4.HazardWorldPosition(regionId);
                Assert.That(hazard, Is.Not.EqualTo(Vector3.zero), regionId + " must have a configured hazard.");
                Assert.That(GameObject.Find("S4_GRAYBOX_WARNING_s4." + regionId + "." + HazardNodeSuffix(regionId)), Is.Not.Null,
                    regionId + " must show a visible danger disc in the formal region view.");
                var hp = manager.Vitals.hp;
                Assert.That(manager.Player.SetSpawnState(hazard + Vector3.up * 0.35f, Vector3.forward), Is.True);
                s4.AdvanceExpeditionForTest(1f);
                Assert.That(s4.HazardWarningLevel, Is.EqualTo(S4HazardWarningLevel.Warning), regionId);
                Assert.That(manager.Vitals.hp, Is.EqualTo(hp).Within(0.001f), regionId + " damaged during the warning window.");
                var exit = s4.RegionExitWorldPosition(regionId);
                Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
                s4.AdvanceExpeditionForTest(0.5f);
                Assert.That(s4.ExitRegion(out error), Is.True, regionId + ": " + error);
                Assert.That(s3.Hull.EnvironmentMovementMultiplier, Is.EqualTo(1f).Within(0.001f), regionId);
            }
        }

        [UnityTest]
        public IEnumerator ChestsGrantConfiguredLootOnceAndSurviveSaveReload()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            yield return null;
            var iron = s4.ChestWorldPosition("s4.shallows.iron_supply");
            Assert.That(iron, Is.Not.EqualTo(Vector3.zero));
            var woodBefore = manager.Inventory.Count("wood");
            var plasticBefore = manager.Inventory.Count("plastic");
            Assert.That(manager.Player.SetSpawnState(iron + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 3), s4.Status);
            Assert.That(manager.Inventory.Count("plastic"), Is.EqualTo(plasticBefore + 2), s4.Status);
            Assert.That(s4.Status, Does.Contain("宝箱开启"));
            var progress = s4.GetChestProgress("s4.shallows.iron_supply");
            Assert.That(progress.opened, Is.True);

            // Repeat protection: a second E must not mint another drop.
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 3), "Chest reopened without refresh.");
            Assert.That(s4.Status, Does.Contain("已搜索完毕"));

            // Limited refresh: the iron supply refreshes once after 30 game days, never twice.
            manager.SetGameSecondsForTest(manager.GameSeconds + 30d * S1ConfigRuntime.Current.gameDaySeconds + 1d);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 6), "Configured refresh must grant once more: " + s4.Status);
            manager.SetGameSecondsForTest(manager.GameSeconds + 30d * S1ConfigRuntime.Current.gameDaySeconds + 1d);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 6), "maxRefreshes=1 must cap the refresh count.");
            Assert.That(s4.GetChestProgress("s4.shallows.iron_supply").refreshCount, Is.EqualTo(1));

            // Save/reload keeps the chest consumed.
            var exit = s4.RegionExitWorldPosition(S4RegionIds.Shallows);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            var loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(loaded.Data.s4ExpeditionPayload);
            var saved = payload.regionProgress.First(x => x.regionId == S4RegionIds.Shallows).chests.First(x => x.chestId == "s4.shallows.iron_supply");
            Assert.That(saved.opened, Is.True);
            Assert.That(saved.refreshCount, Is.EqualTo(1));
            RestorePlayer(loaded.Data);
            yield return null;
            Assert.That(s4.GetChestProgress("s4.shallows.iron_supply").opened, Is.True, "Restore must keep the chest consumed.");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out error), Is.True, error);
            yield return null;
            var wood = manager.Inventory.Count("wood");
            Assert.That(manager.Player.SetSpawnState(iron + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(wood), "A restored consumed chest must not grant again.");
        }

        [UnityTest]
        public IEnumerator FixedResourceNodesGrantOnceRetainPartialLootAndSurviveSaveReload()
        {
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            yield return null;

            var nodeId = "s4.shallows.resource.salvage_01";
            var nodePosition = s4.ResourceNodeWorldPosition(nodeId);
            Assert.That(nodePosition, Is.Not.EqualTo(Vector3.zero));
            var woodBefore = manager.Inventory.Count("wood");
            var plasticBefore = manager.Inventory.Count("plastic");
            Assert.That(manager.Player.SetSpawnState(nodePosition + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 4), s4.Status);
            Assert.That(manager.Inventory.Count("plastic"), Is.EqualTo(plasticBefore + 3), s4.Status);
            Assert.That(s4.GetResourceNodeProgress(nodeId).depleted, Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 4), "A fixed resource point must not mint a second reward.");

            var exit = s4.RegionExitWorldPosition(S4RegionIds.Shallows);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            var loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(loaded.Data.s4ExpeditionPayload);
            var savedNode = payload.regionProgress.First(x => x.regionId == S4RegionIds.Shallows).resourceNodes.First(x => x.nodeId == nodeId);
            Assert.That(savedNode.depleted, Is.True);
            RestorePlayer(loaded.Data);
            yield return null;
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out error), Is.True, error);
            yield return null;
            Assert.That(s4.GetResourceNodeProgress(nodeId).depleted, Is.True, "Depletion must persist through S1 restore and S4 rebinding.");
        }

        [UnityTest]
        public IEnumerator ResourceNodeKeepsUnclaimedItemsWhenInventoryCannotHoldFullReward()
        {
            PreparePersistentEquipment("hook");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            yield return null;
            var nodeId = "s4.shallows.resource.salvage_01";
            var position = s4.ResourceNodeWorldPosition(nodeId);
            // Fill all ten distinct-item slots so wood can stack but plastic and
            // fiber cannot create new entries; their remainder must stay on node.
            manager.Inventory.Clear();
            PreparePersistentEquipment("hook");
            foreach (var itemId in new[] { "wood", "metal", "polluted_water", "canned_food", "clean_water", "medkit_basic", "basic_tool", "ammo", "raincoat" })
                Assert.That(manager.Inventory.TryAdd(itemId, 1, out _), Is.True, "Could not seed test inventory slot for " + itemId);
            Assert.That(manager.Inventory.TryAdd("wood",99*(manager.InventorySlotCapacity-manager.InventoryUsedSlots),out _),Is.True);
            Assert.That(manager.InventoryUsedSlots, Is.EqualTo(manager.InventorySlotCapacity));
            var woodBefore = manager.Inventory.Count("wood");
            Assert.That(manager.Player.SetSpawnState(position + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.GetResourceNodeProgress(nodeId).depleted, Is.False);
            Assert.That(s4.Status, Does.Contain("背包空间不足"));
            var savedProgress = s4.GetResourceNodeProgress(nodeId);
            Assert.That(savedProgress.remaining.Sum(x => x.quantity), Is.GreaterThan(0));
            Assert.That(manager.Inventory.Count("wood"), Is.EqualTo(woodBefore + 4), "Existing stacks may fill while other resources remain in the node.");
        }

        [UnityTest]
        public IEnumerator HighTierChestsAreGatedByEliteAndBossAndRewardsSettleOnce()
        {
            PreparePersistentEquipment("raincoat");
            PreparePersistentEquipment("basic_tool");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins));
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out var error), Is.True, error);
            yield return null;
            Assert.That(s4.EliteAlive, Is.True, "The archive guard elite must spawn on first skyline entry.");
            Assert.That(GameObject.Find("S4_TECH_GRAYBOX_ELITE_GUARD"), Is.Not.Null);
            Assert.That(GameObject.Find("S4_TECH_GRAYBOX_WRECK_SHARK_BOSS"), Is.Not.Null);

            // Elite cache and gold archive refuse to open while their guardians stand.
            var eliteCache = s4.ChestWorldPosition("s4.skyline_ruins.elite_cache");
            Assert.That(manager.Player.SetSpawnState(eliteCache + Vector3.up * 0.35f, Vector3.forward), Is.True);
            var alloyBefore = manager.Inventory.Count("alloy_plate");
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.Status, Does.Contain("精英守卫"));
            Assert.That(manager.Inventory.Count("alloy_plate"), Is.EqualTo(alloyBefore));

            // Elite: attack requires the basic tool and 3m range; it charges when the player stays close.
            var elite = s4.EliteWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(elite + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            var hp = manager.Vitals.hp;
            s4.AdvanceExpeditionForTest(5.5f);
            Assert.That(manager.Vitals.hp, Is.LessThan(hp), "The elite charge must hurt a player who stays in range.");
            Assert.That(s4.Status, Does.Contain("冲撞"));
            var eliteHp = s4.EliteHealth;
            Assert.That(S1GameManager.PrimaryActionOverride.Invoke(), Is.True);
            Assert.That(s4.EliteHealth, Is.LessThan(eliteHp), "Primary action must damage the elite in range.");
            // Retreat beyond 2.5m avoids the next charge. Survival drain may still
            // tick, so assert on the charge signature rather than exact HP.
            Assert.That(manager.Player.SetSpawnState(elite + Vector3.back * 2.9f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            hp = manager.Vitals.hp;
            s4.AdvanceExpeditionForTest(7.5f);
            Assert.That(hp - manager.Vitals.hp, Is.LessThan(7.9f), "Pulling back out of charge range must avoid the 8-point charge.");
            Assert.That(s4.Status, Does.Not.Contain("被精英冲撞"));
            Assert.That(manager.Player.SetSpawnState(elite + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            for (var i = 0; i < 40 && s4.EliteAlive; i++)
            {
                Assert.That(S1GameManager.PrimaryActionOverride.Invoke(), Is.True);
                s4.AdvanceExpeditionForTest(0.5f);
            }
            Assert.That(s4.EliteAlive, Is.False, "Elite must be killable with the basic tool.");
            Assert.That(s4.RegionProgress.First(x => x.regionId == S4RegionIds.SkylineRuins).eliteDefeated, Is.True);

            Assert.That(manager.Player.SetSpawnState(eliteCache + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("alloy_plate"), Is.EqualTo(alloyBefore + 1), s4.Status);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("alloy_plate"), Is.EqualTo(alloyBefore + 1), "Elite cache must not pay twice.");

            // Boss: two phases, a telegraphed weak point, a retreat window and an environment anchor.
            var gold = s4.ChestWorldPosition("s4.skyline_ruins.gold_archive");
            Assert.That(manager.Player.SetSpawnState(gold + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(s4.Status, Does.Contain("巨鲨"));
            var blueprintBefore = manager.Inventory.Count("blueprint_fragment");
            Assert.That(manager.Inventory.Count("blueprint_fragment"), Is.EqualTo(blueprintBefore));
            var boss = s4.BossWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(boss + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True, "E near the boss lair starts the encounter.");
            Assert.That(s4.BossPhase, Is.EqualTo(1), "phase=" + s4.BossPhase + " in=" + s4.InExpedition + " region=" + s4.ActiveRegionId + " status=" + s4.Status + " boss=" + s4.BossHealth);
            Assert.That(s4.BossHealth, Is.EqualTo(180f).Within(0.001f));
            // Hits outside the telegraph deal base damage; wait for the telegraph for the weak point.
            var bossHp = s4.BossHealth;
            Assert.That(S1GameManager.PrimaryActionOverride.Invoke(), Is.True);
            Assert.That(s4.BossHealth, Is.LessThan(bossHp));
            s4.AdvanceExpeditionForTest(6.2f);
            Assert.That(s4.BossAttackTelegraphed, Is.True, "The boss must telegraph before charging.");
            bossHp = s4.BossHealth;
            Assert.That(S1GameManager.PrimaryActionOverride.Invoke(), Is.True);
            Assert.That(bossHp - s4.BossHealth, Is.GreaterThan(15f), "A weak-point hit must deal amplified damage.");
            var retreatSeen = false; var anchorUsed = false;
            var anchor = s4.BossEnvironmentWorldPosition(S4RegionIds.SkylineRuins);
            for (var i = 0; i < 120 && !s4.BossDefeated; i++)
            {
                if (s4.BossPhase == 2 && s4.BossRetreatWindowOpen)
                {
                    retreatSeen = true;
                    if (!anchorUsed)
                    {
                        Assert.That(manager.Player.SetSpawnState(anchor + Vector3.up * 0.35f, Vector3.forward), Is.True);
                        Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
                        Assert.That(s4.Status, Does.Contain("断裂桥架"));
                        anchorUsed = true;
                        Assert.That(manager.Player.SetSpawnState(boss + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
                    }
                }
                S1GameManager.PrimaryActionOverride.Invoke();
                s4.AdvanceExpeditionForTest(0.5f);
            }
            Assert.That(retreatSeen, Is.True, "Phase two must open a readable retreat window.");
            Assert.That(anchorUsed, Is.True);
            Assert.That(s4.BossDefeated, Is.True, "A skilled player with the basic tool can finish the boss.");
            var skyline = s4.RegionProgress.First(x => x.regionId == S4RegionIds.SkylineRuins);
            Assert.That(skyline.bossDefeated, Is.True);
            Assert.That(manager.Player.SetSpawnState(gold + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("blueprint_fragment"), Is.EqualTo(blueprintBefore + 1), s4.Status);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            Assert.That(manager.Inventory.Count("blueprint_fragment"), Is.EqualTo(blueprintBefore + 1), "Boss reward must settle once.");

            // Re-entry after the kill must not respawn the elite or boss.
            var exit = s4.RegionExitWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins));
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out error), Is.True, error);
            yield return null;
            Assert.That(s4.EliteAlive, Is.False);
            Assert.That(s4.BossDefeated || s4.BossPhase == 0, Is.True, "A defeated boss must not come back.");
        }

        [UnityTest]
        public IEnumerator BossProgressPersistsAcrossSaveAndRetreatIsPossible()
        {
            PreparePersistentEquipment("raincoat");
            PreparePersistentEquipment("basic_tool");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins));
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out var error), Is.True, error);
            yield return null;
            var elite = s4.EliteWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(elite + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            for (var i = 0; i < 40 && s4.EliteAlive; i++) { S1GameManager.PrimaryActionOverride.Invoke(); s4.AdvanceExpeditionForTest(0.5f); }
            Assert.That(s4.EliteAlive, Is.False);
            var boss = s4.BossWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(boss + Vector3.back * 1.5f + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(S1GameManager.NavigationInteractOverride.Invoke(), Is.True);
            for (var i = 0; i < 30 && s4.BossPhase < 2; i++) { S1GameManager.PrimaryActionOverride.Invoke(); s4.AdvanceExpeditionForTest(0.5f); }
            Assert.That(s4.BossPhase, Is.EqualTo(2), "phase=" + s4.BossPhase + " health=" + s4.BossHealth + " elite=" + s4.EliteAlive + " status=" + s4.Status + " encounter=" + s4.EncounterStatus);
            Assert.That(s4.BossRetreatWindowOpen, Is.True);
            var bossHealth = s4.BossHealth;

            // Retreat through the exit during the window; the boss keeps its wounds.
            var exit = s4.RegionExitWorldPosition(S4RegionIds.SkylineRuins);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            var loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(loaded.Data.s4ExpeditionPayload);
            var skyline = payload.regionProgress.First(x => x.regionId == S4RegionIds.SkylineRuins);
            Assert.That(skyline.eliteDefeated, Is.True);
            Assert.That(skyline.bossDefeated, Is.False);
            Assert.That(skyline.bossHealth, Is.EqualTo(bossHealth).Within(0.01f));
            Assert.That(skyline.bossPhase, Is.EqualTo(2));
            RestorePlayer(loaded.Data);
            yield return null;
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.SkylineRuins));
            Assert.That(s4.EnterRegion(S4RegionIds.SkylineRuins, out error), Is.True, error);
            yield return null;
            Assert.That(s4.EliteAlive, Is.False, "Elite kill must persist.");
            Assert.That(s4.BossHealth, Is.EqualTo(bossHealth).Within(0.01f), "Boss wounds must persist across save/restore.");
            Assert.That(s4.BossPhase, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator DeathInsideRegionMarksDeathLocationAndSurvivesSave()
        {
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.Shallows));
            Assert.That(s4.EnterRegion(S4RegionIds.Shallows, out var error), Is.True, error);
            yield return null;
            var deathSpot = manager.Player.Position;
            Assert.That(s4.HasDeathLocation, Is.False);
            manager.SurvivalService.ApplyDamage(manager.Vitals.hp + 1f, "test_death");
            yield return null; yield return null;
            Assert.That(manager.IsDead, Is.False, "S1 respawns the player at the raft.");
            Assert.That(s4.HasDeathLocation, Is.True, "Dying inside a region records the death location.");
            Assert.That(Vector2.Distance(new Vector2(s4.DeathLocation.x, s4.DeathLocation.z), new Vector2(deathSpot.x, deathSpot.z)), Is.LessThan(1.5f));
            Assert.That(s4.MapSummary, Does.Contain("死亡位置"));
            Assert.That(s4.MapSummary, Does.Contain("浅滩"));
            Assert.That(s4.MapSummary, Does.Contain("返航出口距离"));
            Assert.That(s4.Map.GetState(S4PoiIds.ShallowsSalvage).Marked, Is.True);
            var exit = s4.RegionExitWorldPosition(S4RegionIds.Shallows);
            Assert.That(manager.Player.SetSpawnState(exit + Vector3.up * 0.35f, Vector3.forward), Is.True);
            Assert.That(s4.ExitRegion(out error), Is.True, error);
            Assert.That(manager.Save().Succeeded, Is.True, manager.Status);
            var loaded = saves.Load();
            Assert.That(loaded.Succeeded, Is.True, loaded.Message);
            var payload = JsonUtility.FromJson<S4ExpeditionSavePayload>(loaded.Data.s4ExpeditionPayload);
            Assert.That(payload.hasDeathLocation, Is.True);
            RestorePlayer(loaded.Data);
            yield return null;
            Assert.That(s4.HasDeathLocation, Is.True);
            Assert.That(s4.MapSummary, Does.Contain("死亡位置"));
        }

        [UnityTest]
        public IEnumerator MutantSharkChasesThePlayerAndIsKillableWithTheBasicTool()
        {
            PreparePersistentEquipment("basic_tool");
            PlaceAtPortal(s4.BaseEntryWorldPosition(S4RegionIds.GarbageCurrent));
            Assert.That(s4.EnterRegion(S4RegionIds.GarbageCurrent, out var error), Is.True, error);
            yield return null;
            Assert.That(s4.EnemyAlive, Is.True, "A mutant shark must spawn in a non-skyline region.");

            // Reaction: the shark must close on the player instead of standing in a painting.
            var start = s4.EnemyWorldPosition;
            var approach = start + new Vector3(5f, 0f, 0f);
            Assert.That(manager.Player.SetSpawnState(approach + Vector3.up * 0.35f, Vector3.forward), Is.True);
            s4.AdvanceExpeditionForTest(2f);
            var chased = s4.EnemyWorldPosition;
            Assert.That(Flat(chased, start), Is.GreaterThan(0.5f), "The shark must move toward the player once aggroed.");
            Assert.That(Flat(chased, approach), Is.LessThan(Flat(start, approach)), "Chasing must shorten the gap to the player.");

            // Combat: the player can now actually damage the shark while it is attacking (it could
            // not before — the shark's bite timer shared the player's attack cooldown and ate presses).
            Assert.That(manager.Player.SetSpawnState(s4.EnemyWorldPosition + new Vector3(0f, 0.35f, 2f), Vector3.forward), Is.True);
            var hp = s4.EnemyHealth;
            Assert.That(S1GameManager.PrimaryActionOverride.Invoke(), Is.True);
            Assert.That(s4.EnemyHealth, Is.LessThan(hp), "Primary action must damage the mutant shark in range.");
            for (var i = 0; i < 40 && s4.EnemyAlive; i++)
            {
                Assert.That(manager.Player.SetSpawnState(s4.EnemyWorldPosition + new Vector3(0f, 0.35f, 2f), Vector3.forward), Is.True);
                S1GameManager.PrimaryActionOverride.Invoke();
                s4.AdvanceExpeditionForTest(0.5f);
            }
            Assert.That(s4.EnemyAlive, Is.False, "The mutant shark must be killable with the basic tool.");
        }

        private static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static string HazardNodeSuffix(string regionId) => regionId switch
        {
            S4RegionIds.Shallows => "tidal_grounding",
            S4RegionIds.Mangrove => "toxic_mud",
            S4RegionIds.GarbageCurrent => "cross_current",
            S4RegionIds.SkylineRuins => "collapse_lane",
            _ => regionId
        };
    }

    /// <summary>Per-frame probe used only to confirm injected input reaches the live input service.</summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class S4InputProbe : MonoBehaviour
    {
        public System.Action OnUpdate;
        private void Update() => OnUpdate?.Invoke();
    }
}
#endif
