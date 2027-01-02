# DECISIONS.md — 已确认决策与待确认建议

> 规则：本文件严格区分**已确认决策**与**待确认建议/开放选项**。未获用户明确确认的建议不得当作决定执行。

## 一、已确认决策

### `DEC-001`：目标平台与本地参考隔离策略
- **日期**：`2026-12-31`
- **来源**：用户明确指示
- **决定**：面向 Steam 最新 **WorldBox `0.51.x` + NeoModLoader** 开发；允许从本机 Steam 复制参考程序集至项目内 `game_refs/` 目录，但通过 `.gitignore` 严格隔离，绝不提交至 Git 仓库。
- **影响范围**：依赖引用、构建环境、版权合规与 Git 提交规范。

### `DEC-002`：上下文文档体系与读写/Git 规则
- **日期**：`2026-12-31`
- **来源**：用户明确指示
- **决定**：采用根目录 `AGENTS.md` / `PROJECT_INDEX.md` / `README.md` 加 `docs/context/` 专题分工，严格执行按需读取、定点写入与每次改动同步 Git 规则（详见 [../../AGENTS.md](../../AGENTS.md)）。
- **影响范围**：全仓库后续所有人工与 AI 协作会话。

### `DEC-003`：创意演进与创新性核查方法论
- **日期**：`2026-12-31`
- **来源**：用户明确指示
- **决定**：不追求绝对原创，也不因已有先例轻易否定方向；通过深度拆解最接近方案的思路与局限，以**新增价值、清晰差异和可验证办法**判断推进价值；若确实高度重合须诚实指出并给出调整路径（详见 [../../AGENTS.md](../../AGENTS.md#4-创意评估与创新性检查原则)）。
- **影响范围**：模组架构设计、功能取舍与阶段评审。

### `DEC-004`：高 Mod 兼容性优先与技术路线确认
- **日期**：`2026-12-31`
- **来源**：用户明确指示（“要求与 mod 高兼容”）
- **决定**：将**高 Mod 兼容性**确立为核心架构约束；采纳「原生并行管线对齐 + 白箱多核诊断 + Harmony 冲突自动探测与动态降级 + 逐模块异常熔断回退」的渐进路线（原 `PROP-001` 升格）。拒绝 `RimThreaded` 式强侵入全量接管主循环方案。
- **影响范围**：并行子系统选型、Harmony 补丁边界、冲突自检与降级策略（技术依据见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md) 与 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)）。

### `DEC-005`：允许在用户态安装 `.NET 8 SDK` 与 `ilspycmd`
- **日期**：`2026-12-31`
- **来源**：用户明确指示（“允许”）
- **决定**：在本地开发环境用户目录（`$HOME/.dotnet` 与 `$HOME/.dotnet/tools`）安装 `.NET 8 SDK` 与 `ilspycmd`，用于定向反编译 `game_refs/` 中的原版程序集及后续 C# 模组构建；反编译产物置于仓库外的临时目录，不入库。
- **影响范围**：本地开发环境工具链与反编译审计流程（见 [RUNBOOK.md](RUNBOOK.md)）。

### `DEC-006`：正式定名为 SmoothWorldBox 并采用开源发布
- **日期**：`2026-12-31`
- **来源**：用户明确指示（提供仓库名 `smooth-worldbox` 并确认开源）
- **决定**：项目正式定名为 **SmoothWorldBox**（仓库名 `smooth-worldbox`），以**开源**方式发布，并配置 Git 远端仓库 `origin`（SSH，具体地址仅存本地 `.git/config`，不写入文档）。
- **影响范围**：模组命名、仓库定位、后续 `mod.json` 声明及开源合规要求。

### `DEC-007`：采用 MIT 开源许可证、确定 NML `GUID` 并直接部署实机验证
- **日期**：`2026-12-31`
- **来源**：用户明确指示（“MIT,你自己来”）
- **决定**：采用 **MIT** 开源许可证（见根目录 [../../LICENSE](../../LICENSE)）；NML `GUID` 固定为 `smooth_worldbox`；允许直接将 `SmoothWorldBox v0.1` 部署至本地 Steam `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox` 并检查实机加载日志。
- **影响范围**：仓库开源授权、`mod.json` 声明及实机验证流程。

### `DEC-008`：SmoothWorldBox v0.2 切入元对象脏检查链并增强伴随方法冲突扫描
- **日期**：`2026-12-31`
- **来源**：v0.1 实机热点基线与 v0.2 定向反编译实证（见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#7-v02-定向反编译审计与多轮对照实测元对象脏检查链)）
- **决定**：
  1. v0.2 优先落地两个低冲突、可独立开关的并行模块：`meta_dirty_buildings`（`CityManager` + `WildKingdomsManager` 脏建筑重建，`Wild` 路径采用 `getSimpleList()` 与 `_container._hashSet` 严格对齐）与 `meta_units_and_houses`（`MapBox.checkEventHouses` + `ActorManager.prepareForMetaChecks`），均采用“只读/分片并行 + 主线程确定顺序提交”；诚实淘汰无稳定正向收益的 `MapBox.checkDirtyUnits` 子补丁。
  2. 扩展 `HarmonyGuard` 增加伴随方法（`CityManager.clearAllBuildingLists`、`City.listBuilding`、`City.setBuildingDictType/ID`、`Building.setKingdomCiv/setKingdom/isUsable/isAbandoned/isAlive`、`Actor.checkHomeBuilding/clearHomeBuilding/exitBuilding/isAlive` 等共 16 处）外部补丁检测、空方法反射失败安全熔断与多目标原子预检，发现任何外部冲突即整模块零补丁降级主线程原版执行（已通过合成冲突 Mod 真机验证）。
  3. 暂缓并行化 `b3_findEnemyTarget`（静态 `EnemiesFinder` 池与非线程安全 `Randy`）和 `u10_checkSmoothMovement`（`x5` 倍速下跨格进入 `updatePathMovement` 比例高），留待 v0.3 进一步评估。
- **影响范围**：v0.2 模组架构、默认配置项、F10 诊断与多轮 A/B/A 基准验证体系。

### `DEC-009`：SmoothWorldBox v0.3 空间索引无损深挖、诚实淘汰 `cities` 并行及内置离线浏览器说明页
- **日期**：`2026-12-31`
- **来源**：用户明确确认 v0.3 方案及新增使用说明与配置面板跳转按钮需求，结合 6 号/14 号存档白箱探针与多轮实测（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#8-v03-定向反编译审计白箱探针与多轮实测sim_zones-无损深挖与-cities-实证评估)）
- **决定**：
  1. **100% 严格模拟等价优化 `sim_zones`**：保留原版 `0.1s` 触发频率，不做任何有损节流，将 `SimObjectsZones` 与 `IslandsCalculator.recalcActors` 拆分为 4 条完全独立、1:1 暴露开关且独立做 `HarmonyGuard` 目标/伴随方法扫描与熔断降级的子路径：`sim_zones_buildings`、`sim_zones_units`、`sim_zones_clear`、`sim_zones_islands`。四条子路径均经单路径隔离与 3 轮叠加压测验证显著正收益，全部留存。
  2. **诚实放弃 `cities` 并行化**：白箱探针实证 `CityManager.update`（`1.17 ms/帧`）中纯统计段 `updateTotalFood`（`0.091 ms`）+ `updateCitizens`（`0.021 ms`）占比过小，`updateCityStatus`（`0.456 ms`）每帧平均仅 `1.61` 个脏城市且含非线程安全随机遍历，其余近半为高冲突 AI 逻辑，故 v0.3 不强行接入。
  3. **全开关使用说明与配置面板浏览器按钮**：在仓库内提供 [../USER_GUIDE.md](../USER_GUIDE.md)，并随 Mod 打包自包含离线网页 `guide.html`（无外网依赖、不含隐私路径）；通过 `ConfigGuideButton` 在 NML `ModConfigureWindow`（仅限 SmoothWorldBox 自身配置页）顶部与 F10 诊断窗口底部提供点击直接调用系统浏览器打开使用说明页面的按钮。
- **影响范围**：SmoothWorldBox v0.3 模块架构、`default_config.json`、`Locales/`、`scripts/package_mod.sh` 与用户文档体系。

### `DEC-010`：SmoothWorldBox v0.4 切入零玩法冲突渲染准备层（`RenderingPrep` 四子路径）
- **日期**：`2027-01-01`
- **来源**：全自动 `/goal` 阶段基于 v0.3 开启态白箱画像与定向反编译实证（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#9-v04-渲染准备层全量白箱画像等价性与多轮实测零玩法冲突)）
- **决定**：
  1. 在不触碰任何玩法 AI 与单位行为逻辑的前提下，按 1:1 独立开关与独立 `HarmonyGuard` 冲突降级原则新增 `RenderingPrep` 分组 4 条比特级等价子路径：`map_edges_redraw`（`WorldLayerEdges.redraw` 空上传跳过 + 区块并行）、`map_unit_layer`（`UnitLayer.UpdateDirty` 像素并行 + 主线程预热 `_cached_color` 有序提交）、`qs_family_icons`（`family_species_icons` 只读并行预筛）、`qs_favorite_items`（`favorites_items` 零侵入只读并行预筛）。
  2. 严格保留所有 Unity 纹理上传、精灵绘制、`Family.getActorAsset()` 懒缓存及 `MetaObject.getColor()` 懒初始化在主线程执行；4 条子路径在单路隔离与 3 轮全默认叠加压测中均取得稳定显著正收益，全部留存。
- **影响范围**：SmoothWorldBox v0.4 模块架构、`default_config.json`、`Locales/`、`docs/USER_GUIDE.md`、`src/SmoothWorldBox/guide.html` 及诊断压测体系。

### `DEC-011`：SmoothWorldBox v0.5 世界循环无损深挖（4 留存 + 1 可选帧率 + 诚实淘汰 `buildings_components`）
- **日期**：`2027-01-01`
- **来源**：全自动 `/goal` 阶段基于 v0.4 开启态白箱探针实证、定向反编译与多轮 A/B/A 压测（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#10-v05-世界循环无损深挖与诚实淘汰实证worldtick--framepacing)）
- **决定**：
  1. **留存 4 条 100% 严格等价低冲突核心子路径**：`actors_fill_visible`、`fav_switcher_scan`、`meta_history_collect`（严格规避 `Actor.hasHouse()->checkHomeBuilding()` 副作用并对齐 `Alliance.countFamilies()` 口径）、`enemies_finder_fast`（不动战斗 AI 本体，仅扁平槽位 + 王国敌对缓存 + 零装箱循环）。
  2. **诚实淘汰 `buildings_components`**：虽然 Phase 0 探针误放大了 `Wheat` 开销，但单路隔离两轮实测 `update_components` 为 `+10.2% / +16.0%` 负优化（原版实际仅 `0.54–0.68 ms/f`，跨批并行同步开销大于收益），彻底移除源码、配置与翻译。
  3. **新增默认关闭可选 `adaptive_fps_unlock`**：轻载放开目标高刷、重载平滑退回 60；自动检测 `OneHundredTwentyFPS_NML` 等外部帧率 Mod 与 `PlayerConfig.setVsync` 补丁并降级为 `DegradedByConflict`。
- **影响范围**：SmoothWorldBox v0.5 模块架构、`default_config.json`（36 项配置）、`Locales/`、`docs/USER_GUIDE.md`、`src/SmoothWorldBox/guide.html` 及诊断压测体系。

### `DEC-012`：SmoothWorldBox v0.5.1 三阶段动态冲突复检、单子路径热摘除/恢复与超大地图边界加固
- **日期**：`2027-01-01`
- **来源**：`TidesAndCities 0.38.0` 与 `DiplomacyOverhaul v0.18.0` 静态深度审计及 8 组实机联调矩阵（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#11-v051-真实第三方大-mod-深度兼容性审计与实机联调实证tidesandcities-0380--diplomacyoverhaul-v0180)）
- **决定**：
  1. 将 `HarmonyGuard` 升级为声明式 `FeaturePatchPlan` + 三阶段复检（`PostInit`、`PostStartup`、运行期 `1.5s` / `PostLoad`）+ 单子路径精准热摘除与恢复（绝不自动恢复 `TrippedByException`），消除加载顺序盲区。
  2. 为 `DiplomacyOverhaul.Perf` 添加严格 fail-safe 的软开关透传识别白名单（仅当 `Opt.verify == false && Opt.<flag> == false` 时放行），全 17 个 Pilot Prefix 增加 `bool __runOriginal` 短路防守，杜绝双方同时停用或切换瞬间双打。
  3. 补齐 `MetaDirtyBuildingsParallel`（`CityManager`/`WildKingdomsManager.beginChecksBuildings`）、`EnemiesFinderFastPilot`（`BaseSimObject.findEnemyObjectTarget(bool)`）与 `RegionPathCacheOptimizer`（原子预检 + `startWave`）漏扫伴随方法。
  4. 加固 `1536×1536` 超大地图边界：`EnemiesFinderFastPilot.OtherRangeDict` 改用 64 位无碰撞复合键并在 `DisposeAll` 释放超大槽位，全并行 Pilot 分片改为 64 位乘法并补充 `tile / chunk / zone / pixels.Length` 边界防护。
  5. 按用户偏好在本地 `<WORLDBOX_STEAM_DIR>/Mods/` 中保留 `SmoothWorldBox v0.5.1`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 及原有 Mod。
- **影响范围**：SmoothWorldBox v0.5.1 冲突守卫、全部 17 个 Pilot、诊断压测器及共存文档。

### `DEC-013`：SmoothWorldBox v0.6.0 P0 三大核心热点无损深挖与 `buildings.update_components` 架构反转
- **日期**：`2027-01-01`
- **来源**：Phase 0 零失真白箱根因剖析、`diff=0` 冻结快照探针、单路隔离 A/B/A 与全矩阵实机验收（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#12-v060-p0-三大核心热点无损深挖破案反转与全矩阵实机验收)）
- **决定**：
  1. 留存全部 3 条 100% 严格等价、零直接第三方冲突的新子路径：`actor_tile_action_fast`、`status_update_fast`（含 `swb_min_parallel_statuses` 阈值）与 `buildings_components_fast`（共 **40** 项配置，全部接入三阶段 `HarmonyGuard`、`bool __runOriginal` 短路防守与单子路径热摘除/恢复）。
  2. 彻底摒弃 v0.5 已淘汰的 `BatchBuildings.updateComponents` 跨批 `Parallel.For` 思路，针对 Phase 0 查明的 `1536×1536` 100%（7,241/7,241）满果子 `BuildingFruitGrowth` 空转查询 `HashSet<string>.Contains("has_resources")` 根因，改用零线程池开销的**按批稀疏活跃组件缓存 + 事件精准唤醒**方案，达成超大地图 `update_components -96.8%`、常规图 `-17.4%~-35.3%`。
  3. 修复 `AutoBenchmarkRunner.DoPerfForceOffWait` 依赖 `_stateTimer < 0.05f` 可能在大地图卡帧时跳过切换的边界问题，改用一次性布尔 `_doPerfForceApplied`。
- **影响范围**：SmoothWorldBox v0.6.0 三个新 Pilot、`default_config.json`（40 项）、`Locales/`、`docs/USER_GUIDE.md`、`src/SmoothWorldBox/guide.html` 及诊断压测体系。

### `DEC-014`：SmoothWorldBox v0.7.0 P0 四大核心热点实证取舍（3 留存 + 诚实淘汰 `vegetation_spread_fast`）
- **日期**：`2027-01-02`
- **来源**：Phase 0 零失真白箱剖析、`diff=0` 冻结快照探针、单路隔离 A/B/A（含单线程→并行反转）与全矩阵实机验收（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#13-v070-p0-四大核心热点无损深挖实证取舍与全矩阵实机验收)）
- **决定**：
  1. 留存 3 条 100% 严格等价、零第三方冲突的新子路径：`smooth_movement_fast`（零线程内联纯插值，跨格原样走原版以兼容 `TidesAndCities`）、`meta_dirty_units_fast`（按管理器互不重叠 `Parallel.For` + `ReferenceEquals` 快筛 + 稀疏 `unDirty` + 融合单遍 `Subspecies.cacheCounters`，含 `swb_min_parallel_dirty_units_actors` 阈值）与 `map_layers_fast`（无 mipmap 辅助图层跳过零变动上传 + 稀疏/子矩形 `SetPixels32 + Apply(false)`），共 **22** 个默认模块 / **44** 项 1:1 配置。
  2. **诚实淘汰 `vegetation_spread_fast`**：`1536×1536` 上均摊仅 `0.40 ms/f` 且爆发大头为不可跳过的 `addBuilding()`，同时 `DiplomacyOverhaul` 对 `BuildingManager.canBuildFrom` 挂有永久 `Transpiler`（`Patch_BuildBiome`）导致同开必然降级，故不妥协守卫强留，彻底移除代码与配置。
  3. 依据单路隔离硬门槛摒弃单线程版 `meta_dirty_units_fast`（`+56.5% / +21.4%`），升级为按管理器互不重叠并行版后达成 **`-44.5% / -34.2%`** 留存。
- **影响范围**：SmoothWorldBox v0.7.0 三个新 Pilot、`default_config.json`（44 项）、`Locales/`、`docs/USER_GUIDE.md`、`src/SmoothWorldBox/guide.html` 及诊断压测体系。

### `DEC-015`：SmoothWorldBox v0.8.0 P0 四大核心热点实证取舍（1 新增 + 2 升级 + 诚实淘汰 2 项）
- **日期**：`2027-01-02`
- **来源**：双阶段零失真 Phase 0 白箱剖析、`diff=0` / GPU `GetPixels32()` 回读探针、17 组单路隔离 A/B/A 与全矩阵实机验收（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#14-v080-p0-四大核心热点无损深挖实证取舍与全矩阵实机验收)）
- **决定**：
  1. 新增独立零冲突模块 **`minimap_dirty_upload`**（`WorldLayer` 稀疏/子矩形 `SetPixels32 + Apply(false)`，不将 `WorldLayerEdges.redraw` 列入伴随扫描以保持 `DO Perf=ON` 协同生效），共 **23** 个默认模块 / **45** 项 1:1 配置。
  2. 升级 2 个既有核心模块：**`map_edges_redraw`**（3×N 增量脏格直算 + 稀疏/子矩形/零变动跳过 GPU 局部上传，双模块叠加 `1536×1536` 零全量上传）与 **`meta_dirty_buildings`**（严格等价增量脏城市局部重建 + 覆盖 `Building.addBook` 等全部标脏入口 + Wild 连续大块并行与容量预扩容）。
  3. **诚实淘汰 `actor_post_jobs_fast` 与 `world_beh_fast`**：二者虽均通过 `diff=0` 与 `rngDiff=0`，但单路隔离实测均为稳定负优化（`actor_post_jobs_fast` 6 号图 `+19.6% / +20.7%`；`world_beh_fast` 去除与 NML 冲突的 `MapBox.clearWorld` 后在 `1536×1536` `+12.4% / +23.0%`、6 号图 `+20.4% / +23.0%`、14 号图 `+9.8%`），彻底清理源码与配置。
- **影响范围**：SmoothWorldBox v0.8.0、`default_config.json`（45 项）、`Locales/`、`docs/USER_GUIDE.md`、`src/SmoothWorldBox/guide.html` 及诊断压测体系。

### `DEC-016`：SmoothWorldBox v0.9.0 底层零锁重构、GPU 零拷贝局部写、SimZones 三联动与诚实淘汰（`cities_fast`、`panel_stats_fast`）
- **日期**：`2027-01-02`
- **来源**：Phase 0 双图白箱摸底、双图 `diff=0 / pixelDiff=0` 冻结快照探针、单路隔离 A/B/A 与 M1–M5 全矩阵验收（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#15-v090-底层零锁重构gpu-零拷贝局部写simzones-三联动与诚实淘汰实证)）
- **决定**：
  1. 留存 5 大零膨胀底层深度升级（复用既有 **23** 个默认模块 / **45** 项 1:1 配置，零新增 Harmony 冲突面）：`FeatureCircuitBreaker.IsRunnableFast` 无锁槽位 + `SmoothMovementFastPilot` 消灭 `cf.Method` 反射 & `sqDist` 短路；`MapUnitLayerPilot` / `MapLayersFastPilot` 升级 `GetRawTextureData<Color32>()` 零拷贝局部写（解除 `<1024` 大图盲区）；`MetaUnitsAndHousesParallel` 8 桶无锁全并行 `residents` + 去装箱并行死引用预筛；`SimZones` 三联动（`Clear` 同步态世代跳过 + `Units` 热缓存单次查表 + `Islands` 按岛分桶 `AddRange`）；`AdaptiveParallelScheduler` 接管 `Batch<T>.prepare()` 去冗余 `_simple_list` 同步（回退并保留 `Parallel.ForEach` 动态平衡以防 358 批不均负优化）。
  2. **诚实淘汰 `cities_fast` 与 `panel_stats_fast`**：`City.updateCityStatus` 被 `TidesAndCities` 挂有永久 `Transpiler`（`tides.cities.housing`），剩余子项仅 `0.0521 ms/f`；`MapStats.recalcCounters` 并行版在 `1536×1536` 负优化（`0.553/0.448 → 0.670 ms`），单线程版仅 `-0.018 / -0.042 ms`（瓶颈为离散 `Building` 堆对象 LLC Cache Miss）。均彻底清除代码与配置。
- **影响范围**：SmoothWorldBox v0.9.0 底座与既有核心 Pilot、`PerfCollector.cs`、`DiagnosticWindow.cs`、文档及打包脚本（配置键维持 **45** 项 1:1 严格集合相等）。

---

## 二、待确认建议 / 开放选项（**非已确认决定**）

- **后续演进候选**：扩展真实多第三方 `0.51.x` 玩法 Mod 整合包长时联调与 `>15,000` 超大人口档位验证，并待玩家在游戏内配置面板手动点击确认离线 `guide.html` 浏览器唤起体验。
