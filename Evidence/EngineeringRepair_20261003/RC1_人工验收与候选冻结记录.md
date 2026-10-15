# 2026-10-03 修复版 RC1 人工验收与冻结记录

## 当前结论

RC1 已从当前工作区构建成功，并完成构建与源文件树哈希绑定。用户于 2026-10-03 确认“基础基本可以验收，可以继续开发”，据此将 RC1 **冻结为后续工程开发基线**，并放行 S3-001。该确认不等于下方每项 Player 操作均已逐项人工复测，也不等于 S0/S1 正式发布验收通过。

本次会话的 Computer Use 仅提供浏览器；Windows 游戏窗口列表为空，原生应用启动接口不可用。因此无法在此会话向 Player 发送键鼠输入，也无法观察实际画面。不得把自动化回归或 Unity 构建结果记作人工验收。

## 候选包身份

| 字段 | 值 |
|---|---|
| 构建标识 | `EngineeringRepair_20261003_RC1` |
| Unity | `6000.0.84f1` |
| 可执行文件 | `Builds/EngineeringRepair_20261003_RC1/AquaApocalypse.exe` |
| Unity 构建 | 成功，0 errors，报告大小 97,555,313 bytes |
| EXE SHA256 | `6bc6b635407d73e61f0b74809039a899e18c73fd6d10ce41ed58fb275a03d7ab` |
| 完整 Player 目录树 SHA256 | `5811dec6c67e923360f5ec131f341bf1d05b8fdc197f9361afa9a9d263787b79`（172 个文件，按路径和逐文件 SHA256 汇总） |
| 源码 HEAD | `b6a4a9ac0c52ad681ec8666f8f47ae6e07da09fc` |
| 源码树 SHA256 | `7122191b9551f7fa1eabd8e2512ba227d4ba0b3b5edd78d73fcf8625a98dcc22`（`Assets`、`Packages`、`ProjectSettings` 共 343 个文件，按路径和逐文件 SHA256 汇总） |
| 源码状态 | 工作区有未提交修改；以上源码树哈希用于识别实际构建输入，不代表 Git 提交 |
| 构建日志 | `Evidence/EngineeringRepair_20261003/player_build_rc1.log` |

Unity 自动回归证据：EditMode 234/234 通过，`Evidence/EngineeringRepair_20261003/editmode_recheck2_20261003.xml`；PlayMode 40/40 通过，`Evidence/EngineeringRepair_20261003/playmode_recheck_20261003.xml`。这些结果与构建状态分开记录。

## 人工验收清单

请先以隔离存档启动，避免读写普通玩家存档：

```text
Builds/EngineeringRepair_20261003_RC1/AquaApocalypse.exe -aquaSavePath "E:\海上末日\Evidence\EngineeringRepair_20261003\manual_review_slot_20261003.json" -logFile "E:\海上末日\Evidence\EngineeringRepair_20261003\manual_review_player_20261003.log"
```

| 检查项 | 操作 | 记录 |
|---|---|---|
| 启动流程 | Boot 到标题，新建隔离存档进入游戏 | 待验收 |
| 中文显示 | 打开背包、制作、状态和设施界面；检查物品、状态、配方、错误提示没有意外英文 | 待验收 |
| 时钟倍率 | F7 暂停；F8 正常；F9 五倍；F10 二十倍。各保持约 10 秒，对照 HUD 游戏时间变化；F7 期间应停止 | 待验收 |
| 环境面板 | F6 打开/收起；切换清晨、白天、黄昏、夜晚及晴天、暴雨预警、暴雨 | 待验收 |
| 画面检查 | 同一镜头观察海面颜色/重复感、储物箱轮廓与投影、木筏和浮物接水关系；记录问题并截图 | 待验收 |
| 暂停与时钟 | Esc 暂停期间确认游戏时钟与海面流动停止；恢复后继续 | 待验收 |
| 保存恢复 | 隔离槽保存、正常退出，再启动同一隔离槽确认时间、天气和状态可恢复 | 待验收 |
| 日志 | 检查 Player 日志无新增异常、缺资源或渲染错误 | 待验收 |

视觉观察只记录当前工程表现，不代表最终手绘美术验收。手绘资产仍按 `ArtDirection/V0_V1_美术资产生产任务包_2026-10-03.md` 和规范第 43 章另行验收。

## 阶段门裁决

- RC1 构建与自动化：通过。
- Player 人工键鼠与视觉检查：逐项记录仍待补验（当前执行环境不能控制 Windows 原生应用；用户已确认可继续开发）。
- RC1 工程基线：已按用户确认冻结；EXE、Player 目录和构建源码树身份见本记录，不代表 Git 提交。
- S0/S1 正式发布验收：未宣告通过；真人新手样本、实体手柄、目标中端设备和性能重采仍待验证。
- S3-001：已放行并完成规则契约；本轮未修改运行时代码。
- V0 资产审计与 V1 首批手绘资产任务包：已准备；手绘成品和第 43 章验收仍未完成，不阻塞 S3 灰盒。
- 真人新手样本、实体手柄、目标中端设备和性能重采：仍为待验证项。
