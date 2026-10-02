# S2 灰盒视觉规格（修订版）

2026-09-30，S2-1.1。延续S0/S1等距灰盒，目标是清晰可玩，不代表最终美术。

- 晴天保持基础环境；预警30秒显示天气栏并变暗；暴雨灰蓝雾、雨声循环和有效视野收缩；结束后8秒内恢复。
- S2VisionController将屏幕射线投影到玩家高度的XZ平面，生成96×96黑暗透明遮罩，真实绘制于HUD后方。有效半径内65%为透明区，外侧平滑过渡到上限0.85，边缘仍有轮廓。半径：白18m、夜9m、雨12m；每个火堆4m光圈与玩家光圈取最亮。
- 火堆为橙色自发光立方体和无阴影点光源。建造与读档重建采用相同表现。
- 手枪为玩家随身小枪体，开火绘制短时枪线至实际命中点或射程终点；障碍会截断枪线。敌人命中白闪，玩家受击有短暂红色闪屏。两类敌人均以闪烁表现攻击前摇，攻击结束后恢复颜色。
- 伏击型暗紫扁平胶囊，半沉维修船沿用S1地标。弹药箱黄色，药品箱白色/红色标记，保持可读轮廓。
- 左上统一S2标题，体温/武器/弹匣/备弹/换弹状态位于基础生存栏下；右上合并昼夜与天气，避免旧标签重叠。下方显示操作、状态，暂停菜单沿用S1。
- 制作入口清晰显示材料，食物/净水/药品有使用按钮；点击HUD不得同时开火。

证据必须来自修复版Player实际截图。截图人工目视检查由本次开发记录单独列出；自动截屏不等于真实用户试玩。性能必须包含暗罩实际绘制，不复用旧版未绘制遮罩的基线结论。

## 2D 最终美术覆盖说明（2026-10-01）

本文件的视野半径、昼夜/天气规则、攻击反馈、暗罩范围、HUD 信息和材质兼容验收继续有效；其中立方体、胶囊和 URP 材质只作为当前技术灰盒/自动测试实现。最终 Demo 表现改用 Sprite、Tilemap、2D 遮罩/特效和 Canvas UI；不得把新增 3D 模型、PBR 材质或真实 3D 光照作为完成 2D 重构的条件。

### 2D 表现层落地（路线 A · V1–V2 · 2026-10-02）

同一自安装 `AquaScenePresenter`（`Aqua.Presentation.Runtime`）覆盖 S2 对象，纯表现、不触玩法/数值/输入/存档/碰撞/阶段门：
- 伏击者 `S2Ambusher`：billboard `enemy_ambusher`，受击白闪（读 `S2Ambusher.Health` 公开探针）。
- 篝火 `S2Campfire`：billboard `campfire`；其 `Point Light` 与 `S2VisionController` 暗罩逻辑保持不变（仅隐藏原网格，灯光/遮罩照常）。
- 手枪 `S2_Pistol`（玩家子物体）：billboard `pistol`，随武器槽 SetActive 一并显隐。
- 暗罩/天气：`S2VisionController` 的 96×96 IMGUI 遮罩、雾、环境光逻辑一律不改；表现层只替换实体外观。

HUD 迁移（IMGUI→Canvas）属 V3，本阶段未改动 `S2GameplayController` 的 OnGUI。V1–V2 验证同 S1：编译 0 error、EditMode 206/PlayMode 40 全通过、黄金路径 `ok=True`、真实截图入 `Evidence/S0_S1_Repair/V1/`。

### HUD 迁移 IMGUI→UGUI（路线 A · V3 · 2026-10-02）

S2 会话叠加层（天气/体温读出、控制按钮条、受击红闪）的绘制后端迁移到 UGUI 画布 `AquaS2HudCanvas`（继承 `AquaCanvasHud`）。旧 `OnGUI` 以 `GUI.depth=-1` 绘在共享 S1 HUD 之后，故本画布 `CanvasSortingOrder=45`，低于 S1 画布的 50，渲染层序一致。**只换绘制后端，不改玩法/数值/输入/存档/碰撞/阶段门**：

- `S2GameplayController` 新增 `ImguiSuppressed`：画布就绪时置真，`OnGUI` 首行据此 `return`；销毁时复位。
- `controlsRect`（指针拦截区）由原先只在 `OnGUI` 内赋值改为在 `Update` 每个可操作帧赋值，使 `WorldPointerBlocked=IsPointerOverControls` 在 OnGUI 被抑制时仍然正确——手枪开火经 `S1GameManager` 主动作仍受 `WorldPointerBlocked` 门控，点击按钮不会误开枪（与旧 IMGUI 行为一致）。
- 抑制态下 `Update` 以 `PrimaryActionFromPointer`（带 `controlClickFrame` 去抖）命中测试 5 个控制按钮矩形并调用原 `TryCraft/manager.TryUseItem`，复刻旧 `GUI.Button` 语义；按钮矩形/文案由公开契约 `ControlButtonRect(i)/ControlButtonLabel(i)` 提供，像素级对齐。
- S2 的制作/状态文案（如“雨衣已制作”“火堆需要木材 ×”）由共享的 S1 HUD 状态行显示，故 `AquaHudCanvas` 的字体图集预热集已补入这些字形，避免 S2 内首次出现时触发图集重建卡顿。

**验证（commit 前）**：批处理编译 0 error；EditMode 206/206、PlayMode 40/40 通过；`-aquaSmokeS2` 窗口化冒烟 `result=PASS checks=197 failures=0 screenshots=9`（覆盖 combat/pause/rain/night_fire 等用到新画布的状态），证据于 `Evidence/S0_S1_Repair/V3/golden_s2_v3c/`；回归 S1 黄金路径 `result finished ok=true failures=0 deathCount=0`，确认共享基类重构未回退 S1，证据于 `Evidence/S0_S1_Repair/V3/golden_s1_v3c/`。中文文字最终视觉正确性需人工目视截图确认（本模型不读图）。

### 视觉统一与暗罩整合（路线 A · V4 · 2026-10-02）

V3 把 HUD 迁到 UGUI 叠加画布后，`S2VisionController` 的夜/雨暗罩仍用旧 `OnGUI`（`GUI.depth=100`）绘制——而 IMGUI 恒绘在 ScreenSpaceOverlay 画布之上，导致暗罩压在 HUD 文字上、夜间读数发暗难辨。V4 把暗罩的**绘制**也迁到表现层画布，层序落在 HUD 之下、世界之上，HUD 夜间保持清晰。**仍只调整 2D 美术/VFX/UI，不改玩法/数值/输入/存档/碰撞/阶段门**：

- `S2VisionController` 的暗罩计算（96×96 `Texture2D`、`Darkness`、环境光/雾写入、篝火采样半径）一字未改；仅新增只读访问器 `OverlayTexture` 与开关 `ImguiSuppressed`，`OnGUI` 首行据此 `return`。
- 新增表现层组件 `AquaVisionCanvas`（`Aqua.Presentation.Runtime`，`[RequireComponent(S2VisionController)]`），由 `AquaScenePresenter.SkinVision` 自安装到 S2 视野控制器所在对象；它建一个 `ScreenSpaceOverlay` 画布 `sortingOrder=40`（低于 S2 HUD 45、S1 HUD 50，高于世界），用一张全屏 `RawImage` 直接显示 `OverlayTexture`（暗罩的色/透明度本就编码在纹理里）。就绪即置 `ImguiSuppressed=true`，销毁复位。
- 排序/遮挡修正：受击白闪 `AquaFlash` 原先 `sortingOrder` 固定为 1，而其母 Sprite 的 order 由 billboard 每帧按深度重算；V4 改为每帧令 `flash.sortingOrder = sprite.sortingOrder + 1`，白闪始终贴在自身 Sprite 前一层，不再穿到邻近实体之上。

**验证（commit 前）**：批处理编译 0 error；EditMode 206/206、PlayMode 40/40 通过；用含 V4 改动的窗口化真机构建（`Build/V4/AquaV4.exe`）跑：S2 冒烟 `result=PASS checks=197 failures=0 screenshots=9`、日志含 `AQUA_PRESENT skinned_vision=S2`、`07_night_fire.png` 等 9 帧真实截图于 `Evidence/S0_S1_Repair/V4/golden_s2_v4/`、零异常；回归 S1 黄金路径 `result finished ok=True failures=0 pathComplete=true deathCount=0`、56 帧真实截图于 `Evidence/S0_S1_Repair/V4/golden_s1_v4/`，确认暗罩/排序改动未回退玩法。夜间 HUD 可读性与暗罩层序的最终视觉正确性需人工目视 `07_night_fire.png` 确认（本模型不读图）。
