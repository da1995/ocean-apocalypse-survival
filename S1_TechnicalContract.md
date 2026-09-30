# S1 技术接口、数据结构和集成契约

版本：S1-1.1  
状态：接口冻结；启动链与标题流按 2026-09-29 用户产品决策更新（单入口标题流）；其余条款继续有效

## 1. 增量原则

S1 在 S0 Unity 6000.0.84f1 URP PC 工程上增量实现。S0 输入动作、`S0WorldState`、`S0InputService`、`S0SaveService`、S0 场景和 S0 测试默认只读。S1 通过 `Assets/Scripts/S1/**` 适配层消费 S0 接口，不在 S0 单例中塞入生存逻辑，不修改 S0 数据资产。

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

输入映射沿用 S0：`Move` 移动、`Aim` 指向、`Interact` 设施/拾取、`PrimaryAction` 抓钩/工具、`Dodge` 一次短闪避、`Inventory` HUD 面板、`Build` 建造面板、`Pause` 暂停。`S1Gameplay` 中的 `S0InputService` 必须引用 `Assets/InputSystem_Actions.inputactions`；S1 代码只能消费抽象动作，不直接读取 Unity 键鼠/手柄 API。

共享相机接口使用 `S0IsoCamera`，投影必须为正交，俯视角来自 S0 配置的 45°~60° 范围。缩放通过正交尺寸实现；不得退回透视相机。

## 3. 数据模型

所有 S1 配置使用稳定字符串 ID、`schemaVersion`、来源、用途和数值上下限：

- `S1ItemDefinition`：ID、重量、最大堆叠、来源、用途、可饮用/可制作标签。
- `S1RecipeDefinition`：ID、输入列表、输出列表、生产秒数、设施需求、锚点需求。
- `S1VitalConfig`：HP/饥饿/口渴/耐力上限、每日消耗、阈值、严重伤害、负重惩罚。
- `S1SalvageTable`：目标 ID、射程、打捞时长、冷却、保障掉落、随机掉落。
- `S1EnemyDefinition`：ID、HP、速度、攻击距离、伤害、前摇、掉落和首晚数量上限。
- `S1FacilityDefinition`：ID、占地、锚点类型、输入材料、功能和存档状态。
- `S1SceneDefinition`：场景 ID、出生点、基地半径、危险点、边界和撤离点。

配置校验必须拒绝空 ID、重复 ID、负重量/数量、非有限数值、生产时间小于 0、敌人前摇小于 0.7 秒、昼夜总时长不等于 1440 秒和超出本阶段范围的参数。

## 4. 存档和兼容

S0 schema `1` 的 `s0_slot0.json` 保留，不被 S1 覆盖。S1 使用独立 `s1_slot0.json`，schema `100`，信封沿用 S0 的 SHA256 + 临时文件原子替换语义。S1 存档必须包含：sceneId、位置/朝向、gameSeconds、vitals、inventory、facilities、production、recoveryCrate、progressFlags、buildId、schemaVersion。

标题"继续游戏"读取且仅读取 S1 存档（`s1_slot0.json`）；S0 存档仅服务 S0 回归与开发者入口，不迁移、不覆盖、不丢失。S1 未知版本、校验和错误、缺失必需字段返回明确错误并保留上一有效文件。

## 5. 场景与程序集

- `Assets/Scripts/S1/**`：S1 运行时代码，建议程序集 `Aqua.S1.Runtime`，仅引用 `Aqua.S0.Runtime` 和 Input System。
- `Assets/Data/S1/**`：JSON/ScriptableObject 数据及校验输入。
- `Assets/Scenes/S1/S1Gameplay.unity`：唯一 S1 可玩场景；不得改写 S0 场景内容。
- `Assets/Prefabs/S1/**`、`Assets/Art/S1/**`：S1 占位资源。
- `Assets/Tests/EditMode/S1/**`、`Assets/Tests/PlayMode/S1/**`：S1 测试程序集和测试。

场景中只允许一个 S1 输入消费器、一个 S1 时钟、一个 S1 运行时状态根、一个 S1 存档服务根。S0 `S0GameplayController` 不在 S1Gameplay 场景中负责世界交互；若必须复用暂停能力，使用适配器，不双重消费 `Interact`/`Pause`。

## 6. 错误码和事件

稳定错误语义：`S1_ITEM_UNKNOWN`、`S1_INVENTORY_FULL`、`S1_OVERWEIGHT`、`S1_POLLUTED_WATER_UNSAFE`、`S1_TARGET_OUT_OF_RANGE`、`S1_TARGET_BUSY`、`S1_RECIPE_MISSING`、`S1_MATERIAL_INSUFFICIENT`、`S1_INVALID_ANCHOR`、`S1_PRODUCTION_BUSY`、`S1_ENEMY_LIMIT`、`S1_SAVE_REJECTED`、`S1_SAVE_CORRUPT`、`S1_SAVE_VERSION_UNSUPPORTED`。事件至少包含时间、场景、调用者、目标 ID、结果码和数量变化；失败事件不能改变库存/设施/属性。

## 7. 性能和集成门

S1 继续使用 60 FPS 上限、对象数量和低成本材质策略；不得把性能优化建立在关闭关键反馈、跳过存档校验或减少攻击前摇读图上。集成顺序固定为：规则/数值/关卡/视觉签收 → 本契约签收 → 数据/占位资产 → 代码 → 场景集成 → S0 全量回归 → S1 QA → 10 次模拟 → 性能采样 → 阶段验收。
