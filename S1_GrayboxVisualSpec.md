# S1 灰盒、关卡和视觉规格

版本：S1-1.0  
状态：总控冻结；人工复验发现启动链路和投影配置阻塞，待 S1-R004~R008 修复回归

## 1. 场景职责

S1 在 S0 工程上增加独立 `S1Gameplay` 场景，保留 `TestScene` 供 S0 回归。S1Gameplay 仍使用 S0 的米制 XZ 平面、输入抽象和**正交等距相机**，不复制 S0 的输入或存档底座。Windows Player 必须从 S0 `Boot → Title` 启动，再由标题入口进入 S1；不得把 S1Gameplay 作为 Player 首场景。

布局顺序固定为：破木筏出生区 → 安全漂浮物带 → 半沉没维修船危险兴趣点 → 返航通道。出生点到首个保障漂浮物 6~8m；危险点距木筏 12~16m；抓钩 10m 射程允许从危险点边缘操作，但不能从出生点直接清空高价值点。危险点到木筏有 4m 宽无遮挡撤离线。

## 2. 灰盒对象和边界

| 对象 | 规格 | 反馈 |
|---|---|---|
| 破木筏 | 4x4m S0 木筏模块，出生中心 (-4,0.15,2) | 木色、四格轮廓、基地半径 3m |
| 漂浮物 | 直径 0.45~0.65m，Y=0.35，3 个保障点 + 2 个循环点 | 青白轮廓，命中/拉回时高亮 |
| 维修船兴趣点 | 8x4x2m 灰盒，中心 (8,0.4,8) | 工业橙锈色，危险点标记，不做最终模型 |
| 净水器 | 1x1x1.2m，木筏锚点 | 蓝绿色灯带，生产中/完成状态可辨 |
| 工作台/储物箱 | 各 1.2x1.2m，不可重叠 | 黄色边框，材料不足显示红色文本 |
| 变异鲨鱼 | 1.8x0.7x0.5m 占位体，水面 Y=0.4 | 红色攻击前摇圈，受击闪白 |
| 回收箱 | 0.8x0.8x0.8m，木筏出生点旁 | 紫橙色轮廓，已领取后消失 |
| 夜晚照明 | 木筏中心点光源半径 6m | 夜晚恢复基地可视范围，不做复杂后处理 |

场景可行走区沿用 S0 的有限边界，扩展危险点只在边界内；不得通过增大空平面伪造开放世界。所有碰撞体必须保留至少 0.35m 角色安全余量。

## 3. 视觉和反馈规则

相机为正交投影，俯视角固定在配置的 45°~60° 范围内，角色位于屏幕中心附近；禁止使用透视投影制造平视 3D 观感。滚轮缩放只改变正交尺寸，不改变俯视角或目标跟随关系。

风格延续 Clean Stylized Realism 灰盒：共享 URP 材质、平滑着色、硬表面轮廓、低成本占位。语义颜色固定：海面 `#1B5964`、木筏 `#8C6844`、玩家 `#F6A623`、可打捞 `#4DE1C1`、敌人 `#D9544D`、污染水警告 `#B48A45`、净化完成 `#7DE2FF`、设施完成 `#F2CF5B`、回收箱 `#C38CFF`。颜色必须有明度/轮廓冗余，不能只靠色相。

HUD 必须持续显示：HP、饥饿、口渴、耐力、负重、游戏时间/昼夜、当前目标、抓钩状态、污染水警告、净水器生产状态、最近一次事件和返回木筏提示。夜晚将视野半径由 18m 缩至 9m；照明设施将木筏局部恢复至 14m；不得遮挡敌人攻击前摇或互动目标。

## 4. 关卡节奏验收

1. 出生 30 秒内看到木筏、玩家、3 个安全漂浮物和返航方向。
2. 3~5 分钟内能通过保障掉落拿到污染水，未发现时 HUD 指向剩余保障点。
3. 危险兴趣点只提供基础药品、金属和敌人遭遇机会；至少有一个可选撤退点。
4. 夜晚前 HUD 提示回船，夜晚不把玩家锁在兴趣点；首晚最多一个同时存在敌人。
5. 设施放置只能落在木筏锚点，碰撞/重叠位置显示明确错误，不静默移动玩家或设施。

## 5. 资源替换边界

S1 占位资源可由最终资源替换，但不得改变根节点、包围盒、碰撞层、交互锚点、唯一 ID、攻击前摇读图或性能预算。S1 不创建动画状态机、复杂粒子、水面反射、最终材质或音频依赖。

## 6. 2D 最终美术覆盖说明（2026-10-01）

本文件的场景布局、距离、碰撞、交互锚点、颜色语义和读图验收继续有效；“灰盒/占位资源”仅用于工程验证。最终表现使用 Sprite、Sprite Sheet、Isometric Tilemap、分层排序和 2D 特效，不再制作新的 3D 最终模型或 PBR 材质。替换时必须保持根节点、包围盒、碰撞层、交互锚点、唯一 ID 和攻击前摇读图不变。

### 6.1 2D 表现层落地（路线 A · V1–V2 · 2026-10-02）

实现方式为**非侵入表现适配层**，新增程序集 `Aqua.Presentation.Runtime`（`Assets/Scripts/Presentation/`），通过 `[RuntimeInitializeOnLoadMethod]` 自安装的 `AquaScenePresenter` 周期扫描场景并挂载皮肤，**不修改任何玩法脚本、数值、输入、存档、碰撞或阶段门**。原始网格用 `Renderer.forceRenderingOff=true` 隐藏（非 `.enabled`，以免干扰 `S1SalvageTarget.SetVisible`）；碰撞体、Transform、唯一 ID、交互锚点全部保持原样。

- 海面 `S1_Water*`：`AquaGroundSkin` 平铺 `sea` 程序贴图（value-noise 波纹+泡沫，tiling≈6），色 #1B5964。
- 木筏 `S1_RaftModule*/S1_Raft*`：`AquaGroundSkin` 平铺 `wood` 木板贴图，色 #8C6844。
- 边界 `S1_Boundary*`：隐藏网格（表现层不绘制实体墙）。
- 危险艇 `S1_HalfSunkRepairBoat`：billboard sprite `danger_boat`。
- 玩家 `S0PlayerController`：billboard sprite `player`（#F6A623，足底锚点）。
- 变异鲨 `S1Enemy`：billboard `enemy_shark`，受击白闪（读 `S1Enemy.Health` 公开探针，血量下降触发 0.14s 叠加白图）。
- 设施 `S1Facility`：billboard `facility_<FacilityId>`（净水/工作台/储物各一键）。
- 打捞点 `S1SalvageTarget`：billboard `salvage` / `salvage_ammo` / `salvage_medkit`（按 TargetId/名称区分），`Busy` 为真时整体染 #4DE1C1 高亮。
- 回收箱 `S1_RecoveryCrate`：billboard `recovery_crate`。

所有占位 sprite 为运行时程序生成（零美术资源依赖），并保留 `Resources.Load<Sprite>("AquaSprites/<key>")` 覆盖通道以便后续替换真实 PNG。PixelsPerUnit=64，billboard 朝 `Camera.main`，`sortingOrder = -round(dot(pos, cam.forward)*100)` 做深度排序。

**验证（commit 前）**：批处理编译 0 error；EditMode 206/206、PlayMode 40/40 通过；S1 黄金路径验收 Player（窗口化真机渲染）`result finished ok=True`，无 `ok=False`，56 帧真实截图于 `Evidence/S0_S1_Repair/V1/golden_win/`；运行期无异常。

### 6.2 HUD 迁移 IMGUI→UGUI（路线 A · V3 · 2026-10-02）

S1 HUD 的绘制后端由 IMGUI（`S1HudController.OnGUI`）迁移至 Screen-Space-Overlay `Canvas`（`AquaHudCanvas`，`Aqua.Presentation.Runtime`），**所有输入轮询、暂停导航、背包/仓储/建造动作仍留在 `S1HudController`**，几何取自控制器公开的 rect 契约（`ItemButtonRect` / `PauseButtonRect` / `PausePanelRect`），因此验收探针点击目标与 IMGUI 像素一致。`S1HudController.ImguiSuppressed=true` 时 `OnGUI` 直接 return，暂停鼠标点击在 `Update()` 暂停分支内按同一 rect 命中处理（仅暂停态生效，不影响战斗左键）。`CanvasScaler` 用 `ConstantPixelSize`、`scaleFactor=1`，与 IMGUI 坐标 1:1；CJK 用 `Font.CreateDynamicFontFromOSFont`（微软雅黑等）回退 `LegacyRuntime.ttf`。

**关键时序修复**：战斗为确定性时间驱动（无 RNG），scale=8 下帧量化使这场“再一下就赢”的战斗处于刀锋边缘。初版 UGUI 每帧重设文本、且战斗期状态文字（如“鲨鱼攻击前摇”“命中敌人 · 剩余 HP”）引入新 CJK 字形触发动态字体图集重建尖峰，扰动帧时序，导致玩家少打一个攻击周期而鲨鱼仍按游戏时间命中——`actual_combat_resolved ok=False`（玩家在鲨鱼剩 5 HP 时死亡）。修复：`Awake` 预热字体图集（全 ASCII + HUD/状态全部 CJK 字形 × 全部字号），标签属性脏检查（文本/字号/色/对齐变化才赋值，不变不重建网格），不变属性（字体/overflow）仅建池时设一次。战斗期不再有图集重建尖峰，黄金路径恢复 `ok=True`、`deathCount=0`。

**验证（commit 前）**：批处理编译 0 error；EditMode 206/206、PlayMode 40/40 通过；S1 黄金路径验收 Player（窗口化真机渲染）`result finished ok=True`、`failures=0`、`deathCount=0`、`pathComplete=true`、56 帧真实截图于 `Evidence/S0_S1_Repair/V3/golden_win2/`。UGUI 字体/文字视觉正确性需人工目视截图确认（本模型不读图）。

**基类重构与跨阶段预热（V3 · S0/S2 并入时）**：上述时序安全设施（字体图集预热 + 脏检查 + 不变属性仅建池设一次）抽到共享抽象基类 `AquaCanvasHud`，`AquaHudCanvas`(S1)/`AquaS0HudCanvas`(S0)/`AquaS2HudCanvas`(S2) 均继承之，从结构上保证三个 HUD 不会各自重新引入图集重建尖峰。由于 S2 的制作/状态文案经共享的 S1 HUD 状态行显示，`AquaHudCanvas` 的预热字形集已补入这些 S2 字形。重构后回归：编译 0 error、EditMode 206/PlayMode 40 全通过、S1 黄金路径 `result finished ok=true failures=0 deathCount=0`，证据于 `Evidence/S0_S1_Repair/V3/golden_s1_v3c/`。
