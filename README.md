# Aqua Apocalypse / 水世界末日生存

S0 工程底座：Unity 6000.0.84f1、URP 17.0.4、PC 单机。

当前阶段只建立可运行工程、输入/相机/场景/配置/最小存档的安全边界，不实现生存、战斗、资源、库存、建造、奖励、网络、支付、Android 或账号功能。

## 工程入口

- `Assets/Scenes/S0/Boot.unity`
- `Assets/Scenes/S0/Title.unity`
- `Assets/Scenes/S0/TestScene.unity`
- `Assets/Scenes/S0/Error.unity`

场景与代码尚由 S0 后续任务创建；工程配置和包版本以 `Packages/manifest.json`、`ProjectSettings/ProjectVersion.txt` 及 `S0_TechnicalContract.md` 为准。

## 开发约束

所有任务必须先读取 `06_最终统一开发总纲.md`、`07_AI全自动开发执行手册.md`、当前阶段手册和 `S0_执行台账.md`，遵守台账中的文件锁。Unity 生成的 `Library/`、`Temp/`、`Logs/` 和 `UserSettings/` 不提交。
