# S2 技术接口、数据结构和集成契约

版本：S2-1.0 冻结
状态：接口冻结；延续 `S1_TechnicalContract.md` v1.1 全部有效条款

## 1. 增量原则与程序集

- 新程序集 `Assets/Scripts/S2/**` → `Aqua.S2.Runtime`，引用 `Aqua.S0.Runtime`、`Aqua.S1.Runtime`、`Unity.InputSystem`；依赖方向 S2→S1→S0，禁止反向。
- S1 程序集只允许两处**加法扩展**（文件锁控制）：
  1. `S1GameManager` 新增静态委托钩子 `PrimaryActionOverride`、`BuildActionOverride`（返回 true 表示已消费），供 S2 注册手枪射击与火堆建造，S1 原逻辑保持默认路径。
  2. `S1SaveData`/`S1SaveService`：schema 100→200，新增体温/天气/武器/弹药/发现标记字段，读取 100 旧档补默认值。
- S0 程序集与 S0 场景零修改。

## 2. 输入

- 冻结 8 动作之外**新增 1 个动作**：`Weapon`（绑定 `<Keyboard>/1`、`<Keyboard>/2`），用于武器位切换。`S0InputService` 对 Weapon 做可选查找（缺失不阻塞 IsReady），`InputActionId` 新增 `Weapon`。
- `Assets/InputSystem_Actions.inputactions` 为唯一被修改的输入资产；`S0InputAssetContractTests` 同步更新冻结动作清单（8+1）。
- Dodge（已有绑定）由 S2 消费，S0/S1 不变。

## 3. 运行时接口（S2）

```csharp
public static class S2ConfigRuntime { Initialize/Current/IsReady }          // Assets/Data/S2/S2Config.json
public sealed class S2WeatherController  // 状态机 Clear/Warning/Rain；预警>=30s；时长区间随机；提供 IsRaining/Phase/Remaining
public sealed class S2ColdController     // 体温 tick：暴雨/雨衣/火堆/阈值；写入 S1 vitals 同档
public sealed class S2WeaponRuntime      // 武器位(1工具/2手枪)、弹药、弹匣、换弹、射击；PrimaryActionOverride 注册者
public sealed class S2DodgeController    // Dodge 短冲刺：耐力消耗/冷却/寒冷减恢复
public sealed class S2Ambusher           // 伏击型敌人：潜伏/警戒/扑击前摇/回归
public sealed class S2VisionController   // 夜晚/暴雨/火堆视野：径向暗罩 + 雾 + 环境光
public sealed class S2AreaController     // 浅滩/兴趣点发现标记（progressFlags 扩展）
public sealed class S2HudController      // 天气栏/体温/武器栏/发现提示（OnGUI，S1 HUD 模式延续）
public sealed class S2GameplayController // S2 系统根：组合上述控制器，驱动 tick 与存档扩展
public sealed class S2Campfire : S1Facility 兼容设施（火堆，S1 建造链第 4 位经 BuildActionOverride）
```

- 手枪射击命中判定：射线（玩家→Aim 屏幕方向），射程内首个敌人受击；未命中消耗弹药照常（换取简单可靠）。
- `S1Enemy` 行为不变；伏击型为独立类，不继承鲨鱼。

## 4. 数据模型（Assets/Data/S2/S2Config.json，schemaVersion 1，全配置化）

- weather: firstRainEarliest 480 / warnSeconds 30 / rainDuration 120~300 / clearDuration 480~900
- cold: tempMax 100 / rainDrainPerMin 2.0 / coatDrainPerMin 1.0 / recoverPerMin 0.5 / fireRecoverPerMin 6.0 / fireRadius 4 / coldThreshold 90 / severeThreshold 70 / severeHpPerMin 1.5
- weapons: pistol {damage 15, range 14, fireInterval 0.5, magSize 6, reloadSeconds 2.0} / startingAmmo 6
- recipes2: ammo_pack {metal 1 → ammo 6}、raincoat {fiber 4 + plastic 2}（工作台）
- ambusher: {hp 30, damage 15, alertRadius 8, windup 1.0, pounceSpeed 5.0, chaseSeconds 6, rainAttractFactor 2}
- dodge: {staminaCost 20, duration 0.25, speedFactor 2.6, cooldown 2.0, staminaRegenPerSec 6}
- vision: {day 18, night 9, rain 12, fire 4}
- areas: shallows (7,0,5,r7) / poi (8,0,8,r5)
- 校验器拒绝：负值/非有限/区间越界（暴雨持续须在 120~300 等）、未知 ID。

## 5. 存档（延续 S1 信封与原子替换）

- schema 200 新增：temperature、weaponSlot、ammoCount、reloadRemaining、weather {phase, remaining}、temperature、discovered {shallows, poi}、facility campfire 状态。
- 读取 schema 100：新字段默认值迁移（体温 100、晴天、1 号位、未发现），不覆盖、不丢失、不迁移 S0 档。

## 6. 场景与资源

- `S1Gameplay.unity` 为唯一可玩场景，S2 内容以 `Assets/Editor/S2SceneBuilder.cs` 增量添加：兴趣点高价值目标（弹药箱/药品箱）、火堆锚点、区域标记、S2 根对象；场景锁归 S2SceneBuilder。
- 音频：程序化生成的占位 WAV（雨声循环、命中、建造完成），`Assets/Art/S2/Audio/**`；仅此三个，不扩展。
- 构建脚本沿用 `S1BuildScript`（全部启用场景 + Boot 首位）；不新增构建入口。

## 7. QA 与性能门

- EditMode：S2 配置校验、体温/天气状态机、弹药经济、存档 200/100 兼容。
- PlayMode：S2 黄金路径（含暴雨、射击、闪避、发现）+ S0/S1 全量回归保持绿。
- 性能：延续 60 FPS 上限；新增暗罩/雾为单贴图单 Pass 级成本；真机冒烟沿用 `-aquaSmokeS1`。
- 文件锁：见 `S2_执行台账.md` 开篇表。
