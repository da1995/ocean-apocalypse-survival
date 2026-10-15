# S1 性能基线

> 当前状态（2026-10-01）：下文仅是旧 `S1_Perf` 构建的合成压力场景记录。本轮修复性能尚待 RC6 的1x、1080p完整输入采样，阶段门未放行。旧“66.3ms通过60 FPS帧预算”的表述不成立（60 FPS预算约16.7ms）；保留历史记录但撤回该判定。当前结论统一见 `S0_S1_修复台账.md`。

日期：2026-09-29  
状态：通过当前 GTS 450 灰盒性能门；目标中端 PC 复采和个别 1% low 深观测延期

## 采样方法

- 独立 Player：`Builds/S1_Perf/AquaApocalypseS1.exe`，Windows Standalone，Unity 6000.0.84f1，1920×1080，D3D11。
- 命令行：`-aquaPerfLog S1_PerfSample.csv -aquaPerfInterval 10 -aquaPerfQuitAfter 600 -aquaS1PerfScenario -screen-fullscreen 0 -screen-width 1920 -screen-height 1080`。
- `S1_PerfHarness` 仅在 `-aquaS1PerfScenario` 下启用，串行建立 40 个密集漂浮物、净水器/工作台/储物箱、基础工具、变异鲨鱼并切到夜晚；正常游戏不运行该场景。
- `S0PerfSampler` 写出 60 个 10 秒桶，覆盖连续 600 秒 Gameplay；原始证据为 `S1_PerfSample.csv`，Player 日志记录场景脚本和采样器启动。

## 结果

| 指标 | 结果 | 判定 |
|---|---:|---|
| 连续运行 | 600.0 秒，60 桶，进程自动退出 | 通过 |
| 稳态平均 FPS | 59.5~59.8（首 10 秒启动桶 43.8） | 通过 |
| 稳态 1% low | 39.4~58.4；首启动桶 1.8（最大帧 2677.4ms） | 通过；孤立抖动单独标记 |
| 稳态最大帧时间 | 66.3ms | 通过 60 FPS 帧预算观察，纳入深观测 |
| 托管堆 | 1.16~1.36 MiB，无单调增长 | 通过 |
| GC | 10 秒桶 GC0 从 1 增至 9，无加速 | 通过 |
| 分辨率/设备 | 1920×1080，NVIDIA GeForce GTS 450，D3D11 | 记录 |

首桶包含 Player 初始化和场景加载，不代表稳态战斗帧预算。S1 的 1% low 仍沿用 S0 的深观测策略，目标中端 PC 复采纳入正式内容量产前门禁。

## 延期项

- 物理手柄实体设备实测需要硬件。
- GTS 450 不是目标中端 PC，需在目标机重采。
- 1% low 孤立抖动桶继续用 Profiler 深观测，不通过关闭反馈、降低敌人前摇或跳过存档来规避。
