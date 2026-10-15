# S3 候选版本冻结记录

- 冻结标识：`S3-Candidate-20261006`
- 冻结日期：2026-10-06（Asia/Shanghai）
- 冻结类型：工程候选冻结（不是正式发布签署）
- 阶段报告：`S3_StageReport.md`
- 人工授权：`Evidence/S3_Closeout_20261006/manual_acceptance_user_statement.md`

## 1. 候选包身份

| 字段 | 值 |
|---|---|
| 可执行文件 | `E:\海上末日\Builds\S3_Closeout_20261006\AquaApocalypseS3.exe` |
| SHA256 | `6BC6B635407D73E61F0B74809039A899E18C73FD6D10CE41ED58FB275A03D7AB` |
| Unity | `6000.0.84f1` |
| 平台 | `StandaloneWindows64` |
| 构建 UTC | `2026-10-05T23:36:32.9261631Z` |
| Git HEAD | `b6a4a9ac0c52ad681ec8666f8f47ae6e07da09fc` |
| 工作区 | `sourceDirty=true` |
| 构建日志 | `Evidence/S3_Closeout_20261006/build_probe.log` |
| 来源清单 | `Builds/S3_Closeout_20261006/source_manifest.json` |

## 2. 验收证据索引

- EditMode 修复后全量：`Evidence/S3_Closeout_20261006/editmode_after_meta.xml`（324/324）。
- S1 存档完整性夹具：同一 XML/日志中的 `Aqua.Tests.S1.S1SaveIntegrityTests`（36/36）。
- Graphics PlayMode：`Evidence/S3_S4_ReadinessAudit_20261006/playmode_graphics.xml`（65/65）；S3 子集 25/25。
- `.meta` 修复记录：`Evidence/S3_Closeout_20261006/meta_repair.json`。
- 自动探针原始失败：`Evidence/S3_Closeout_20261006/Player_Run01/new_summary.json`、`Player_Run02/new_summary.json`。
- 用户人工授权：`Evidence/S3_Closeout_20261006/manual_acceptance_user_statement.md`。

## 3. 冻结边界

1. 该包代表 S3 候选构建，不代表正式发布版。
2. 构建时工作区为 dirty；冻结依靠“包路径 + SHA256 + source_manifest + 证据索引”识别，不依靠不存在的干净 Git commit。
3. 候选包构建时场景清单为 Boot、Title、TestScene、Error、S1Gameplay；清单见 `source_manifest.json`。
4. S4 runtime 与 S4 契约测试是在该候选包生成后加入工作区的，**不属于 S3 候选包内容**。
5. 自动探针失败不删除、不覆盖、不改写；人工授权单独记录。
6. 灰盒和概念图不作为最终美术验收证据。

## 4. 工作区保护

- 不创建 Git commit。
- 不执行 `git reset`、`git clean` 或覆盖历史 dirty 文件。
- 不删除正常玩家存档或改写本轮独立证据目录。
- 后续 S4 修改必须保留本冻结记录，并以新的 S4 构建/版本标识与 S3 候选区分。

## 5. 冻结结论

`S3-Candidate-20261006` 已冻结为 S3 工程候选版本。依据用户 2026-10-06 的人工验收授权，S4 技术开发可以开始；本记录不把 S4 内容、最终美术或正式发布验收提前标记为完成。
