# S2 QA 与集成测试报告（修订版）

日期：2026-09-30。范围：S2 修复版，兼顾 S0/S1 回归。旧版38/38、7/7和旧冒烟不能代表本轮版本；本文件取代旧结论。

## 测试方法

- Unity Test Runner 执行全部 EditMode / PlayMode，而非仅运行新增测试。输入测试使用 InputTestFixture 与合成键盘/手柄，经过真实输入动作及运行时循环。
- PlayMode 从 Boot → Title 经 Enter 进入真实 S1Gameplay；设置资源和天气使用明确的公开测试API，不宣称是自然完整游玩。
- 新独立 Player probe 不使用直接跳场景兜底：真实标题输入、逐项断言、错误累计、失败退出码1；所有读写使用独立绝对JSON路径，并比较普通存档前后字节。
- 截屏只证明画面被生成；AI目视检查、自动化输入、物理手柄和真人试玩分开记录。

## 最终结果

| 验证 | 最终结果 | 证据 |
|---|---|---|
| 场景重建 | S2_SCENE_BUILD ok | S2_Final_SceneBuild.log |
| EditMode全量 | 162/162（S0 19、S1 13、S2 130） | S2_Final_EditMode.xml / .log |
| PlayMode全量 | 17/17（S0 4、S1 2、S2 11） | S2_Final_PlayMode.xml / .log |
| Windows构建 | Succeeded，0 errors | S2_Final_Build.log；Builds/S2_Final/AquaApocalypseS2.exe |
| 独立Player | 194 checks、0 failures、6场景组、9张截图、退出码0 | S2_Final_Player.log |
| 普通存档保护 | normal_slot_unchanged=true | 同上；使用player-final-02.json隔离档 |
| 数值模型 | 10/10自测；51条参数实验 | Tools/S2_SimulationModel.py；S2_Simulation.csv |
| 资源元数据 | 无缺失meta、无重复GUID | Assets全量扫描 |
| 差异检查 | git diff --check通过 | 最终工作区检查 |

Player的6组为input_combat、pause、save_reload、craft_weather_fire、death_recovery、empty_recovery。194项包含资源设置/前置检查，不等于194个独立玩法场景。

最终截图目录：`Evidence/S2/S2_automated_20260930_142429_04d2efd73dca4cf8bcf4aef7f91e0b34`。已目视复核03_combat、06_rain、07_night_fire：手枪/火堆无粉色错误材质，暗罩、环境及HUD可见；不是对全部攻击动画或真人体验的验收。

早一轮Player虽187项断言通过，但目视发现粉色材质，因此被拒收。修复后补入URP材质断言和1项场景测试，才产生上表最终结果。`S2_PreVisualFix_*`及较早截图仅为修复前证据，不作为最终通过依据。

Windows窗口采集工具两次超时（FrameArrived/window capture timed out），因此未声称完成该工具的直接键鼠操作/实时画面检查；本轮目视证据来自Player自身导出的真实PNG。

性能结果和采样限制另见S2_PerformanceBaseline.md。

## 覆盖重点

| 范围 | 回归内容 |
|---|---|
| 数据 | 有限值/范围、ID、材料数量、配方/容量/跨系统约束、冻结JSON |
| 输入/武器 | 1/2准确选槽及重复选择、手柄轮换、同帧切枪攻击、玩家射线首碰撞、遮挡、真实枪线事件 |
| 战斗 | 工具要求、两类敌人统一近战冷却、攻击前摇、距离/遮挡复核、闪避耗耐力/边界/防叠加 |
| 存档 | 真正缺少字段的100旧档、旧200默认、部分弹匣、换弹及攻击冷却、体温、非法数据拒绝不覆盖、重复读档不增弹 |
| 生存/经济 | 天气完整循环、寒冷边界、雨衣/火堆、工作台/地点门、失败原子性、背包满、制作堆叠上限 |
| 流程 | Boot/Title、实际输入暂停、全部计时冻结与恢复、死亡领取/空领取/满包余量、不重复领奖、回收后行动及射击 |
| 表现 | 暗罩实际绘制、昼夜/天气/火堆、药品箱子标记随采集隐藏和刷新、高亮不克隆材质 |
| 渲染资产 | 手枪/伏击体/火堆/枪线的URP材质归属、shader支持状态、场景序列化引用与构建发光变体 |
| 错误可见性 | 无效隔离路径不退回普通档、读档失败保护原文件、暂停自动保存失败不得显示成功 |

## 复跑命令

从工程根目录运行 Unity 6000.0.84f1（同一工程串行执行，不同时开多个Editor）：

```text
Unity.exe -batchmode -nographics -projectPath "E:/海上末日" -runTests -testPlatform EditMode -testResults "E:/海上末日/S2_Final_EditMode.xml" -logFile "E:/海上末日/S2_Final_EditMode.log"
Unity.exe -batchmode -projectPath "E:/海上末日" -runTests -testPlatform PlayMode -testResults "E:/海上末日/S2_Final_PlayMode.xml" -logFile "E:/海上末日/S2_Final_PlayMode.log"
Unity.exe -batchmode -projectPath "E:/海上末日" -executeMethod Aqua.EditorTools.S1BuildScript.BuildWindows -aquaBuildOutput "E:/海上末日/Builds/S2_Final/AquaApocalypseS2.exe" -logFile "E:/海上末日/S2_Final_Build.log"
AquaApocalypseS2.exe -aquaSmokeS2 -aquaSavePath "E:/海上末日/Temp/S2Acceptance/NEW-UNIQUE.json" -aquaEvidenceDir "E:/海上末日/Evidence/S2" -logFile "E:/海上末日/S2_Final_Player.log" -screen-width 1920 -screen-height 1080 -screen-fullscreen 0
python -B Tools/S2_SimulationModel.py --self-test
```

独立Player每次需新的存档文件名；启动后保持窗口获得焦点。验收探针由命令行显式启用，正常运行不启用。

## 验证边界

- 合成手柄测试不等于实体手柄实测。
- 51条参数模型不是10次完整真人闭环，不用于宣称70%~90%新玩家完成率。
- 灰盒音频仍为程序化占位；未做真人听感/混音验收。
- 本机性能结论只适用于日志记录的硬件与场景，不代表中端PC或所有混合敌人战况。
- S2_Completion_*、S2_InputDiagnostic*为调试历史，包含失败版本；只使用S2_Final_*作为本轮最终证据。
