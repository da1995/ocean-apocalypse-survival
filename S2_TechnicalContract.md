# S2 技术契约（修订版）

版本S2-1.1，2026-09-30。S2 → S1 → S0单向程序集依赖不变；沿用Boot/Title/S1Gameplay与S1BuildScript。

## 接点与责任

- `S1GameManager`保留五个初始扩展委托，新增`DeathExtender(List<S1InventoryEntry>)`统一弹匣回收、`WorldPointerBlocked`阻止点击HUD时误开枪。场景所有者销毁时仅释放自己持有的接点。
- `S0InputService.RequestedWeaponSlot`读取Weapon动作触发来源；键盘1/2精确选择，手柄右肩切换。保持输入8+1动作表，无玩法层直接轮询键盘。
- `S2GameplayController`处理会话通知、组合系统、配方/建火堆入口、声音、枪线和HUD；Start先后顺序均正确，只有新游戏通知才发初始弹药。
- `S2VisionController`负责真实绘制的暗罩、雾和环境光，96×96复用Color32数组，一次上传；GUI深度100置于HUD之后。晴天恢复环境，销毁释放纹理。
- 运行时生成的手枪、伏击体、火堆必须引用场景序列化的URP Lit材质，枪线引用URP Unlit材质；不使用Primitive默认Standard材质或未保留的Shader.Find。火堆发光变体由材质资产保留，实例材质归组件释放。Player验收检查shader归属及支持状态。
- `S2WeaponRuntime`：SelectSlot、RestoreFromSave(slot,mag,reload,fireCooldown,meleeCooldown)、ResetForDeath、CancelTransientActions；ShotTraced(from,to)只在真实射击时触发。备弹和弹匣分别守恒。
- `S2DodgeController`：Tick、TryDodge、Reset，使用CharacterController碰撞，冲刺时接管马达，不叠加正常移动，校验地图边界。
- `S1Inventory.TryExchange`在副本上验证整笔交易后提交，供S2配方及多物品打捞使用。

## 数据

`Assets/Data/S2/S2Config.json`为配置权威，包含天气、体温、武器、闪避、伏击、视野、火堆、区域及recipes（复用S1RecipeDefinition）。校验有限值、范围、资源/设施ID、材料数量、容量与跨系统关系。具体参数见S2_NumericSpec。

## 存档

仍为schema200、S1信封SHA256校验、临时文件写入后原子替换。

保存：体温、weatherPhase/Remaining、weaponSlot、ammoCount（库存的兼容冗余字段）、magRemaining（唯一弹匣来源）、reloadRemaining（-1空闲、>=0换弹中）、fireCooldown、meleeCooldown、发现状态、火堆。库存始终从inventory恢复，不根据ammoCount添加物品。

真实schema100缺少新字段时在内存迁移：体温100、晴天480秒、槽1、空弹匣、空闲换弹、冷却0、未发现、无火堆，转换成200返回；不写回旧文件。旧200缺少新增弹匣/冷却字段默认0，不估算弹匣；旧版没有保存过的数据不能凭空恢复。

死亡沿用木筏回收；loaded ammo只转入回收列表一次，恢复后无免费弹匣。空回收和满背包均可恢复行动，余量不消失。`-aquaSavePath <绝对.json路径>`只在显式传参时隔离自动化存档。

## 验证与构建

全量EditMode与PlayMode保持S0/S1回归；S2增加真实输入、存读档、天气、战斗、制作和死亡边界。独立Player使用`-aquaSmokeS2`，真实Boot/Title键盘输入、累计断言失败、截图、非零失败退出码；测试场景设置通过明确公开API，报告标为自动化。

启用Unity内置audio和screencapture模块，截图模块仅供验收；不安装额外插件。性能需在新暗罩实际绘制后重采，旧基线不能代替。
