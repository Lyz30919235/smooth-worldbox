# NOW.md — 当前状态与下一步

> 最后更新：`2027-01-01`（对象：完成 SmoothWorldBox v0.4 渲染准备层 4 条零玩法冲突子路径、比特级等价核验、大小人口多轮对照压测、4/4 单子路径冲突探针与使用说明同步）

## 当前目标

完成 **SmoothWorldBox v0.4** 交付收口（文档同步、一致性/隐私/断链校验、Git 提交并推送至 GitHub `main`），并确保本地游戏已部署纯净可玩的 v0.4 版本。

## 已核实进展

- **v0.4 渲染准备层无损加速（`RenderingPrep` 4 条零玩法冲突独立子路径）已完成全流程实证闭环**：
  - 在全部 v0.3 默认模块开启态下完成全量剩余热点白箱画像，锁定 `WorldLayerEdges.redraw`（`1.182 ms/f`）、`UnitLayer.UpdateDirty`（`0.866 ms/f`）、`family_species_icons`（`0.642 ms/f`）与 `favorites_items`（`0.518 ms/f`）4 个零玩法冲突目标（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#9-v04-渲染准备层全量白箱画像等价性与多轮实测零玩法冲突)）。
  - 严格坚持 **100% 比特级像素/元素等价** 与 1:1 子路径隔离（独立 `ModSettings`、`default_config.json`、`Locales`、`FeatureCircuitBreaker`、`HarmonyGuard` 伴随方法扫描），新增 `map_edges_redraw`、`map_unit_layer`、`qs_family_icons`、`qs_favorite_items` 四个模块（规避 `MetaObject._cached_color` 懒初始化竞态与 `Family.getActorAsset` 懒缓存写操作，所有 Unity 绘制与纹理上传严格留在主线程）；版本号升至 `0.4.0`。
  - 同步更新 [../USER_GUIDE.md](../USER_GUIDE.md) 与离线双语网页 `src/SmoothWorldBox/guide.html`（完整 1:1 注释全部 **27** 个配置项）；离线 `dotnet build -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **逐像素/逐元素等价、大小人口多轮对照与 4/4 单子路径冲突探针验证**：
  - **严格等价探针（6 号存档冻结快照）**：`TEST_EDGES`（`diffPixels=0`、`emptySkipDelta=1`）、`TEST_UNIT_LAYER`（`diffPixels=0`、`diffPrevElems=0`）、`TEST_QS_FAMILY_DELEGATE` 与 `TEST_QS_FAV_DELEGATE`（`parDelta=1`、`diffSprites=0`；证实 Mono 下 Harmony Prefix 正常拦截已绑定静态委托）。
  - **单路隔离（6 号存档，各 2 轮）**：`map_edges_redraw`（`minimap -64.1% / -64.8%`）、`qs_favorite_items`（`fav -57.2% / -54.3%`）、`map_unit_layer`（`layers -10.7% / -13.5%`）、`qs_family_icons`（`fam -12.2% / -14.9%`），全部稳定正收益、全部留存。
  - **全默认叠加（6 号存档，`7,115–7,645` 人口，`x5`，3 轮）**：整帧 **`-19.6% / -19.4% / -14.4%`**（三轮均值 **`-17.8%` / `-6.20 ms`**），P95 降低 **`11.5 ms`**；`MetaChain -49.5%`、`SimZones -74.2%`、`minimap -65.0%`、`layers -10.5%`、`qs -27.6%`（`fam -24.2% / fav -52.5%`）；全模组 12 个默认启用模块 `Active`（16 处补丁）、`trips=0`、`Player.log` 零 SmoothWorldBox 异常/警告。
  - **小人口（`<500`，14 号存档，`30–44` 单位，`x5`，2 轮）**：稳定 `16.67 ms (60.0 FPS)` 零负优化，全部高阈值并行分支自动回退串行（`par=0`）。
  - **4/4 合成冲突探针**：分别补丁 `WorldLayerEdges.redrawTile`、`UnitLayer.clear`、`Family.getActorAsset`、`Item.getActor`，实机证实仅受冲突单子路径精准降级为 `DegradedByConflict (patches=0)`，其余 11 个默认模块保持 `Active`。
- **前序基线已保留**：v0.3（`sim_zones` 4 子路径 + `cities` 白箱实证不硬做 + 使用说明及配置面板浏览器跳转按钮）、v0.2（元对象脏检查链）与 v0.1（自适应并行调度与区域寻路缓存）全部保持完整并叠加生效。

## 阻塞与缺口

1. **真实多第三方 Mod 组合待覆盖**：已完成 v0.2 + v0.3 全部核心子路径的合成冲突探针验证，尚未在同时安装多个主流 0.51.x 玩法 Mod 的真实玩家整合包中做长时联调。
2. **超大规模（`>15,000` 人口）与高频跨国割地回放待补测**：已覆盖大人口（`~7,500`）与小人口（`<500`），超大规模存档及大规模战争城池易主高频帧仍待专项测试。
3. **浏览器唤起动作人工目视确认**：已实机自动化验证按钮创建、可见性、标签文本与 `guide.html` 合法 `file://` URI 解析，但为避免无头测试弹出窗口未在自动化脚本中触发真实 `Application.OpenURL` 点击跳转（待玩家在游戏内配置面板亲自点一次确认默认浏览器拉起体验）。

## 下一步

1. 若演进 v0.5：重点评估主线程预热 + 线程局部只读索敌的 **`b3_findEnemyTarget`（`~1.62 ms/f`）**，并扩展真实多玩法 Mod 整合包长时联调与 `>15,000` 超大人口档位验证。

## 证据入口

- 用户使用说明与全开关注释：[../USER_GUIDE.md](../USER_GUIDE.md)
- 原版并行管线与 v0.2/v0.3 实证审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
