# S0 技术接口与目录契约

版本：S0-1.0  
阶段：S0 工程底座与可运行空壳  
执行角色：技术架构 AI（总控代行）  
状态：待总控集成验收

## 0. 工程基线

- Unity Editor：`6000.0.84f1`，Windows Standalone 目标。
- 渲染：URP（使用 Unity 6 对应的 `com.unity.render-pipelines.universal` 版本，由 Unity 项目模板锁定，不手工混用其他版本）。
- 输入：`com.unity.inputsystem`，代码只消费动作抽象，不直接调用 `UnityEngine.Input`、键盘、鼠标或手柄 API。
- 单机：不安装、不引用网络、账号、支付、广告、云存档、Android 或联机包。
- 渲染/物理：3D URP、Y 轴向上、XZ 可行走平面、默认米制物理；S0 使用共享材质和低成本灰盒。
- 分辨率基线：1920x1080；允许 1280x720 和窗口 960x540 回归；PC 键鼠优先，手柄动作抽象保留。
- PC 帧 pacing：按 `S0_NumericSpec.md` 由 `S0NumericConstants.TargetFrameRate` 统一提供 60 FPS 上限；当前 Windows PC 配置关闭 VSync，因此启动时必须显式应用该上限。
- 工程应启用可编译脚本、Windows Standalone 构建模块，编辑器/玩家日志可写入结构化事件。

## 1. 目录与程序集边界

工程根目录只允许 Unity 标准目录和项目文档：

```text
Assets/
  Art/S0/              # S0 灰盒材质、网格、占位资源
  Data/S0/             # S0 配置/样例/校验输入
  Prefabs/S0/          # 角色、木筏、交互点、阻挡体、UI Prefab
  Scenes/S0/            # Boot、Title、TestScene、Error 入口场景
  Scripts/
    Core/              # 状态、时钟、日志、错误码、公共接口
    Input/             # Input System 适配和动作读取
    Player/            # 角色移动、Aim、相机目标接口
    Interaction/       # 静态交互接口/判定/结果
    SceneFlow/         # 场景状态与加载
    Save/              # S0 最小存档
    Data/              # S0 数据模型和校验器
    UI/                # 调试/HUD/暂停/错误显示
  Tests/EditMode/      # 纯 C# 数据、输入、边界、存档测试
  Tests/PlayMode/      # 场景启动、移动、交互、暂停、场景切换测试
Packages/manifest.json
ProjectSettings/
README.md
S0_*.md（项目根的阶段规格与报告）
```

程序集只允许按职责拆分，不创建巨型单例程序集：

| 程序集 | 允许引用 | 责任 | 禁止引用 |
|---|---|---|---|
| `Aqua.Core` | UnityEngine 基础 | 状态、错误码、日志、时间、公共 ID/结果 | InputSystem、UI、场景具体对象 |
| `Aqua.Input` | `Aqua.Core`、InputSystem | 动作绑定、设备来源、输入焦点、归一化 | Player/Interaction/Save 实现 |
| `Aqua.Data` | `Aqua.Core` | S0 配置 DTO、字段校验、版本字段 | 场景对象、UI |
| `Aqua.Save` | Core、Data | 原子写入、校验、版本检查、恢复 | 直接读取 Input/SceneView |
| `Aqua.SceneFlow` | Core、Save | 顶层状态、场景加载、暂停/错误流 | 角色运动细节 |
| `Aqua.Player` | Core、Input、Data | 移动、Aim、边界约束、相机目标 | Save 文件 IO、具体 UI |
| `Aqua.Interaction` | Core、Input、Data | 可交互查询、结果码、静态目标 | 生存/战斗/资源系统 |
| `Aqua.UI` | Core、Input、SceneFlow、Interaction | 状态/HUD/暂停/错误呈现 | 修改游戏状态数据 |

S0 可先使用单程序集实现，但源码目录和依赖方向必须与表一致；后续拆分不得改变公共接口名。

## 2. 场景与入口

| 场景 ID/文件 | 职责 | Build Settings 顺序 |
|---|---|---:|
| `Boot` / `Assets/Scenes/S0/Boot.unity` | 初始化日志、版本/构建标识、配置校验并进入 Title | 0 |
| `Title` / `Assets/Scenes/S0/Title.unity` | 开始、继续、退出；不更新游戏世界 | 1 |
| `TestScene` / `Assets/Scenes/S0/TestScene.unity` | S0 唯一可玩灰盒，载入角色/相机/木筏/阻挡体/交互点/HUD | 2 |
| `Error` / `Assets/Scenes/S0/Error.unity` | 显示错误码、上下文和返回 Title/退出 | 3 |

`GameBootstrap` 只在 Boot 创建一次，通过显式生命周期管理；禁止在每个场景重复创建 GameManager、EventBus、Input、Save 或日志单例。场景加载期间不允许两个可玩世界同时更新。

## 3. 顶层状态与公共接口

### 3.1 状态

```csharp
public enum GameStateId { Boot, Title, Loading, Gameplay, PauseMenu, Error }
```

状态必须互斥。`Gameplay` 之外禁止角色位移、Aim 世界更新、交互副作用和游戏时间推进。状态变化必须由 `IGameStateService` 发出并记录来源、目标、场景、时间和结果码。

```csharp
public interface IGameStateService
{
    GameStateId Current { get; }
    bool TryTransition(GameStateId target, StateTransitionContext context, out ErrorCode error);
    event Action<GameStateId, GameStateId, StateTransitionContext> Changed;
}
```

### 3.2 输入

动作 ID 必须与产品契约一致：`Move`、`Aim`、`Interact`、`PrimaryAction`、`Dodge`、`Inventory`、`Build`、`Pause`。`IInputService` 输出设备、焦点和动作事件：

```csharp
public interface IInputService
{
    Vector2 Move { get; }
    AimSample Aim { get; }
    InputDeviceKind Device { get; }
    bool WasPressed(InputActionId action);
    bool IsHeld(InputActionId action);
    bool WasReleased(InputActionId action);
    void SetWorldInputEnabled(bool enabled);
    event Action<InputActionId, InputDeviceKind> ActionObserved;
}
```

暂停/失焦必须清零 `Move`；UI 焦点或非 Gameplay 状态时，世界动作只返回 `INPUT_IGNORED_STATE`。

### 3.3 角色移动、Aim 与相机

```csharp
public interface IPlayerMotor
{
    Vector3 Position { get; }
    Vector3 Facing { get; }
    bool TryMove(Vector2 normalizedMove, float deltaTime, out MoveResult result);
    void StopImmediate();
}

public interface IAimProvider
{
    Vector3 Facing { get; }
    bool HasValidAim { get; }
    void ApplyAim(AimSample sample);
}

public interface ICameraTarget { Transform FollowTarget { get; } }
```

实现必须使用 `S0_NumericSpec.md` 的单位、速度、死区、边界和相机范围；相机只跟随目标，不把输入逻辑复制到相机脚本。

### 3.4 交互

```csharp
public interface IInteractable
{
    string Id { get; }
    bool CanInteract { get; }
    Transform Anchor { get; }
    InteractionAvailability Check(in InteractionContext context);
    InteractionResult Interact(in InteractionContext context);
}

public interface IInteractionService
{
    IInteractable CurrentTarget { get; }
    InteractionAvailability Query(PlayerContext player);
    InteractionResult TryInteract(PlayerContext player);
}
```

S0 测试交互的成功结果只能更新确认文本/调试计数和日志；不得修改资源、库存、时间、场景或奖励。

### 3.5 场景、暂停与日志

```csharp
public interface ISceneFlowService
{
    string ActiveSceneId { get; }
    bool IsLoading { get; }
    Task<SceneLoadResult> LoadAsync(string sceneId, SceneLoadReason reason);
    void RequestPause();
    void RequestResume();
}

public interface IStructuredLogger
{
    void Write(LogEvent evt);
}
```

场景重复请求必须去重；失败必须携带 `SCENE_LOAD_FAILED`、场景 ID、阶段、原因和耗时并转入 Error。

## 4. 错误码与结果结构

稳定语义码：`OK`、`INPUT_IGNORED_STATE`、`TARGET_NONE`、`TARGET_OUT_OF_RANGE`、`TARGET_UNAVAILABLE`、`SCENE_LOAD_FAILED`、`SAVE_REJECTED`、`SAVE_CORRUPT`、`SAVE_VERSION_UNSUPPORTED`、`FOCUS_LOST`。可以使用 C# enum，但日志/存档必须能输出同名字符串。

所有结果包含：`code`、`messageKey`、`sceneId`、`state`、`frameOrTimestamp`、`requestId`；失败不得通过默认值伪装成功。

## 5. S0 最小数据与存档

数据模型只保留后续扩展需要的稳定 ID 和版本字段，不启用玩法：

```text
S0Config
  configVersion:int
  buildId:string
  worldUnitMeters:float
  playerMoveSpeed:float
  interactionRadius:float
  cameraDefaults:{ yaw, pitch, distance, minDistance, maxDistance }

S0Save
  schemaVersion:int = 1
  buildId:string
  sceneId:string
  position:{ x, y, z }
  facing:{ x, z }
  runtimeSeconds:double
  checksum:string
```

`Item/Recipe/PlayerStat/Enemy/Region/Drop/Building` 的完整数据定义留到 S0-007 的最小占位模型，S0 只验证稳定 ID、来源、版本和字段校验，不生成可玩资源或敌人数据。

`ISaveService` 必须提供 `SaveAsync(S0Save)`、`Load()`、`Validate()`，保存只接受合法场景和边界内坐标；写入使用临时文件+原子替换或等效机制；未知版本、缺失字段、校验失败和场景不存在分别返回对应错误码。正式存档与临时存档路径必须分离，路径由平台持久化目录解析，禁止硬编码用户目录。

## 6. 文件锁与任务边界

| 任务 | 唯一可写边界 | 依赖 | 禁止 |
|---|---|---|---|
| S0-005 工程骨架 | `Assets/` 基础结构、`Packages/`、`ProjectSettings/`、`.gitignore`、`README.md` | S0-004 | 修改 S0 规格、完整玩法管理器、联网/商城/账号 |
| S0-006 输入/角色/相机 | `Assets/Scripts/Input/`、`Player/` 及其测试 | S0-004、S0-005 | 修改场景、存档 IO、数据表 |
| S0-007 数据/存档 | `Assets/Scripts/Data/`、`Save/`、`Assets/Data/S0/` 及其测试 | S0-004、S0-005 | 修改输入/角色/场景、添加玩法数据 |
| S0-008 场景/UI 集成 | `Assets/Scenes/S0/`、`Assets/Prefabs/S0/`、`Assets/Art/S0/`、`Assets/Scripts/UI/` | S0-003、S0-005~007 | 改公共接口、添加资源/战斗/生存/建造 UI |
| S0-009 QA/性能 | `S0_TestReport.md`、`S0_PerformanceBaseline.md`、缺陷附件 | S0-005~008 | 默认修复代码、降低验收、吞异常 |
| S0-010 验收 | `S0_StageReport.md`、本台账 | S0-009 | 进入 S1 或放宽门槛 |

同一公共脚本、场景、Prefab、数据表只有一个任务所有者；总控只在任务通过后集成，不让下游覆盖已有改动。

## 7. 编译、测试与集成顺序

1. S0-005 创建并打开 Unity URP 工程，确认包、脚本和场景可编译。
2. S0-006 与 S0-007 可在公共接口冻结后并行，但各自只改锁定目录。
3. S0-008 在两者通过后创建唯一 TestScene 和 Prefab，接入 S0-003 的坐标/视觉表。
4. 总控使用 Unity batchmode 编译 Windows Player，并运行 EditMode/PlayMode 测试。
5. S0-009 执行黄金路径、边界、存档、异常退出、分辨率和性能基线；手柄缺失必须明确记录未验证。
6. 任一阻塞/严重问题进入最小修复任务，原测试和相关回归必须重跑；未通过不得解锁 S0-010。

## 8. 工程创建命令约束

Unity Editor 路径由环境探测结果提供，不写入运行时代码。创建命令必须针对当前工作区，不覆盖已有文档：

```text
Unity.exe -batchmode -nographics -quit -createProject <workspace>
```

若目标目录已有非 Unity 文件，工程初始化只能向空的 Unity 子目录写入，再由总控审查合并；不得删除或覆盖现有文档。工程模板必须是 3D URP，完成后记录 Unity 版本、包版本和构建目标。

## 9. S0-004 自检

- 已映射产品契约的状态、动作、场景、错误码和存档字段。
- 已引用数值规格的米制、移动、相机、交互半径、存档容差和性能目标。
- 已冻结唯一目录、程序集、场景、接口和后续任务文件锁。
- 已明确禁止下一阶段玩法、网络、支付、Android 和未接入占位按钮。
- 未创建 Unity 工程、代码、场景或资源；S0-005 依赖本契约通过后启动。
