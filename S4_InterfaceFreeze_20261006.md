# S4 四类接口冻结记录

- 冻结标识：`S4-IF-1.0`
- 冻结日期：2026-10-06（Asia/Shanghai）
- 地图存档版本：`1`
- 状态：**已冻结；S4 技术开发正式开工**
- 完整契约：`S4_TechnicalContract.md`

## 1. 冻结的四类边界

| 类别 | C# 边界 | 已冻结的核心语义 |
|---|---|---|
| 区域生命周期 | `IS4RegionLifecycle` | 四个稳定区域 ID；加载/完成加载/激活/休眠/卸载状态机；同一时刻一个 Active 区域；非法转换可诊断 |
| 敌人伤害与死亡 | `IS4DamageTarget` | 有限正伤害；目标匹配；生命归零；死亡事件只触发一次；死亡后重复伤害不再结算 |
| 掉落与原子拾取 | `IS4DropService` + `IS4InventoryPort` | `drop:{sourceId}:{eventId}` 实例 ID；生成自动登记；重复保护；背包不足保留余量；支持部分堆叠领取 |
| 地图发现/POI/迁移 | `IS4MapDiscovery` + `IS4SaveMigration` | POI 首次发现幂等；标记前置条件；未知 POI 保留；地图版本 0→1；未来版本拒绝；S2 兼容导入 |

## 2. 冻结的稳定数据

区域：`shallows`、`mangrove`、`garbage_current`、`skyline_ruins`。

POI：`s4.shallows.salvage_01`、`s4.mangrove.camp_01`、`s4.garbage_current.wreck_01`、`s4.skyline_ruins.landmark_01`。

禁止：用显示名称、场景名或临时序号替代这些持久化 ID；禁止复用已冻结 ID 表示别的区域/POI。

## 3. 冻结证明

- 实现目录：`Assets/Scripts/S4/`；
- 测试目录：`Assets/Tests/EditMode/S4/`；
- 定向契约测试：`Evidence/S4_Contract_EditMode_20261006_final.xml`，5/5；
- 全量 EditMode：`Evidence/S4_All_EditMode_20261006_final.xml`，329/329；
- 测试修复包括 FakeInventory 容量构造和“Generate 自动登记后 Register 重复拒绝”语义校正。

当前工作区没有为 S4 创建 Git commit；冻结通过契约版本、源码路径、测试证据和本记录建立。后续若破坏接口或语义，必须升级版本，不得静默修改 `S4-IF-1.0`。

## 4. 开工范围

立即允许：

1. S4-001 四区域规则与内容表；
2. S4-002 区域技术灰盒、入口、普通资源点、危险点、高价值点、撤离路线和地标；
3. 在接口之上接入环境威胁、宝箱/掉落、精英/BOSS 原型、地图 UI 和存档；
4. 为每个新增内容编写契约/回归测试。

尚未完成：S4 四区域完整内容、最终美术、宝箱四档平衡、精英/BOSS 内容、S4-007 数值平衡、S4-008 完整 QA/性能验收。

## 5. 变更控制

- `S4-IF-1.0` 的方法名、字段、稳定 ID、状态转换、错误码和幂等原则视为冻结；
- 新增可选字段优先保持向后兼容；
- 破坏性变更必须生成 `S4-IF-2.x` 或更高版本并带迁移测试；
- 不得用概念图、灰盒截图或自动探针失败摘要冒充人工/最终美术验收。
