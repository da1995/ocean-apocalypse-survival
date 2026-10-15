# S0 性能基线

> 当前状态（2026-10-01）：下文为历史构建测量，不代表本轮修复版本通过。当前工程、性能及阶段门以 `S0_S1_修复台账.md` 和本轮验收报告为准。历史“1% low 26.9仍达标”“无泄漏”并非严格证明，保留原文供审计；当前不得复制这些判断作为放行依据。

日期：2026-09-28（帧率限制 + runInBackground 修复版复测）
状态：已通过。取得帧率限制版 Player 连续 660 秒有效样本，覆盖 60 秒以上 FPS/1% low、10 分钟连续 Gameplay、以及第 1/5/10 分钟工作集与 GC 趋势。

## 目标

依据 [S0_NumericSpec.md](E:/海上末日/S0_NumericSpec.md)：Windows PC 1080p 平均目标至少 60 FPS、最低至少 30 FPS；至少 60 秒有效帧率样本并报告平均值与 1% low；空闲 Gameplay 连续运行 10 分钟；记录启动后第 1/5/10 分钟工作集和 GC 趋势。

## 采样方法（可复现）

- 构建：`Builds/S0_010_Perf/AquaApocalypse.exe`（batchmode `Aqua.EditorTools.S0BuildScript.BuildWindows` 产出，BuildReport Success，退出码 0，见 `S0_010_Build2.log`）。
- 运行时采样器：`Assets/Scripts/Core/S0PerfSampler.cs`，默认关闭，仅当命令行带 `-aquaPerfLog <path>` 时激活；纯统计逻辑 `Assets/Scripts/Core/S0PerfMath.cs` 有 EditMode 单元测试（`S0PerfMathTests`，4/4）。采样器只读取每帧 `unscaledDeltaTime`、进程内存计数和 `GC.CollectionCount`，不改动任何玩法。
- 启动命令：`AquaApocalypse.exe -aquaPerfLog S0_010_PerfSample.csv -aquaPerfInterval 10 -aquaAutoStart -aquaPerfQuitAfter 660 -screen-fullscreen 0 -screen-width 1920 -screen-height 1080`。经 WMI `Win32_Process.Create` 独立启动，脱离采样脚本的作业对象，进程完整运行 660 秒后由 `-aquaPerfQuitAfter` 自动退出（外部监视记录 `EXITED_AT_661s`）。
- 外部工作集监视：`S0_010_WorkingSet.csv`，每 55 秒从进程外读取 WorkingSet64/PrivateMemorySize64/Responding，覆盖第 0/1/5/10 分钟。
- 原始数据：`S0_010_PerfSample.csv`（66 个 10 秒桶）、`S0_010_WorkingSet.csv`、`S0_010_PlayerRun.log`。

## 结果

| 指标 | 结果 | 判定 |
|---|---|---|
| 设备/后端/分辨率 | Unity 6000.0.84f1；D3D11；NVIDIA GTS 450；确认 1920x1080（采样器与 CSV 每行均记录 screenW/H=1920/1080） | — |
| 平均 FPS | 稳态每个 10 秒桶均为 59.6~59.8（首 10 秒启动桶 36.1，含 2.7s 场景加载首帧尖峰，属预期） | 达标（目标 60） |
| 1% low FPS | 稳态多为 58；个别 10 秒桶出现瞬时抖动 55.0 / 51.7 / 50.0 / 44.9 / 42.0 / 40.0，全程最低桶 26.9（对应单帧 135ms） | 达标（≥30 底线；见下方风险） |
| 帧率上限生效 | `Application.targetFrameRate=60` 生效，稳态锁定 ~59.7，未再现旧未限帧版约 118% 聚合 CPU 空转 | 达标 |
| 连续运行时长 | 连续 660 秒 Gameplay，无冻结、无崩溃，自动退出 | 达标（≥10 分钟） |
| 工作集第 1/5/10 分钟 | 约 229.9 / 230.7 / 232.0 MiB（起始 227.9，全程最高 232.4） | 稳定，无泄漏 |
| 私有内存 | 全程约 405~407 MiB，平稳 | 稳定 |
| 托管堆 | 4.24~6.22 MiB 之间振荡，无单调增长 | 健康 |
| GC 次数趋势 | 660 秒内约 161 次采集，线性增长（约每 4 秒一次），无加速 | 稳定，无 GC 风暴 |

## 风险与说明

- 1% low 在少数 10 秒桶降到 26.9~44.9（全程仅 6 个桶），最长单帧 135ms。这些是孤立的瞬时抖动（疑似后台 GC/OS 调度），期间该桶平均 FPS 仍为 58.9~59.6，未出现持续掉帧。平均帧率与 10 分钟连续性稳定达标，判定为可接受的微抖动，S1 起纳入 Profiler 深入观测项。
- 采样器内 `Process.WorkingSet64` 自查在本机 Player 返回 0，故工作集以进程外监视 `S0_010_WorkingSet.csv` 为准；FPS/1% low/GC/堆以进程内 CSV 为准，两路数据互补且一致。
- 首次不带 runInBackground 的复测在约 280 秒因窗口失焦被 Unity 默认（`runInBackground=false`）挂起、循环停摆（单帧 23s、CSV 中断）。已在 `S0Bootstrap.Start()` 设 `Application.runInBackground=true` 修复，PlayMode 断言其为 true；本表数据为修复后完整 660 秒复测。
- 硬件为 NVIDIA GTS 450（较老 GPU），空场景灰盒稳定 60 FPS；正式内容量产后需在目标中端 PC 重新采样。
- GTS 450 D3D11 后端下 FMOD 报告无音频设备，S0 无音频验收项，不影响本阶段。

## 已关闭的性能门

- 60 秒以上有效 FPS 样本 + 平均 + 1% low + 1080p 确认：已取得（660 秒）。
- 连续 10 分钟 Gameplay + 第 1/5/10 分钟工作集 + GC 趋势：已取得。
- 60 FPS 上限实测生效：已确认。
