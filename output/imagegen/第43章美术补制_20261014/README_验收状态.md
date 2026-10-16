# 第43章美术补制批次清单

更新日期：2026-10-15

进度：15/15 张候选图板已生成。生成图板不代表第43章验收通过。

## 状态

- **01_item_icons_18｜18个基础物品图标**：已生成候选图板；实际尺寸 1672x941
- **02_tile_deep_ocean｜深海海面地形套件**：已生成候选图板；实际尺寸 1254x1254
- **03_tile_shallows｜浅滩珊瑚地形套件**：已生成候选图板；实际尺寸 1254x1254
- **04_tile_mangrove｜红树林水岸地形套件**：已生成候选图板；实际尺寸 1254x1254
- **05_tile_current｜垃圾洋流带地形套件**：已生成候选图板；实际尺寸 1254x1254
- **06_tile_skyline｜摩天楼废墟近海地形套件**：已生成候选图板；实际尺寸 1254x1254
- **07_player_action｜玩家八动作帧**：已生成候选图板；实际尺寸 1672x941
- **08_shark_action｜变异鲨鱼六动作帧**：已生成候选图板；实际尺寸 1672x941
- **09_ambusher_action｜两栖伏击怪六动作帧**：已生成候选图板；实际尺寸 1774x887
- **10_build_states_core｜甲板墙门建筑状态图**：已生成候选图板；实际尺寸 1254x1254
- **11_facility_states｜设施工作与损坏状态图**：已生成候选图板；实际尺寸 1254x1254
- **12_weather_fx｜天气和照明效果图**：已生成候选图板；实际尺寸 1672x941
- **13_combat_fx｜战斗命中和打捞维修特效**：已生成候选图板；实际尺寸 1672x941
- **14_poi_icons｜POI与导航标记图标**：已生成候选图板；实际尺寸 1536x1024
- **15_status_icons｜生存与世界状态图标**：已生成候选图板；实际尺寸 1672x940

## 后续验收工作

- 已逐格拆分104帧并自动检查实际RGBA透明通道；二次去洋红后，alpha>=32的洋红匹配像素为0。透明边缘仍需在游戏背景上人工目视。
- 六套地形已生成3×3拼接预览和边缘差异指标；木板左右边缘RGB平均差异约21.5，其余也存在可见边缘指标，因此全部保持未接入，等待修边及路线语义复核。
- 动作帧需检查角色比例、锚点和帧间一致性；玩家动作图仍未切帧接入。
- 图标图板需拆分、统一导出尺寸并检查 32/48 px 可读性。
- 建筑、设施、天气、战斗与 POI 图已切成独立候选并按项目的64 PPU、Sprite Single导入；墙、宝箱、危险、作物等部分状态已接入运行时，仍待Unity实机画面审查。
- 2026-10-15 接入增量：照明、维修点和半沉废船候选图已导入 `Assets/Resources/AquaSprites`；S3 灯具/维修点已从 `S3_GRAYBOX_*` 迁移为自带 Sprite、Billboard、碰撞体和交互点的 Prefab。`AquaScenePresenter` 现在按 S1 设施 active 状态和 S3 完工、耐久、供电状态映射设施状态图；正式 Sprite 不再接收灰盒材质属性块。S4 沉船继续通过 `region_wreck` 资源覆盖程序绘制后备图。
- 本轮目视复核：灯具、维修点、沉船 PNG 均有透明背景且主题可辨；渲染质感偏高光 3D/产品渲染，与锁定的手绘半写实 RTS 母版仍有差距。当前接入仅记为可玩范围表现候选，未签成正式美术资源；默认镜头内的尺寸、排序和轮廓可读性仍需 Unity 实机复核。
- 本次验证：表现集成 EditMode 12/12、S3 模块结构 EditMode 22/22、维修点实际建造/供电/维修 PlayMode 1/1 通过。它们验证资源键、Prefab 结构和玩法连接，不等于美术视觉签收。
- 2026-10-15 额外复跑完整 S3 场景 PlayMode 夹具（有图形设备）：33/35；目标维修点用例单独通过 1/1。另两项失败为背包堆叠数量标签和回收物数量标签断言，库存数据断言已通过；失败不在本次改动文件，但尚未与变更前基线比较，仍记为未定位。无图形设备运行会额外触发 `RenderTexture.Create failed`，不作为本轮表现验证结果。
- 2026-10-15 使用最新提供的密钥重试图像生成：Bearer 鉴权成功，`/v1/models` 中有 `gpt-image-2`；按官方 `image_gen.py` 工作流及标准 OpenAI 参数调用 `POST /v1/images/generations`，服务返回 HTTP 200 的 `{code,msg,data}` 结构但 `data=null`，CLI 在读取 `result.data` 时失败，未写出图像。根地址是代理管理页面，`/openapi.json` 和 `/docs` 均为 404。未尝试猜测其他请求体；手枪专用图仍缺，游戏内 `pistol` 仍走程序占位图。已向用户请求该服务实际图像路由/格式或启用上游的确认。
- 灯具、维修点、沉船图来自既有候选批次，当前 Prefab 接入不代表通过第 43 章美术验收。除 `region_wreck` 外，S4 的红树林、集装箱/洋流、桥梁/废墟、珊瑚等景物仍有程序绘制后备资源；S3 的甲板、墙段、储物箱、净水器、火堆和工作台仍是技术灰盒。
- Unity 6000.0.84f1批处理导入与脚本编译通过；S4 EditMode 107/107、S5种植箱跨场景回归1/1、S3 NPC救援场景回归1/1通过。
- 候选图仍不是正式美术交付。第43章未通过：缺同镜头白天/夜晚/暴雨实机证据、实际窗口图标预览、地形拼接语义审核、动画帧序与脚点审核。
- Tile不会随机打乱拼接。区域路线、入口、出口、危险和POI继续使用作者确定的布局；当前地形PNG未替换GroundTexture程序生成路径。

## 2026-10-16 S4景物资源接入

- 按锁定母版 `ArtDirection/References/01_用户指定全游戏画风基准.png` 继续生成和接入S4独立景物。母版SHA-256：`4D1341B38C601A69D424C1AF3CBBACC073C9FD492ABE1785176F90015076DEF7`；仅参考手绘笔触、轮廓分组和光色关系，未复用森林村落内容。
- 使用用户指定服务和 `image_gen.py` 的 `gpt-image-2` 生成路径，成功生成漂流物与天际线废墟源图：`24_region_debris_source.png`、`25_region_ruin_source.png`。保留提示词 `22_region_debris_prompt.md`、`23_region_ruin_prompt.md`；桥梁和珊瑚使用此前生成的 `20_region_bridge_source.png`、`21_region_reef_source.png`。
- 通过 `remove_chroma_key.py` 对珊瑚、漂流物、废墟进行 #FF00FF 去底和边缘收缩；桥梁沿用既有透明候选。四张接入候选均为1254x1254，alpha>=32的可见像素中洋红键色匹配数为0。去底候选：`20_region_bridge_alpha_candidate.png`、`21_region_reef_alpha_v2_candidate.png`、`24_region_debris_alpha_v2_candidate.png`、`25_region_ruin_alpha_candidate.png`。
- 已新增 `region_bridge.png`、`region_reef.png`、`region_debris.png`、`region_ruin.png` 到 `Assets/Resources/AquaSprites`。现有S4表现代码会按同名 `region_*` 键优先读取Resource Sprite；覆盖测试和统一导入设置测试已扩展到七种S4景物键（含此前的沉船、红树林、集装箱）。
- 本轮Unity 6000.0.84f1验证：表现资源/导入 EditMode `26/26` 通过，S4 EditMode 回归 `107/107` 通过；报告为 `unity_s4_art_integration_20261016.xml`、`unity_s4_regression_20261016.xml`。
- 这些图是可玩范围的表现候选，渲染细节仍偏写实高光，尚未完成与锁定母版的风格签收、默认镜头尺寸/排序检查或Unity实机截图审查。资源键和导入设置测试通过也不代表正式美术验收。
- 当前第43章仍未通过：玩家攻击、打捞、受击动作及其特效尚未接入玩法事件；地形PNG未替换程序地面纹理，接缝和路线语义未验收；缺同镜头白天/夜晚/暴雨实机证据、动画帧序与脚点审核及窗口图标预览。区域的作者布局保持确定性，不随机打乱Tile。

## 2026-10-16 S3模块Prefab美术收口

- 已将 `S3_GRAYBOX_DeckPanel_2x2`、`S3_GRAYBOX_WallSegment_1m`、`S3_GRAYBOX_Storage_1x1`、`S3_GRAYBOX_Purifier_1x1`、`S3_GRAYBOX_Campfire_1x1`、`S3_GRAYBOX_Workbench_1x1` 迁移为 `S3_*.prefab`。Prefab 自身携带 `build_*`、`facility_*` 或 `campfire_*` Sprite、Billboard、碰撞体和交互点；`S3_GRAYBOX_PlacementPreview` 保留为纯技术预览工具。
- `S3GrayboxPrefabBuilder` 现在对八类可玩模块统一生成正式 Sprite Prefab，`S3SceneBuilder` 使用新的 Prefab 键；`AquaScenePresenter` 按施工/损坏/供电状态更新同一个 Prefab SpriteRenderer，避免程序皮肤叠加和未挂载记录时回退到占位键。
- 新增的 S3 Prefab 断言检查每类模块：`IsTechnicalGraybox=false`、存在预期资源 Sprite、无 `GRAYBOX` Mesh 材质、碰撞体和设施交互点仍符合合同。本轮 Unity EditMode `S3GrayboxTests + AquaS3ArtIntegrationTests` 为 `48/48` 通过，报告 `unity_s3_prefab_art_tests_final_20261016.xml`。
- Prefab 路径和场景引用重建后，S4 EditMode 全量回归 `107/107` 通过，报告 `unity_s4_regression_final_20261016.xml`。
- 这只是技术接入和可玩范围表现收口；`build_*`、设施状态图和营火图仍需默认镜头下的尺寸、排序、昼夜与暴雨实机画面审查，不能据此把第43章标记为通过。

## 2026-10-16 地面纹理与动作导入续接

- 按用户恢复的本地图像服务生成木筏地面纹理源图：`28_ground_raft_deck_api.png`，提示词保留在 `28_ground_raft_deck_api_prompt.md`。调用使用 `/v1`、`gpt-image-2`；密钥未写入仓库。
- 源图左右边缘 RGB 平均差为约 `36.99`，直接接入会产生木板断缝。使用固定 48px 的左右边缘混合生成 `28_ground_raft_deck_api_seamless_lr.png`，最终候选左右边缘平均差为 `0.00`、上下约 `9.01`；未打乱木板方向，也未改变作者确定的模块布局。
- 派生候选已复制到 `Assets/Resources/AquaSprites/Ground/raft_deck_api.png`，Unity 自动生成 `.meta`，并由 `AquaSpriteFactory.GroundTexture("wood")` 读取。`GroundTexture("sea")` 同时读取现有 `Ground/deep_ocean.png`；资源缺失时仍保留程序纹理回退。
- 新增 `AquaGroundTextureTests`，断言海面/木板使用实际 PNG、纹理导入为双线性/Repeat/启用 mipmap；扩展 `AquaS3ArtIntegrationTests`，断言玩家 8 张动作帧和 5 组共 20 张特效帧的 PPU、透明、轴点、图集模式和边界稳定。
- Unity 6000.0.84f1 定向表现回归：`Aqua.Tests.Presentation` `56/56` 通过，报告 `unity_presentation_ground_editmode_20261016.xml`。这是导入、资源键和事件表现验证，不等于默认镜头下的美术风格签收。
- 同一版本全量 EditMode `529/529` 通过，报告 `unity_full_editmode_20261016.xml`；S2 战斗冒烟与沉船/木筏维修 PlayMode `2/2` 通过，报告 `unity_ground_playmode_20261016.xml`。这些结果验证代码和玩法回归，仍不替代有图形设备的实机截图审查。
- 当前收口范围：S0/S1 平面海水与木筏甲板已从程序纹理切换到可追溯 PNG；六套区域 3×3 地形板仍保持未接入，原因是其路线语义、跨块接缝和可走区尚未通过第 43 章验收。区域布局继续使用作者确定性，不随机打乱 Tile。
- 第 43 章仍未通过：缺同镜头白天/夜晚/暴雨实机截图、实际窗口图标预览、默认镜头的动作帧脚点/排序目视复核及 S3/S4 全量正式美术风格签收。API 生成图与工程接入候选均不作为概念图之外的实机证据。
