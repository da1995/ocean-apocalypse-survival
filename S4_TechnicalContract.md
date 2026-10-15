# S4 技术契约：四类接口

- 契约版本：`S4-IF-1.0`
- 地图存档版本：`MapSaveVersion = 1`
- 冻结日期：2026-10-06（Asia/Shanghai）
- 状态：**已冻结，S4 技术开发正式开工**
- 命名空间：`Aqua.S4`
- runtime 程序集：`Aqua.S4.Runtime`
- 实现文件：`Assets/Scripts/S4/`
- 契约测试：`Assets/Tests/EditMode/S4/S4ContractTests.cs`

## 1. 目标与非目标

本契约为 S4 区域探索、敌人、掉落和地图发现提供稳定边界。它先冻结数据、状态转换、错误码、幂等和存档兼容，再允许 S4-001～S4-008 在其上接入内容。

本契约首版只覆盖有限的四区域结构，不实现无限程序化世界、多人同步或复杂实时全地图。契约本身不宣称四区域内容、宝箱、精英、BOSS、最终美术和 S4-008 性能验收已经完成。

## 2. 稳定标识

### 2.1 区域 ID

| 常量 | 稳定值 |
|---|---|
| `S4RegionIds.Shallows` | `shallows` |
| `S4RegionIds.Mangrove` | `mangrove` |
| `S4RegionIds.GarbageCurrent` | `garbage_current` |
| `S4RegionIds.SkylineRuins` | `skyline_ruins` |

`S4RegionIds.All` 的顺序和字符串值属于契约。不得用显示名称、场景文件名或局部坐标替代持久化 ID。

### 2.2 POI ID

| 常量 | 稳定值 |
|---|---|
| `S4PoiIds.ShallowsSalvage` | `s4.shallows.salvage_01` |
| `S4PoiIds.MangroveCamp` | `s4.mangrove.camp_01` |
| `S4PoiIds.GarbageCurrentWreck` | `s4.garbage_current.wreck_01` |
| `S4PoiIds.SkylineRuinsLandmark` | `s4.skyline_ruins.landmark_01` |

未知 POI 可以进入地图存档并在恢复时保留，但不会被当作已知内容点调用。

## 3. 接口一：区域生命周期

接口：`IS4RegionLifecycle`

```csharp
string ActiveRegionId { get; }
IReadOnlyList<string> RegionIds { get; }
S4RegionState GetState(string regionId);
S4RegionTransition BeginLoad(string regionId);
S4RegionTransition CompleteLoad(string regionId);
S4RegionTransition Activate(string regionId);
S4RegionTransition Hibernate(string regionId);
S4RegionTransition BeginUnload(string regionId);
S4RegionTransition CompleteUnload(string regionId);
```

状态：`Unloaded → Loading → Loaded → Active → Dormant → Unloading → Unloaded`。首版同时只允许一个 `ActiveRegionId`；未知区域返回 `S4_REGION_UNKNOWN`，非法转换返回 `S4_REGION_TRANSITION_REJECTED`。

幂等边界：重复 `BeginLoad`、重复 `CompleteUnload` 等已处于目标/允许状态的调用不得重复创建区域实例；实现返回成功但不重复改变状态。激活前必须已加载或处于 Dormant；卸载 Active 区域先 Hibernate。

## 4. 接口二：敌人伤害与死亡

接口：`IS4DamageTarget`

```csharp
string TargetId { get; }
float Health { get; }
float MaxHealth { get; }
bool IsDead { get; }
S4DamageResult ApplyDamage(S4DamagePacket packet);
event Action<S4DeathEvent> Died;
```

`S4DamagePacket` 必须包含非空 `SourceId`、匹配目标的 `TargetId`、非 `Unknown` 的 `S4DamageType` 和大于 0 的有限伤害值。伤害将生命值下限钳制为 0；第一次达到死亡只结算一次并触发 `Died` 一次。死亡后再次伤害返回 `S4_DAMAGE_ALREADY_SETTLED`，不得重复死亡、掉落或奖励。

目标不匹配返回 `S4_DAMAGE_TARGET_UNKNOWN`；数据非法返回 `S4_DAMAGE_INVALID`。伤害接口只负责目标生命和死亡事件，不直接决定掉落表、宝箱奖励或表现动画。

## 5. 接口三：掉落与原子拾取

接口：`IS4DropService` 与 `IS4InventoryPort`

```csharp
S4DropGenerationResult Generate(S4DropTable table, S4DropGenerationRequest request);
bool Register(S4DropInstanceSnapshot instance, out string error);
S4PickupResult TryPickup(string instanceId, IS4InventoryPort inventory);
```

生成请求由 `SourceId`、`DropTableId`、`EventId` 构成。掉落实例 ID 固定为：

```text
drop:{sourceId}:{eventId}
```

`Generate` 成功时自动登记实例；同一实例重复生成或显式重复登记均不创建副本，并返回 `S4_DROP_ALREADY_GENERATED`。掉落服务不直接依赖具体背包，S1 背包通过 `S4InventoryPortAdapter` 接入。

拾取规则：

1. 按掉落条目尝试放入背包；
2. 背包无空间时保留全部未领取数量；
3. 堆叠只能领取可容纳部分，返回 `S4_PICKUP_PARTIAL`；
4. 全部领取后实例保留为空，再次拾取返回 `S4_PICKUP_CONSUMED`；
5. 未知实例返回 `S4_DROP_UNKNOWN`，空背包端口返回 `S4_PICKUP_INVENTORY_MISSING`。

`IS4InventoryPort.TryAdd` 必须对单次添加表现为原子成功/失败；S4 服务只根据返回值更新掉落实例余量，不丢弃未领取物。

## 6. 接口四：地图发现、POI 与存档迁移

接口：`IS4MapDiscovery` 与 `IS4SaveMigration`

```csharp
S4PoiStateSnapshot GetState(string poiId);
S4PoiResult Discover(string poiId);
S4PoiResult SetMarked(string poiId, bool marked);
S4MapSaveSnapshot Capture();
bool TrySetActiveRegion(string regionId, out string error);
S4MapRestoreResult Restore(S4MapSaveSnapshot snapshot);
S4MapRestoreResult ImportS2(S4LegacyS2AreaSnapshot legacy);
```

发现规则：

- 已知 POI 的首次 `Discover` 幂等成功；重复发现返回 `S4_POI_ALREADY_DISCOVERED`；
- 只有已发现 POI 才能 `SetMarked(..., true)`，否则返回 `S4_POI_STATE_INVALID`；
- `Capture` 使用 `MapSaveVersion=1`，保存当前区域和已知/未知 POI 状态；
- `Restore` 先迁移，再验证区域、POI 空值和重复 ID；任何失败均不提交候选状态，现有地图状态保持不变；
- 版本 `0 → 1` 迁移保留状态；未来不支持版本返回 `S4_SAVE_VERSION_UNSUPPORTED`；
- 未知 POI 恢复后保留 `Known=false`，不得静默丢弃；
- `ImportS2` 将 S2 的 `ShallowsDiscovered` 和 `PoiDiscovered` 幂等映射到 `s4.shallows.salvage_01` 和 `s4.garbage_current.wreck_01`；不修改 S1/S3 的 schema 202。

## 7. 错误码与事务原则

错误码集中定义在 `S4ErrorCodes`。核心码包括：

- 区域：`S4_REGION_UNKNOWN`、`S4_REGION_TRANSITION_REJECTED`；
- 伤害：`S4_DAMAGE_INVALID`、`S4_DAMAGE_TARGET_UNKNOWN`、`S4_DAMAGE_ALREADY_SETTLED`；
- 掉落：`S4_DROP_REQUEST_INVALID`、`S4_DROP_ALREADY_GENERATED`、`S4_DROP_UNKNOWN`；
- 拾取：`S4_PICKUP_NO_SPACE`、`S4_PICKUP_PARTIAL`、`S4_PICKUP_CONSUMED`；
- 地图/存档：`S4_POI_UNKNOWN`、`S4_POI_ALREADY_DISCOVERED`、`S4_POI_STATE_INVALID`、`S4_SAVE_VERSION_UNSUPPORTED`、`S4_SAVE_DUPLICATE_POI`、`S4_SAVE_REGION_INVALID`。

接口失败必须保持已有状态不变；重复调用不得复制区域、死亡、掉落、POI 或奖励。内容系统负责调用契约，不得绕过接口直接改写其持久化状态。

## 8. 依赖与实现边界

- `Aqua.S4.Runtime` 当前引用 `Aqua.S0.Runtime`、`Aqua.S1.Runtime`、`Aqua.S2.Runtime`、`Aqua.S3.Runtime`；
- S1 背包通过适配器接入，S4 不把具体 S1 库存实现写进掉落服务；
- 不改写 S1/S3 的 schema 202；S4 地图状态使用独立 `MapSaveVersion=1`；
- 内容接入按 S4-001 区域规则/内容表 → S4-002 灰盒 → S4-003～008 的顺序推进；
- 新增场景、Prefab、Sprite、Tilemap、UI、特效或宣传图前，必须先遵守仓库 `AGENTS.md`、全游戏美术规范及锁定母版图要求。

## 9. 契约验证

- 定向 S4 契约 EditMode：**5/5 通过**；
- 全量 EditMode（加入 S4 测试后）：**329/329 通过**；
- 证据：`Evidence/S4_Contract_EditMode_20261006_final.xml`、`Evidence/S4_Contract_EditMode_20261006_final.log`、`Evidence/S4_All_EditMode_20261006_final.xml`、`Evidence/S4_All_EditMode_20261006_final.log`。

这组测试验证区域生命周期、死亡只结算一次、掉落自动登记/重复保护、部分堆叠领取与余量保留、POI 发现幂等、未知 POI 恢复、版本 0→1 迁移及 S2 兼容导入。

## 10. 版本规则

`S4-IF-1.0` 冻结后，任何破坏字段、ID、状态转换、错误码或幂等语义的变更必须升级接口版本并提供迁移/兼容测试。新增区域或 POI 可以追加稳定 ID，但不得复用或重命名已发布 ID。
