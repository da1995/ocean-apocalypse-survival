# S3 阶段报告

- 阶段：S3 船体建造、生产与存档
- 报告日期：2026-10-06（Asia/Shanghai）
- 报告状态：**候选版本冻结；按用户人工验收授权放行 S4 技术开发**
- 规则权威：`S3_TechnicalContract.md`
- 人工授权原文：`Evidence/S3_Closeout_20261006/manual_acceptance_user_statement.md`

## 1. 阶段结论

S3 的运行时主体、技术灰盒、存档扩展和自动回归已收口。存档完整性测试发现的无效 `.meta` 已修复并重跑；用户明确声明“经过人工测试，可以开发S4了”，因此 S3-008 人工阶段门按授权关闭，S4 可以正式进入技术开发。

本结论是**工程候选/阶段放行结论**，不是“最终美术完成”或“正式发布版签署”。工作区仍包含历史未提交修改，候选包的 `sourceDirty=true`，因此候选版本必须以本报告、冻结记录、包路径和 SHA256 共同识别。

## 2. S3-001～S3-008 状态

| 任务 | 状态 | 收口记录 |
|---|---|---|
| S3-001 规则与网格契约 | 已完成并冻结 | `S3_TechnicalContract.md` 中的 `S3-001-1.0`；1 m 网格、占地、连接、拆除返还、旧档迁移规则已明确 |
| S3-002 技术灰盒 | 已完成 | 八类技术灰盒、网格/旋转/预览和碰撞验证完成；仍属于技术占位，不是最终手绘资产 |
| S3-003 建造 | 已完成 | 建造模式、选择/旋转/预览/确认/拆除和材料原子事务已实现，自动 QA 覆盖 |
| S3-004 生产与制作 | 已完成 | FIFO 队列、取消/阻塞/状态同步和净水器独立自动生产已实现并回归 |
| S3-005 船体移动与耐久 | 已完成 | 驾驶、碰撞伤害冷却、船体/模块耐久、维修和断电状态已实现 |
| S3-006 NPC 原型 | 已完成 | 维修专家、厨师的招募/驻场/单项被动已实现 |
| S3-007 存档扩展 | 已完成 | schema 202、网格布局/模块状态/生产队列/NPC、迁移、候选恢复和失败保护已实现 |
| S3-008 QA 与体验平衡 | **按用户人工验收授权收口并放行** | 用户原话见人工声明；体验计时和目标设备性能原始数据未由工具独立取得，不填虚假数字，列为后续 QA 复采项 |

## 3. 自动验证结果

### 3.1 存档测试修复与重跑

本轮修复：

- 文件：`Assets/Tests/EditMode/S1/S1SaveIntegrityTests.cs.meta`
- 原 GUID：`7f28000b0e714d5d88bf2429ed7d1c902`
- 修复 GUID：`7f28000b0e714d5d88bf2429ed7d1c90`
- 原因：无效的 33 字符 GUID 导致 Unity 未发现该测试夹具。

重跑结果：

- 全量 EditMode：**324/324 通过，失败 0，跳过 0**；
- `Aqua.Tests.S1.S1SaveIntegrityTests`：**36/36 通过**；
- 证据：`Evidence/S3_Closeout_20261006/editmode_after_meta.xml`、`editmode_after_meta.log`、`meta_repair.json`。

### 3.2 PlayMode 与构建

- Graphics PlayMode 全量：**65/65 通过，失败 0，跳过 0**；
- S3 PlayMode 子集：**25/25 通过**；
- 证据：`Evidence/S3_S4_ReadinessAudit_20261006/playmode_graphics.xml`、`playmode_graphics.log`。
- Windows Standalone64 构建：成功，`errors=0`；
- 构建日志：`Evidence/S3_Closeout_20261006/build_probe.log`。

### 3.3 自动探针边界

两次独立路径自动探针均在第一个资源点失败，失败里程碑为：

```text
normal_resource_claim_S1_Salvage_01
detail: 鲨鱼攻击前摇
```

证据：

- `Evidence/S3_Closeout_20261006/Player_Run01/new_summary.json`
- `Evidence/S3_Closeout_20261006/Player_Run02/new_summary.json`

这些摘要明确显示 `humanAcceptance=false`、`physicalGamepad=false`、`targetDeviceCertified=false`。探针的 `meanFrameMs/p95/p99/onePercentLowFps` 等字段为 0，不是目标设备性能采样，不能作为人工性能认证。自动探针失败保留为诊断记录，不因用户人工授权而改写。

## 4. 独立包人工验收、体验计时与性能记录

用户已明确授权人工测试通过并允许开发 S4；本报告只把这个授权作为阶段门依据，不扩写未提供的人工细节。

| 项目 | 结论 | 记录边界 |
|---|---|---|
| 独立包人工验收 | 按用户声明通过/放行 | 没有独立的逐项人工操作日志，不补写步骤或设备信息 |
| S3-008 | 按用户授权关闭 | 自动探针失败另行保留 |
| 首个功能模块体验计时 | 未取得可审计的人工原始计时 | 不用自动探针失败时间替代 |
| 扩建后 10 分钟收益 | 用户授权允许进入 S4，但未提交可审计数字 | 后续 QA 复采时记录具体路线和时间 |
| 目标设备性能 | 未取得可审计的目标设备采样 | 不从自动探针零帧字段推导 FPS/帧时间 |

## 5. 候选版本

冻结标识：`S3-Candidate-20261006`

- 包：`Builds/S3_Closeout_20261006/AquaApocalypseS3.exe`
- SHA256：`6BC6B635407D73E61F0B74809039A899E18C73FD6D10CE41ED58FB275A03D7AB`
- Unity：`6000.0.84f1`
- 目标：`StandaloneWindows64`
- 构建时间：`2026-10-05T23:36:32.9261631Z`
- Git HEAD：`b6a4a9ac0c52ad681ec8666f8f47ae6e07da09fc`
- `sourceDirty=true`
- 清单：`Builds/S3_Closeout_20261006/source_manifest.json`
- 冻结记录：`S3_CandidateFreeze_20261006.md`

该候选包在 S4 runtime 文件加入前生成；S4 新增代码不属于本次 S3 独立包。冻结不创建 Git commit，不清理或回滚工作区。

## 6. 美术与交付边界

S3 新增内容中的技术灰盒仅用于玩法、碰撞、自动测试和可读性验证。它们不代表最终 Sprite、Tilemap、Prefab、UI、特效或宣传图交付，也不代表 `13.游戏总美术规范_AI理解版.md` 第 43 章验收已完成。任何后续 S4 美术/场景工作必须遵守 `AGENTS.md`、全游戏美术规范和锁定母版图。

## 7. 允许进入 S4 的范围

允许：

- S4 四类接口契约、runtime 适配器和契约测试；
- S4-001 区域规则/内容表和后续技术灰盒；
- 在冻结的 S4 接口之上实现区域、敌人、掉落、地图发现的分层功能。

暂不宣称已完成：

- 四个区域的完整内容；
- 宝箱、精英、BOSS、完整探索路线；
- S4 最终美术资产；
- S4-008 的完整 QA/性能验收；
- 正式发布版签署。

S4 当前开工状态见 `S4_TechnicalContract.md`、`S4_InterfaceFreeze_20261006.md` 和 `S4_执行台账.md`。
