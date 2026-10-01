> 当前状态（2026-10-01审计整改）：旧“完整通过”及S1预设80%完成率不再作为放行依据。修复与再验收以 `S0_S1_修复台账.md`、`S0_S1_修复契约.md` 和本轮最终报告为准；以下旧结论仅供历史追溯。

# S0 阶段验收报告 / Stage Report

项目：《水世界末日生存 / Aqua Apocalypse》
阶段：S0（Unity URP PC 单机工程底座）
日期：2026-09-28
验收人：总控 AI
结论：**S0 阶段验收通过**（唯一延期项为物理手柄实体设备实测，无硬件，已透明记录，不放宽任何功能门）。

---

## 一、阶段目标回顾

建立 Unity URP PC 单机项目，使角色、相机、输入、场景、配置和最小存档可运行；S0 不追求好玩，追求后续 AI 能安全并行开发。S0 明确不实现敌人 AI、武器伤害、完整库存、生存衰减、种植、NPC、宝箱/奖励、联网、支付、Android 或账号功能。

## 二、任务完成矩阵

| 编号 | 任务 | 状态 | 关键产物 |
|---|---|---|---|
| S0-001 | 产品规则与运行流程冻结 | 通过 | `S0_ProductContract.md` |
| S0-002 | 数值与坐标尺度 | 通过 | `S0_NumericSpec.md` |
| S0-003 | 测试灰盒与视觉规格 | 通过 | `S0_GrayboxVisualSpec.md` |
| S0-004 | 技术接口与目录冻结 | 通过 | `S0_TechnicalContract.md` |
| S0-005 | 工程骨架与版本控制 | 通过 | Unity 6000.0.84f1 URP 工程、manifest、ProjectSettings、.gitignore、README |
| S0-006 | 输入、角色与相机 | 通过 | `Assets/Scripts/{Core,Input,Player}` |
| S0-007 | 数据定义与最小存档 | 通过 | `Assets/Scripts/{Data,Save}`、`Assets/Data/S0/S0Config.json` |
| S0-008 | 灰盒场景与 UI 占位集成 | 通过 | `Assets/Scenes/S0/*`、`Assets/Prefabs/S0/*`、`Assets/Editor/S0SceneBuilder.cs` |
| S0-009 | 编译、QA 与性能基线 | 通过 | `S0_TestReport.md`、`S0_PerformanceBaseline.md` |
| S0-009G | 文件级性能采样器与无采集通道性能证据 | 通过 | `S0PerfMath/S0PerfSampler/S0BuildScript/S0SaveInspect` |
| S0-010 | 阶段验收与交付 | 通过 | 本报告 |

## 三、逐项对照《执行手册》第 5 节阶段切换条件

1. **阻塞级/严重级 Bug 关闭或豁免**：无阻塞/严重 Bug。唯一延期项为物理手柄实体设备实测（无硬件），已文档化。
2. **黄金路径可从新存档走通**：Boot→Title→开始新游戏→TestScene→WASD 移动→Esc 暂停并自动存档→恢复→继续游戏恢复位置。PlayMode 黄金路径 4/4 通过；用户人工烟测确认；跨进程读档独立验证。
3. **编译、自动测试、手工测试通过**：EditMode 18/18、PlayMode 4/4、Windows Player 构建 Succeeded；用户人工烟测确认移动/占位体/E 交互/ESC 退出/存档写入。
4. **关键数值经过模拟与调整**：S0 数值契约冻结（移动/相机/交互/存档容差）；发现未限帧版约 118% 聚合 CPU 空转后，将 60 FPS 明确为上限并集中常量 `S0NumericConstants.TargetFrameRate`，复测锁定 59.7 FPS。
5. **关卡入口/目标/风险/撤离**：S0 为灰盒底座，TestScene 含边界、阻挡体与静态交互点，符合 `S0_GrayboxVisualSpec.md`；正式关卡内容按纪律留待后续阶段。
6. **视觉资产达到本阶段可读性**：椭圆占位角色、海面/木筏占位体、HUD 与提示线框，用户确认可读；不要求最终美术。
7. **性能达到本阶段目标**：1080p 连续 660 秒，均 59.7 FPS、1% low 稳态 58、工作集 228→232 MiB 无泄漏、GC 线性、托管堆有界。
8. **存档有版本号且不静默丢失**：`schemaVersion` + 信封 `envelopeVersion` + SHA256 校验和 + 原子 `File.Replace` 写入；版本不符返回 `SAVE_VERSION_UNSUPPORTED`，校验和不符返回 `SAVE_CORRUPT`；跨进程读回验证通过。
9. **生成阶段报告并冻结版本**：本报告即阶段报告；版本冻结（Git 提交）为最后一步，见第六节，待用户确认后执行。

## 四、测试与性能证据索引

- EditMode：`S0_010_EditMode.xml`（18/18）
- PlayMode：`S0_010_PlayMode3.xml`（4/4，含虚拟手柄）
- 构建：`S0_010_Build2.log`（Succeeded，退出码 0）→ `Builds/S0_010_Perf/AquaApocalypse.exe`
- 性能：`S0_010_PerfSample.csv`、`S0_010_WorkingSet.csv`、`S0_010_PlayerRun.log`（详见 `S0_PerformanceBaseline.md`）
- 跨进程读档：`S0_010_SaveReadback.log`（`S0_SAVE_READBACK OK`）

## 五、越级禁区遵守情况

未实现且未引入任何：敌人 AI、武器伤害、完整库存、生存衰减、种植、NPC、宝箱/奖励、幸运打捞、经济/金币、联机/局域网、支付/现金、Android、账号。未删除或重置用户既有文档与改动；用户先前存档已备份为 `S0_010_save_backup.json`。

## 六、版本冻结与下一阶段依赖

- **版本冻结（待用户确认）**：Git 仓库已初始化但尚无提交。按项目纪律 S0 通过后应冻结版本。是否创建 S0 冻结提交，请用户明确授权后由总控执行（默认不擅自提交）。
- **进入 S1 的前置**：S0 阶段门已全部满足。S1（垂直切片 MVP 核心生存与战斗方向的前置）可在版本冻结后启动。
- **带入 S1 的延期/观测项**：
  1. 物理手柄实体设备实测（需硬件）。
  2. 个别 1% low 抖动桶（26.9~44.9）纳入 Profiler 深观测。
  3. 目标中端 PC（非 GTS 450）上重采性能，确认正式内容量产后的帧预算。

---

**验收判定：S0 通过。** 在用户确认版本冻结提交后，允许进入下一阶段。
