# S2 性能基线（修复版实测）

日期：2026-09-30。Unity 6000.0.84f1 / URP 17.0.4 / Windows x64。设备：NVIDIA GeForce GTS 450，Direct3D11，实际采样分辨率1920×1080。

旧版暗罩没有实际绘制，不能将旧59.69 FPS作为当前实现的通过证据；修复前粉色材质版本的采样也已弃用。

## 本轮方法

- 构建：`Builds/S2_Final/AquaApocalypseS2.exe`，采用修复后的序列化URP材质与真实暗罩绘制。
- `S1PerfHarness`构造40个漂浮物、三设施、基础工具、鲨鱼，时间设为850秒（夜晚）；S2伏击体存在并潜伏。强制暴雨、雾/环境变暗、96×96暗罩和雨声。
- 为避免玩家死亡后系统停更而产生虚假的轻负载成绩，仅显式`-aquaS1PerfScenario`压力夹具持续补满HP；正常游戏不启用。它是合成压力测试，不是生存难度测试，也不代表两个敌人持续同时追击。
- S1旧probe仅用于进入压力场景，不作为S2输入验收证据；本轮输入验收使用独立S2 probe。
- 10秒桶×13，125秒场景soak；原始采样结束于130.1秒。排除前20秒加载影响，桶结束时间≥30秒共11桶作为稳态，末桶抖动保留，未剔除异常值。
- 日志：`S2_Final_Perf_Player.log`；原始CSV：`S2_Final_PerfSample.csv`；统计：`S2_Final_PerfSummary.json`。Player退出码0。

## 结果

| 指标 | 实测 |
|---|---|
| 稳态桶平均FPS的均值 | **59.68** |
| 稳态各桶平均FPS范围 | 59.5~59.7 |
| 各桶1% low的均值 / 最低 | 56.40 / **38.1 FPS** |
| 各桶maxFrameMs范围 | 17.1~60.6ms，最后一桶出现60.6ms尖峰 |
| 稳态GC托管堆采样范围 | 4.64~6.61MiB（末桶5.21MiB） |
| 末桶累计GC计数（自启动） | GC0/GC1/GC2各84；不把三者相加当作独立回收次数 |
| 冷启动首桶 | 30.4 FPS、单帧2695.0ms；保留原始值，不混入稳态 |
| 进程工作集/私有内存 | 采样器返回0，视为计数器不可用，不是0内存占用 |
| 退出存档状态 | HP100、体温95.78、Rain、gameSeconds976.36、无待回收死亡箱 |

1% low表中是每桶指标的统计，不是全部帧合并计算的全程1% low。短时托管堆范围不证明零分配或长期无泄漏。

## 结论与限制

本机此压力场景稳态达到约60FPS目标，未见持续低于30FPS；实际暗罩和正确URP材质启用后没有出现持续帧率崩溃。最后一桶60.6ms单帧抖动的成因未做Profiler归因，不能直接说是GC。保留此观测，后续可针对分配与加载进行长时间Profiler复验。

当前对象与灰盒特效规模较小，不能外推到后续S3或大量敌人。未进行目标中端PC、实体手柄或长时间多小时内存测试。与旧59.69数值接近仅作历史参考，因旧版漏绘暗罩、夹具可能死亡及材质错误，不能称为严格同条件A/B性能提升。

## 复跑

```text
AquaApocalypseS2.exe -aquaSmokeS1 -aquaSmokeS1Soak 125 -aquaS1PerfScenario -aquaS2ForceRain -aquaPerfLog "E:/海上末日/S2_Final_PerfSample.csv" -aquaPerfInterval 10 -aquaSavePath "E:/海上末日/Temp/S2Acceptance/NEW-PERF-SLOT.json" -logFile "E:/海上末日/S2_Final_Perf_Player.log" -screen-width 1920 -screen-height 1080 -screen-fullscreen 0
```

正常游玩不要带压力夹具参数；测试始终使用新隔离档，不覆盖玩家正常档。
