> 当前状态（2026-10-01审计整改）：旧“完整通过”及S1预设80%完成率不再作为放行依据。修复与再验收以 `S0_S1_修复台账.md`、`S0_S1_修复契约.md` 和本轮最终报告为准；以下旧结论仅供历史追溯。

# S0 自动测试报告

日期：2026-09-28（S0-009G 性能采样 + 跨进程读档 + 手柄模拟复测）
阶段：S0
状态：自动化、性能、存档与输入验证全部通过；阶段门具备进入 S0-010 的条件。

## 环境

- Unity Editor：6000.0.84f1，Windows Standalone x64。
- Editor 路径：`D:\Unity\Hub\Editor\6000.0.84f1\Editor\Unity.exe`。
- 本轮全部 Unity 回合以 batchmode 串行运行；EditMode/PlayMode/Build/存档读回均单独输出 XML 或日志与退出码。
- 既有文件、场景、Prefab 保留；用户先前存档已备份为 `S0_010_save_backup.json` 后再进行 Player 采样。

## 自动化结果

| 类型 | 结果 | 覆盖 | 产物 |
|---|---:|---|---|
| EditMode | 18/18 通过，0 失败、0 跳过 | 配置校验、存档校验/往返/边界安全余量、Input Actions 契约（含手柄绑定路径）、场景资产引用、标题 Continue 规则、性能统计数学 `S0PerfMath`（均值/1% low/剔除非有限帧）4 项 | `S0_010_EditMode.xml` |
| PlayMode | 4/4 通过，0 失败、0 跳过 | Boot→Title→Enter→TestScene、W 移动、60 FPS 上限与 runInBackground 注入断言、Esc 暂停自动存档/恢复/测试存档位置朝向回读、晚绑定 Input Actions、恢复边界安全余量、虚拟手柄 leftStick 驱动 Move 与 buttonSouth 触发 Gamepad Interact/设备识别 | `S0_010_PlayMode3.xml` |
| Windows Player Build | 通过 | BuildReport Succeeded、totalErrors=0、batchmode 退出码 0 | `S0_010_Build2.log`，产物 `Builds/S0_010_Perf/AquaApocalypse.exe` |
| 性能采样 | 通过 | 660 秒连续 Gameplay，均 59.7 FPS、1% low 稳态 58、工作集 228→232 MiB 无泄漏、GC 线性 | `S0_010_PerfSample.csv`、`S0_010_WorkingSet.csv`，详见 S0_PerformanceBaseline.md |
| 跨进程读档 | 通过 | Player 进程退出时写入 `s0_slot0.json`，独立 editor 进程 `Aqua.EditorTools.S0SaveInspect.LoadDefault` 经完整 `S0SaveService.Load()`（信封/校验和/schema/边界/朝向）成功恢复 scene=TestScene、pos=(-4,0.15,2)、facingLen=1、runtime=656.47 | `S0_010_SaveReadback.log`（`S0_SAVE_READBACK OK`） |

## 关键修复（本轮）

1. 新增文件级性能采样器与纯统计模块（`S0PerfSampler.cs`/`S0PerfMath.cs`），提供无需屏幕采集通道的 FPS/1% low/内存/GC 证据；采样器命令行门控，不改玩法。默认从 `S0Bootstrap` 挂载。
2. 新增 batchmode 构建脚本 `Assets/Editor/S0BuildScript.cs`（显式 BuildReport 与非零退出码）与跨进程读档检查 `Assets/Editor/S0SaveInspect.cs`。
3. 修复失焦挂起：`S0Bootstrap.Start()` 设 `Application.runInBackground=true`，使无人值守的 10 分钟采样不再因窗口失焦停摆；PlayMode 增加断言。
4. 新增虚拟手柄 PlayMode 测试，运行时验证手柄绑定→动作路径与设备识别。

## 手柄验证边界

- Input Actions 资产含 8 个动作的完整 `<Gamepad>` 绑定（leftStick/rightStick/buttonSouth/rightTrigger/buttonEast/select/buttonWest/start），EditMode 契约测试断言其存在。
- PlayMode 以 `InputTestFixture` 注入虚拟 Gamepad，实测 leftStick 驱动 Move、buttonSouth 触发 Gamepad Interact 且设备被识别为 Gamepad——运行时路径通过。
- 物理手柄硬件在本机不可用，未做实体设备实测。此项作为明确记录的延期硬件验证项带入 S1，不作为已通过的物理测试上报，也不据此放宽任何功能门。

## 阶段门

自动化编译、EditMode 18/18、PlayMode 4/4、Windows 构建、660 秒性能采样、跨进程读档、手柄虚拟设备运行时验证均通过；用户此前已人工确认移动、椭圆占位体、E 交互、ESC 退出与存档写入。唯一延期项为物理手柄实体设备实测（无硬件，已透明记录）。据此 S0-009 全部子项达标，S0-010 阶段验收可启动。
