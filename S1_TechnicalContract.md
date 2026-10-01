# S1 技术接口、数据结构和集成契约

版本：S1-Repair-1.0（2026-10-01 审计修订）  
状态：本轮接口和兼容规则冻结；实现已补，最终集成/测试/构建签收待验证。原“接口已冻结”不再用来证明历史代码曾实现接口。  
当前状态：[S0_S1_修复台账.md](S0_S1_修复台账.md)；完整修复裁决：[S0_S1_修复契约.md](S0_S1_修复契约.md)。

## 1. 增量原则

S1 在 S0 Unity 6000.0.84f1 URP PC 工程上增量实现。S0 输入动作、`S0WorldState`、`S0InputService`、`S0SaveService`、S0 场景和 S0 测试默认只读。S1 通过 `Assets/Scripts/S1/**` 适配层消费 S0 接口，不在 S0 单例中塞入生存逻辑，不修改 S0 数据资产。

本轮用户审计修复授权例外：按独占任务边界修复 S0 存档验证/最小样例/错误恢复，并在输入抽象层追加物品使用动作；旧动作名称与调用保持兼容。保留现有未提交 S2 修复及其资产，不重置为历史 S1。

Windows Player 的启动契约为 `Boot → Title → S1Gameplay`。构建脚本必须把 Build Settings 中全部启用场景写入 Player，并确保 `Boot` 排在第一位；禁止只构建 `S1Gameplay`。

**标题流（2026-09-29 用户产品决策，取代本契约 1.0 版"Enter 默认进入 TestScene"条款）**：产品只有一个游戏入口。标题主菜单"开始新游戏/继续游戏"（Enter/E/鼠标）一律进入 `S1Gameplay`：新游戏建立全新 S1 档，继续游戏读取 `s1_slot0.json`；S0 `TestScene` 降级为标题左下角鼠标点击的"S0 测试场（开发回归）"开发者入口，不再出现在主提示中；独立的"按 B 进入 S1"入口已移除。路由通过 S0 程序集接口 `ITitleGameSource` 实现（S0 定义、S1 实现，依赖方向不反转），标题场景必须恰好挂载一个实现该接口的 S1 组件。S0 自动测试改经开发者入口或直接加载 `TestScene` 保持 S0 回归覆盖。

## 2. 运行时接口

```csharp
public interface IS1Inventory
{
    float CurrentWeight { get; }
    float Capacity { get; }
    bool TryAdd(string itemId, int quantity, out string error);
    bool TryRemove(string itemId, int quantity, out string error);
    int Count(string itemId);
}

public interface IS1SurvivalState
{
    S1VitalsSnapshot Vitals { get; }
    void Tick(float gameSeconds);
    bool TryConsume(string itemId, out string error);
    void ApplyDamage(float amount, string sourceId);
}

public interface IS1SalvageService
{
    bool TryStartSalvage(string targetId, Vector3 origin, Vector3 facing, out string error);
    bool IsBusy { get; }
    event Action<S1SalvageResult> Completed;
}

public interface IS1ProductionService
{
    bool TryBuild(string recipeId, Vector3 anchor, out string error);
    bool TryStartPurification(string purifierId, out string error);
    event Action<S1ProductionResult> Completed;
}

public interface IS1Clock
{
    double GameSeconds { get; }
    bool IsNight { get; }
    float DayProgress { get; }
}

public interface IS1SaveService
{
    S1SaveResult Save(S1SaveData data, string path = null);
    S1SaveResult Load(string path = null);
}
```

真实实现：`S1Inventory : IS1Inventory`、`S1SurvivalRuntime : IS1SurvivalState`、`S1SalvageRuntime : IS1SalvageService`、`S1ProductionRuntime : IS1ProductionService`、`S1ClockRuntime : IS1Clock`、`S1SaveService : IS1SaveService`。声明在 `S1Interfaces.cs`，领域服务在 `S1RuntimeServices.cs`，管理器通过公开 `InventoryService/SurvivalService/SalvageService/ProductionService/Clock/SaveService` 调用。适配服务必须承担真实校验/事务/事件，空接口存在不是验收。

`S1VitalsSnapshot` 是只读数值快照；事件值带时间、场景、目标/配方/设施、结果码和独立拷贝的物资列表。生产 `Completed` 表示产物实际入库或设施生效；额外 `Processed` 表示加工计时完成进入待领取。满库存/离范围等待不能重复扣材料或重复触发事件。

为兼容现有 S2，保留管理器 `Inventory/Vitals/Player` 和 `PrimaryActionOverride/InteractOverride/BuildActionOverride/SaveExtender/RestoreNotifier/DeathExtender`，它们访问同一根状态，不能生成第二份库存或双重 Tick。保留具体类型属性是明确过渡桥，不表示已完成所有系统解耦。

输入沿用 S0 的 `Move/Aim/Interact/PrimaryAction/Dodge/Inventory/Build/Pause` 及既有相机动作；新增可选抽象 `UseFood(F)/UseWater(G)/UseMedicine(H)`。Tab 物品面板用鼠标操作存 1/取 1/丢 1。`Dodge` 消耗动作在 S2 承接，独立 S1 不冒称已实现。`S1Gameplay` 输入服务引用 `Assets/InputSystem_Actions.inputactions`；游戏逻辑只能消费抽象动作。验收驱动器可以注入 Input System 设备事件，不能直接调用业务方法完成黄金路径。

共享相机接口使用 `S0IsoCamera`，投影必须为正交，俯视角来自 S0 配置的 45°~60° 范围。缩放通过正交尺寸实现；不得退回透视相机。

## 3. 数据模型

所有 S1 配置使用稳定字符串 ID、`schemaVersion`、来源、用途和数值上下限：

- `S1ItemDefinition`：ID、重量、最大堆叠、来源/用途、污染/饮用标记、`hpRestore/hungerRestore/thirstRestore`。
- `S1RecipeDefinition`：ID、输入/输出列表、生产秒数、设施需求；设施输出由对应设施定义关联。
- `S1ConfigData`：生存上限、衰减/阈值/恢复、复活值、随身硬容量 20/仓储 60、时钟、射程/瞄准/冷却、交互距离和基础视野；历史 `overweightMaxPenalty` 不参与当前硬容量玩法。
- 场景 `S1SalvageTarget`：固定目标 ID、序列化掉落及水源保障；`S1SalvageState` 保存领取/冷却。原文中的独立 `S1SalvageTable/S1VitalConfig/S1SceneDefinition` 没有作为同名类交付，本轮正式收敛为配置与场景数据组合，不能列为已存在类型。
- `S1EnemyDefinition`：ID、HP、速度、攻击距离、伤害、前摇、掉落和首晚数量上限。
- `S1FacilityDefinition`：ID、recipeId、名称、历史名 `localAnchor`（实际世界坐标）、interactionRadius；实际状态在 `S1FacilityState`。固定锚点本轮交付，自由网格/占地编辑器延期。
- `S1ProductionState`：active、productionId、remainingSeconds、facilityId、anchor、readyToClaim；同一单队列保存设施/工具/净水生产，不忽略配置耗时。
- `S1SaveData` 及嵌套状态：随身/仓储、设施、生产、回收、首水、夜晚死亡基线和目标冷却；S2 扩展字段保留。

校验器拒绝空/重复 ID、空数组/空元素、负重量/非法数量、非有限数值、负生产时间、未知配方物品/设施引用、重复锚点、实际 `enemies[].attackWindup` 小于 0.7 秒及非法属性/范围/复活值。默认日长 1440 秒；允许正的配置日长，白天小于总日长，夜晚由差值给出。实际消费的 `enemies[]` 是敌人数值权威，不能只验证历史顶层副本。字符串来源/用途校验不代替运行资源链测试。

## 4. 存档和兼容

S0 schema `1` 的 `s0_slot0.json` 独立保留。当前 S1/S2 共享槽 `s1_slot0.json` 写入 schema **201**，读取历史 100/200 后在内存显式迁移；拒绝未知未来版本。保留温度、天气、枪械/弹匣/换弹/冷却、发现状态、火堆等现有 S2 字段。SHA256 信封与临时文件原子替换保留上一有效 `.bak`，坏主档不能覆盖唯一有效备份。

201 必需字段包括原场景/位置/朝向/时间/属性/设施/生产/进度，新增 `playerDead/deathCount/storage/hasObtainedPollutedWater/observedNight/nightDeaths`、`recoveryCrate.position` 和完整 7 条 `salvageTargets`：`S1_Salvage_01..05`、`S2_AmmoBox`、`S2_MedkitCrate`。`S1SaveData.CreateDefaultSalvageStates()` 创建独立默认快照，反序列化必须先用 null 哨兵，不能用默认列表掩盖缺失字段。`progressFlags.nightEncountered` 记录追加夜间遭遇。旧目标无冷却记录时一次性迁移为刷新态并报告，不伪造旧证据。

玩家死亡/复活与回收箱剩余物资分开保存；旧档正 HP 按存活恢复，旧 HP 零按配置复活，非法负值/非有限拒绝。`recoveryItems` 与 `recoveryCrate.items` 的兼容镜像须一致，不能重复合并。候选库存/仓储和场景视图准备、完整配置引用/容量/锚点/S2 状态验证都成功后才提交根状态；任何失败不改原运行态、阻止自动写回槽位并报告。

标题继续默认读取 `s1_slot0.json`，验收允许显式 `-aquaSavePath` 指向独立测试档；不能接触正式档。主档失败时仅使用同样通过完整校验的备份并明确报告，主备皆坏则保留文件并拒绝恢复。S0 档仍只服务开发回归入口，不被 S1 覆盖。

## 5. 场景与程序集

- `Assets/Scripts/S1/**`：S1 运行时代码，建议程序集 `Aqua.S1.Runtime`，仅引用 `Aqua.S0.Runtime` 和 Input System。
- `Assets/Data/S1/**`：JSON/ScriptableObject 数据及校验输入。
- `Assets/Scenes/S1/S1Gameplay.unity`：唯一 S1 可玩场景；不得改写 S0 场景内容。
- `Assets/Prefabs/S1/**`、`Assets/Art/S1/**`：S1 占位资源。
- `Assets/Tests/EditMode/S1/**`、`Assets/Tests/PlayMode/S1/**`：S1 测试程序集和测试。

场景中只允许一个 S1 输入消费器、一个 S1 时钟、一个 S1 运行时状态根、一个 S1 存档服务根。S0 `S0GameplayController` 不在 S1Gameplay 场景中负责世界交互；若必须复用暂停能力，使用适配器，不双重消费 `Interact`/`Pause`。

`S1VisionController` 仅独立 S1 模式启用，夜间9m/白天18m/工作台附属基地灯14m均读配置；S2 模式使用其既有天气视野，禁止叠加。S1 第一次遭遇及首夜夜外追加遭遇都使用同种敌人，最多一个同时活跃、首日最多两次，持久化夜遭遇标记。

## 6. 错误码和事件

稳定错误语义包括 `S1_ITEM_UNKNOWN/S1_INVENTORY_FULL/S1_STACK_LIMIT/S1_POLLUTED_WATER_UNSAFE/S1_TARGET_OUT_OF_RANGE/S1_TARGET_BUSY/S1_INVALID_DIRECTION/S1_ORIGIN_INVALID/S1_FACILITY_OUT_OF_RANGE/S1_RECIPE_MISSING/S1_ITEM_INSUFFICIENT/S1_INVALID_ANCHOR/S1_PRODUCTION_BUSY/S1_SAVE_REJECTED/S1_SAVE_CORRUPT/S1_SAVE_VERSION_UNSUPPORTED`。失败不改变材料/产物/保障/设施/属性；暂停取消打捞并保存，保存失败不可提示“已保存”。输入与结果日志带 runId、时间、场景、目标、结果、数量变化及准确提交/构建绑定。

## 7. 性能和集成门

S1 继续使用 60 FPS 上限和低成本素材；不得通过关闭关键反馈/校验伪造性能通过。集成顺序为规则与接口裁决 → 独立角色实现 → 合并编译 → S0/S1/S2 自动回归 → 实际 Player 输入闭环与关闭重开 → 十次有事件的跑测 → 性能/截图/状态签收 → 准确提交及构建冻结。

原预设十次模型无数值验收资格。8x AI 输入回归不等于 1x 耗时体验，AI 正常速度样本不等于真人新手成功率；不满足的门保持待验证。S0/S1 原合并提交历史不能补造为分别冻结；本轮建立真实的新修复基线和范围签收记录。
