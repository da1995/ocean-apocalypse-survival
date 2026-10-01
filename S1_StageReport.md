> 当前状态（2026-10-01审计整改）：旧“完整通过”及S1预设80%完成率不再作为放行依据。修复与再验收以 `S0_S1_修复台账.md`、`S0_S1_修复契约.md` 和本轮最终报告为准；以下旧结论仅供历史追溯。

# S1 阶段验收报告

项目：水世界末日生存 / Aqua Apocalypse  
阶段：S1 最小生存闭环  
验收角色：总控 AI  
验收结论：**通过（2026-09-29 用户确认）。** 历经四轮人工复验与修复：第一轮修复绕过 S0 启动链/输入为空/透视相机（用户确认消除）；第二轮修复状态路由缺陷（按 B 进 S1 被冻结）；第三轮按用户产品决策实施单入口标题流；第四轮补回 S0 同款暂停菜单与玩法反馈。最终包 `Builds/S1_PauseMenu/AquaApocalypseS1_PauseMenu.exe`，自动化 EditMode 32/32、PlayMode 6/6、真机冒烟 PASS，用户确认 S0/S1 开发完成。遗留收尾项与延期观测见本报告第 8 节与 `S1_缺陷修复计划.md`，不阻塞 S2 启动。

## 1. 目标与范围

S1 在 S0 基础上增量完成：破木筏出生、抓钩打捞、污染水、净水器、净化水、基础工具、一次变异鲨鱼遭遇、返航、设施建造、首夜、S1 独立存档读写。范围保持单机 PC 垂直切片；没有加入 Android、联机、支付、真实货币、玩家交易、现金奖池、复杂天气、种植、NPC、宝箱、抽奖、VIP、多区域开放世界或最终美术。

## 2. 依赖顺序和任务门

| 任务 | 结果 | 关键证据 |
|---|---|---|
| S1-001 规则 | 通过 | `S1_ProductRules.md`，黄金路径和失败/恢复边界已冻结 |
| S1-002 数值 | 通过 | `S1_NumericSpec.md`、`S1_Simulation.csv`，资源闭合无软锁 |
| S1-003 关卡/视觉 | 通过 | `S1_GrayboxVisualSpec.md`、S1 灰盒场景和材质 |
| S1-004 技术接口 | 通过 | `S1_TechnicalContract.md`，程序集/场景/存档隔离 |
| S1-005 数据资产 | 通过 | `Assets/Data/S1/S1Config.json`、校验器、25 EditMode |
| S1-006 灰盒集成 | 通过 | `Assets/Scenes/S1/S1Gameplay.unity`，5 个漂浮物独立脚本 GUID |
| S1-007 生存/背包/打捞/净水/制作/昼夜 | 通过 | `Assets/Scripts/S1/**`、黄金路径 |
| S1-008 敌人/工具/死亡回收 | 通过 | 0.9s 前摇、单敌人、死亡回收去重断言 |
| S1-009 HUD/返航/过夜集成 | 通过 | `S1HudController`、一次性返航确认、场景反馈和黄金路径 |
| S1-010 QA/编译/回归 | 通过 | `S1_TestReport.md`、全量测试和 Player 构建 |
| S1-011 模拟/性能 | 通过 | 10 次固定种子、最终 Player 600 秒采样 |
| S1-012 阶段验收 | 阻塞（复验中） | 用户人工复验发现旧 Player 集成缺陷；修复证据见 `S1_缺陷修复计划.md` |

## 3. 自动化验收证据

- `S1_EditMode9.xml`：25/25 通过，其中 S0 18/18、S1 7/7。
- `S1_PlayMode29.xml`：5/5 通过，其中 S0 4/4、S1 黄金路径 1/1。
- `S1_BuildFinal3.log`：Windows Standalone Player BuildReport `Succeeded`，0 errors，输出 `Builds/S1_Perf/AquaApocalypseS1.exe`。
- `S1_TestReport.md`：库存、污染水、净水一次性、配方原子扣除、敌人前摇、死亡回收、暂停冻结、存档损坏和 S0 回归记录。
- `S1_Simulation.csv`：固定种子 1101~1110，8/10 完成（80%），完成者总时长 1021~1766 秒（17.0~29.4 分钟）。
- `S1_PerformanceBaseline.md` / `S1_PerfSample.csv`：最终 Player 连续 600 秒、60 个 10 秒桶，覆盖密集漂浮物、三设施、基础工具、敌人和夜晚；稳态平均 59.5~59.8 FPS，1% low 39.4~58.4，托管堆 1.16~1.36 MiB。

## 4. 关键缺陷及修复

早期场景将多个 MonoBehaviour 类放在单一脚本中，Unity 对次级类型生成局部脚本引用，导致部分漂浮物运行时缺失。已将 `S1SalvageTarget` 拆为独立脚本资产、重建场景并检查 01~05 外部 GUID；同时删除无目标发放材料的临时兜底，目标缺失只返回明确错误。黄金路径现在调用 5 个真实目标。

## 5. 文件锁和现状保护

S0 公共脚本、S0 数据、S0 场景和 S0 测试未被重置或删除；S1 代码、数据、场景、测试、模拟和性能文件由对应 AI 回合串行修改。工作区原本没有 Git 提交，未伪造版本点，所有现状按用户已有改动保护。

## 6. 当前阻塞项

- `Assets/Editor/S1BuildScript.cs` 只构建 `S1Gameplay`，没有把 S0 `Boot → Title` 纳入 Player。
- `Assets/Scenes/S1/S1Gameplay.unity` 的 S0 输入服务动作资产为空，冷启动时没有可用输入。
- `Assets/Scenes/S1/S1Gameplay.unity` 相机为透视投影；S0 配置未初始化时共享相机和玩家还会被禁用。
- 自动化黄金路径预先初始化了 S0 配置并直接加载 S1，未覆盖正式 Player 冷启动。

以上旧版阻塞项已完成代码、场景和自动化回归修复，但在修复版 Player 人工检查通过前不得恢复“通过”。

## 7. 修复回归证据

- `S1_R003_R004_EditModeFinal2.xml`：27/27 通过，新增启动场景、输入资产和正交相机契约测试。
- `S1_R003_R004_PlayModeFinal.xml`：5/5 通过，S0 4/4 与 S1 黄金路径 1/1。
- `S1_R003_R004_BuildFinal2.log`：构建脚本记录完整 `Boot, Title, TestScene, Error, S1Gameplay` 场景集，`S1_BUILD result=Succeeded errors=0`。
- `S1_R003_R004_ColdStart_Player_Final.log`：修复版 Player 冷启动 4 秒无启动、输入、相机禁用或异常日志。
- 第二轮（状态路由）：`S1_R009_EditMode.xml` 28/28、`S1_R009_PlayMode.xml` 5/5、`S1_R009_Build.log` 构建成功 0 errors；真机按键冒烟 `S1_R009_Smoke_Player.log` 在 `Builds/S1_FixedFinal3` 中 `result=PASS`（B 进 S1、状态 Gameplay、HUD、WASD 2.99、Esc 暂停/恢复）。
- 第一轮两项人工确认（标题可见、俯视画面）已由用户复验确认修复；剩余总控无法替代的最终键鼠与画面主观确认，阶段门保持阻塞等待用户复验新包。

## 8. 延期/观测项

- 物理手柄实体设备实测：缺少硬件。
- 个别 1% low 抖动桶：保留 Profiler 深观测。
- 目标中端 PC（非 GTS 450）重采：正式内容量产前补测。

这些项目不改变当前阻塞结论，也不触发 S2 自动启动。进入下一阶段必须由用户发出明确指令，并重新建立 S2 任务表、依赖图和文件锁。
