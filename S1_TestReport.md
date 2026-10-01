> 当前状态（2026-10-01审计整改）：旧“完整通过”及S1预设80%完成率不再作为放行依据。修复与再验收以 `S0_S1_修复台账.md`、`S0_S1_修复契约.md` 和本轮最终报告为准；以下旧结论仅供历史追溯。

# S1 QA 与集成测试报告

项目：水世界末日生存 / Aqua Apocalypse  
阶段：S1 最小生存闭环  
执行角色：总控 AI 串行集成，QA/性能回合由自动化命令执行

## 1. 验收范围

新存档从破木筏出生，完成真实漂浮物打捞、污染水、净水器、净化水、工作台、基础工具、变异鲨鱼、返航、基础设施、首夜和 S1 独立存档。S0 场景、存档和输入回归保持独立。

人工复验补充结论：旧版 `S1_ManualReview` Player 冷启动不通过。该包只包含 `S1Gameplay`，绕过 S0 Boot/Title；S1 输入资产为空；场景相机是透视投影。因此本报告的自动化通过记录不能作为当前阶段人工验收通过依据。

## 2. 自动化结果

| 门 | 命令/证据 | 结果 |
|---|---|---|
| Unity 编译 | `S1_R003_R004_BuildFinal2.log` | 通过；完整 Boot/Title/TestScene/Error/S1Gameplay Player，0 errors |
| EditMode 全量 | `S1_R003_R004_EditModeFinal2.xml` | 27/27 通过；含新增启动/输入/正交相机契约 |
| PlayMode 全量 | `S1_R003_R004_PlayModeFinal.xml` | 5/5 通过；S0 4/4，S1 黄金路径 1/1 |
| 黄金路径 | `S1GoldenPathTests.SalvagePurifyCraftFightNightAndSaveRoundTrip` | 真实 5 个漂浮物目标全部可查询；无直接发放兜底；污染水拒饮、净水一次性、配方材料原子扣除、敌人出现、保存和昼夜通过 |
| Windows Player | `S1_R003_R004_BuildFinal2.log` | 通过；输出 `Builds/S1_ManualReview_FixedFinal2/AquaApocalypseS1_ManualReview_Fixed.exe` |

## 2.1 第二轮回归（状态路由修复 + 真机按键冒烟，S1-R009~R012）

| 门 | 命令/证据 | 结果 |
|---|---|---|
| Unity 编译 | `S1_R009_Build.log` | `S1_BUILD scenes=Boot,Title,TestScene,Error,S1Gameplay`；`result=Succeeded errors=0`；输出 `Builds/S1_FixedFinal3/AquaApocalypseS1_FixedFinal3.exe` |
| EditMode 全量 | `S1_R009_EditMode.xml` | 28/28 通过；新增 `BootstrapRoutesS1GameplayToGameplayStateInsteadOfError` 契约 |
| PlayMode 全量 | `S1_R009_PlayMode.xml` | 5/5 通过；S0 4/4，S1 黄金路径 1/1 |
| 真机按键冒烟 | `S1_R009_Smoke_Player.log` | `result=PASS`：B 进入 S1、状态 Gameplay、HUD 就绪、WASD 移动 2.99、Esc 暂停/恢复均通过；全程无异常日志 |

## 2.2 第三轮回归（单入口标题流，S1-R013~R017）

用户产品决策：标题主菜单直接进入 S1Gameplay，S0 测试场降级为开发者入口，移除独立 B 入口。

| 门 | 命令/证据 | 结果 |
|---|---|---|
| Unity 编译 | `S1_R013_Build.log` | `S1_BUILD result=Succeeded errors=0`；输出 `Builds/S1_TitleFlow/AquaApocalypseS1_TitleFlow.exe` |
| EditMode 全量 | `S1_R013_EditMode.xml` | 30/30 通过；新增标题流规则 3 项与"标题场景唯一 ITitleGameSource"契约 |
| PlayMode 全量 | `S1_R013_PlayMode2.xml` | 6/6 通过；新增 `TitlePrimaryStartLoadsS1GameplayThroughRealInput`（标题→Enter→真实输入链→S1Gameplay） |
| 真机按键冒烟 | `S1_R013_Smoke_Player.log` | `result=PASS`：Enter 进入 S1Gameplay（新档"新游戏 · 先打捞 3 次"）、状态 Gameplay、HUD 就绪、WASD 移动 2.98、Esc 暂停/恢复通过；无异常日志 |
| 测试基建 | `S1_R013_PlayMode.xml`（首轮 5/6） | 发现并修复 PlayMode 测试间 `DontDestroyOnLoad` 单例跨测试存活问题（UnitySetUp 清理），消除测试顺序依赖 |

## 2.3 第四轮回归（S0 暂停菜单对齐 + 玩法反馈，S1-R018~R021）

| 门 | 命令/证据 | 结果 |
|---|---|---|
| Unity 编译 | `S1_R018_Build2.log` | `Succeeded errors=0`；输出 `Builds/S1_PauseMenu/AquaApocalypseS1_PauseMenu.exe` |
| EditMode 全量 | `S1_R018_EditMode2.xml` | 32/32 通过；新增"建造材料不足可读提示"与"净化需先建净水器且失败不扣料" |
| PlayMode 全量 | `S1_R018_PlayMode.xml` | 6/6 通过（黄金路径验证 E 链重构后成功路径语义不变） |
| 真机按键冒烟 | `S1_R018_Smoke_Player2.log` | `result=PASS mode=input`：Enter→S1Gameplay、WASD 3.00、Esc 暂停菜单开/关均通过 |
| 缺陷记录 | `S1_R018_Smoke_Player.log` | 首次冒烟窗口无焦点暴露探针降级路径缺陷（未真正加载），已修复并补焦点等待 |

## 3. QA 覆盖

- 背包满/超重：20 单位木材后增加金属被拒绝，库存无部分写入。
- 污染水：`TryUseItem("polluted_water")` 返回 `S1_POLLUTED_WATER_UNSAFE`，数量不减少。
- 净水：无污染水或生产进行中不能重复开始；完成后只生成 1 个净水。
- 配方材料不足：移除金属后制作失败，木材保持原数量；补回 1 个金属后制作成功。
- 敌人前摇：配置校验拒绝小于 0.7 秒，当前值 0.9 秒。
- 死亡回收：PlayMode 黄金路径将玩家降至 0 HP，移动回木筏后领取回收物，再次领取返回 false，未复制物资。
- 存档：S1 schema 100、production、recoveryCrate、progressFlags、未知 schema、未知场景、损坏 envelope 和非有限配置值均有自动拒绝测试；`s1_slot0.json` 与 S0 文件隔离。
- 暂停/昼夜：运行时暂停设置 `Time.timeScale=0` 且不推进 `gameSeconds`；黄金路径验证昼夜边界 840/1440 秒。
- 返航：进入木筏 3m 基地半径后确认一次，`returnCount` 递增；同一位置重复确认不重复计数。
- S0 回归：EditMode 18/18、PlayMode 4/4。

## 4. 缺陷修复记录

1. 早期场景把多个 MonoBehaviour 类放在同一脚本文件，Unity 场景序列化将 `S1SalvageTarget` 写成局部脚本，部分目标运行时变为缺失脚本。已拆分为独立 `S1SalvageTarget.cs`，重建场景后 01~05 五个目标均有外部脚本 GUID。
2. `FindObjectsByType` 在旧场景资产上漏目标。场景重建后改用场景过滤的 `Resources.FindObjectsOfTypeAll<S1SalvageTarget>()`，并删除无目标时凭空发放材料的临时兜底；无目标只返回 `S1_TARGETS_MISSING/S1_TARGET_OUT_OF_RANGE`。
3. 黄金路径测试改为调用第五个真实漂浮物，不再直接注入木材。
4. （第二轮）`S0Bootstrap.LoadSceneRoutine` 把 `S1Gameplay` 映射为 `GameStateId.Error`，真机按 B 进入 S1 后全部玩法被状态门冻结。已提取 `ResolveStateAfterLoad` 并把 `S1Gameplay` 路由到 `Gameplay`；黄金路径测试此前用 `SceneManager.LoadScene` 直连场景绕过了该协程，故新增真机按键冒烟探针 `-aquaSmokeS1` 补上该覆盖盲区。

## 5. 修复回归和当前阻塞

- 已完成完整 `Boot → Title → S1Gameplay` Player 构建和 4 秒冷启动无错误日志回归。
- 已完成 S1 场景输入资产绑定和正交相机契约回归。
- 第二轮：状态路由修复后，真机按键冒烟（B/W/Esc 注入）在 `Builds/S1_FixedFinal3` 全链路 PASS，标题入口和俯视画面两项上一轮人工缺陷经用户复验确认修复。
- 当前仅剩用户对新包 `S1_FixedFinal3` 的真实画面与键鼠操作最终确认；确认前阶段状态仍为阻塞。

## 6. 延期/观测

- 物理手柄实体设备实测：无硬件，沿用 S0 延期项。
- 个别 1% low 抖动桶：纳入 Profiler 深观测。
- 目标中端 PC（非 GTS 450）重采：正式内容量产后执行；在当前阻塞修复前不参与阶段放行。

## 2.4 第五轮回归（打捞节奏，S1-R023）

| 门 | 命令/证据 | 结果 |
|---|---|---|
| Unity 编译 | `S1_R023_Build.log` | `Succeeded errors=0`；输出 `Builds/S1_SalvageRhythm/AquaApocalypseS1_SalvageRhythm.exe` |
| EditMode 全量 | `S1_R023_EditMode.xml` | 32/32 通过 |
| PlayMode 全量 | `S1_R023_PlayMode.xml` | 6/6 通过；黄金路径新增吟唱期重复按键拒绝、3 秒推进到账、15 秒刷新重可用断言 |
| 真机按键冒烟 | `S1_R023_Smoke_Player.log` | `result=PASS mode=input`：Enter→S1Gameplay、WASD 2.98、Esc 暂停菜单开/关 |
