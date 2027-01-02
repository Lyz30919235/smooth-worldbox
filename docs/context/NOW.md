# NOW.md — 当前状态与下一步

> 最后更新：`2027-01-02`（对象：完成 SmoothWorldBox v0.9.0 底层零锁重构、GPU 零拷贝局部写、SimZones 三联动、分桶全并行、双项诚实淘汰与 M1–M5 全矩阵实机验收）

## 当前目标

完成 **SmoothWorldBox v0.9.0** 交付收口（文档同步、45 项配置 1:1 / 隐私 / 断链核验、纯净零警告构建部署、Git 提交并推送至 GitHub `main`），并在本地游戏 `<WORLDBOX_STEAM_DIR>/Mods/` 保留纯净 `SmoothWorldBox v0.9.0`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 共 4 个有效 Mod。

## 已核实进展

- **v0.9.0 方案 B 底层零膨胀深度升级与实证取舍（5 大升级留存 + 2 项诚实淘汰，详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#15-v090-底层零锁重构gpu-零拷贝局部写simzones-三联动与诚实淘汰实证)）**：
  - **复用既有 23 个默认模块 / 45 项 1:1 配置（零新增 Harmony 冲突面，全部通过 `diff=0 / rngDiff=0 / pixelDiff=0`）**：
    - 底座 `FeatureCircuitBreaker.IsRunnableFast` 无锁槽位化 + `SmoothMovementFastPilot` 按 `ActorAsset` 缓存消除 `cf.Method` 反射 & `sqDist` 短路；
    - `MapUnitLayerPilot` 升级为 `GetRawTextureData<Color32>()` 零拷贝局部写 + 解除 `<1024` 大图盲区，`MapLayersFastPilot` 大散点分支复用零拷贝上传；
    - `MetaUnitsAndHousesParallel` 升级为 8 桶无锁全并行 `residents` + 去装箱并行预筛 `checkEventUnitsDestroy` / `checkEventBuildingsDestroy`；
    - `SimZones` 三联动升级（`Clear` 同步态世代跳过 + `Units` 热缓存单次查表 + `Islands` 按岛分桶 `AddRange`）；
    - `AdaptiveParallelScheduler` 接管 `Batch<T>.prepare()` 去冗余 `checkSimpleListDirty()`（保留 `checkAddRemove()` 与 `Parallel.ForEach` 动态平衡）。
  - **诚实淘汰 2 项候选**：`cities_fast`（`City.updateCityStatus` 被 `TidesAndCities` `tides.cities.housing` 永久 `Transpiler` 阻塞，剩余子项仅 `0.052 ms/f`）与 `panel_stats_fast`（并行版 `1536` `0.553/0.448 → 0.670 ms` 负优化，单线程版仅 `-0.018 / -0.042 ms`，根因为离散 `Building` 堆对象 LLC Cache Miss），已彻底清除代码与配置。
  - **M1–M5 全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）**：
    - **M1**（6 号大人口 3 轮，`DO Perf=OFF`，`120FPS` 共存）：`23/1/0`，整帧 **`-22.5% / -29.3% / -31.3%`**（均 **`-27.7%` / `-9.17 ms`**，P95 `-12.73 ms`）；`SimZones -70.5%~-74.8%`、`MetaChain -58.0%~-61.7%`、`minimap -94.3%~-94.6%`、`u10 -18.0%~-27.0%`、`mapL -59.2%~-61.0%`。
    - **M2**（14 号小人口）：`23/1/0`，**`-0.8%`**（`-0.07 ms`，`120.0 FPS` 稳定）。
    - **M3**（`1536×1536` `tides_endless`，2,000 单位 / `85k–95k` 建筑，2 轮）：`23/1/0`，整帧 **`-33.5% / -30.7%`**（均 **`-32.1%` / `-5.43 ms`**，`B` 绝对整帧 **`11.45–11.49 ms`**，P95 `-11.19 ms`）；`layers -42.0%/-44.4%`、`SimZones -74.1%/-71.8%`、`minimap -76.7%/-72.9%`。
    - **M4**（**三方同开** `SWB + TAC + DO Perf=ON + 120FPS`，6 号存档 2 轮）：`trips=0`，整帧 **`-12.5% / -22.6%`**（均 **`-17.6%` / `-4.78 ms`**，P95 `-9.03 ms`）；`SimZones -64.3%/-65.4%`、`MetaChain -38.2%/-40.2%`、`u10 -19.6%/-24.3%`。
    - **M5**（**三方同开**，14 号小人口）：`16/8/0`，**`-0.2%`**（`120.0 FPS` 稳定）。
  - **离线零警告构建与部署**：版本号升至 `0.9.0`，`dotnet build -c Release --no-incremental` **`0 Warning(s), 0 Error(s)`**；同步 **45** 项配置 1:1 文档；已部署纯净 `v0.9.0` 至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`。

- **v0.8.0 P0 四大核心热点无损深挖与实证取舍（1 新增 + 2 升级 + 2 诚实淘汰，详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#14-v080-p0-四大核心热点无损深挖实证取舍与全矩阵实机验收)）**：
  - **新增 1 条独立模块并升级 2 条既有核心模块（共 23 个默认模块 / 45 项 1:1 配置，全部通过 `diff=0` / GPU 回读 `diff=0` 与三阶段 `HarmonyGuard`）**：
    - `minimap_dirty_upload`（新增）：针对无 mipmap `WorldLayer`（`MapBox.redrawMiniMap`）跳过零变动上传并改用稀疏/子矩形 `SetPixels32 + Apply(false)`（不将 `WorldLayerEdges.redraw` 列入伴随扫描，与 `DiplomacyOverhaul` **零冲突**）；
    - `map_edges_redraw`（升级）：新增 3×N 增量脏格直算路径（`tiles_dirty <= 256` 且 chunk 集合严格匹配时免扫整块）与稀疏/子矩形/零变动跳过 GPU 局部上传；叠加 `minimap_dirty_upload` 后 `1536×1536` **零全量上传**，单路压降 **`minimap -76.0% / -78.0%`**；
    - `meta_dirty_buildings`（升级）：升级为严格等价增量脏城市局部重建（覆盖 `setDirtyBuildings`、`TileZone.setCity`、`City.setKingdom`、`Building.setState/setAnimationState/kill/addBook` 等全部入口）并将 `WildKingdomsManager` 改为连续大块并行与预扩容，6 号图单路隔离 **`obj -78.0% / -67.5%`**。
  - **诚实淘汰 2 条候选**：`actor_post_jobs_fast`（`u1` 被 `TAC` 补丁、`b4` 被 `DO Isolation.cs` 永久 Prefix 阻塞，其余 5 项 6 号图隔离 **`+19.6% / +20.7%`** 负优化）与 `world_beh_fast`（去除被 NML 占用的 `MapBox.clearWorld` 并通过 `rngDiff=0, diff=0` 后，三场景隔离均负优化：`1536×1536` **`+12.4% / +23.0%`**、6 号图 **`+20.4% / +23.0%`**、14 号图 **`+9.8%`**），已彻底清除代码与配置。
  - **全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）**：
    - **M1**（全默认 23 模块，`DO Perf=OFF`，6 号存档 3 轮，`120FPS` 共存）：`23/1/0`，整帧 **`-16.9% / -32.8% / -29.6%`**（均 **`-26.4%` / `-8.96 ms`**，P95 `-12.40 ms`）；`minimap -93.8%~-94.4%`、`obj -61.1%~-77.5%`（`cityInc=879, cities=2129`）、`MetaChain -53.2%~-63.7%`。
    - **M2**（14 号小人口）：**`-0.3%`**（`-0.03 ms`，`120.0 FPS` 稳定）。
    - **M3**（`1536×1536` `tides_endless`，2,000 单位 / `74k–89k` 建筑，2 轮）：`23/1/0`，整帧 **`-46.2% / -45.1%`**（均 **`-45.7%` / `-9.77 ms`**，P95 `-13.95 ms`）；`minimap -75.0%/-75.3%`（`full=0`）、`bComp -97.8%/-98.0%`、`layers -26.2%/-32.7%`。
    - **M4**（**三方同开** `SWB + TAC + DO Perf=ON + 120FPS`，6 号存档 2 轮）：`18/6/0`（`minimap_dirty_upload` 保持 `Active` 且 `minimap -40.1% / -41.0%`），整帧 **`-17.0% / -22.0%`**（均 **`-19.5%` / `-5.05 ms`**，P95 `-9.76 ms`）。
    - **M5**（**三方同开**，14 号小人口）：`16/8/0`，**`+0.1%`**（`120.0 FPS` 稳定）。
    - **合成冲突探针**：给 `MapBox.updateDirtyTile` 注入空 Postfix 后精准单子路径降级：`Active=23/1/0 → 22/2/0`（仅 `minimap_dirty_upload: DegradedByConflict (patches=0, trips=0)`）。
  - **离线零警告构建与部署**：版本号升至 `0.8.0`，`dotnet build -c Release --no-incremental` **`0 Warning(s), 0 Error(s)`**；同步 **45** 项配置 1:1 文档（[../USER_GUIDE.md](../USER_GUIDE.md) 与 `src/SmoothWorldBox/guide.html`）；已部署纯净 `v0.8.0` 至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`。

- **v0.7.0 P0 四大核心热点无损深挖与实证取舍（3 留存 + 1 诚实淘汰，详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#13-v070-p0-四大核心热点无损深挖实证取舍与全矩阵实机验收)）**：
  - **新增 3 条严格等价 `diff=0` 子路径（共 22 个默认启用模块 / 44 项 1:1 配置，均接入三阶段 `HarmonyGuard` 与 `bool __runOriginal` 短路防守）**：
    - `smooth_movement_fast`：零线程池内联优化 `u10_checkSmoothMovement` 中 **`90.5%–91.1%`** 未跨格纯坐标插值单位，跨格单位 100% 委托原版 `Actor.updateMovement`（与 `TidesAndCities` 零冲突），6 号存档单路隔离 **`u10 -22.1% / -26.2%`**；
    - `meta_dirty_units_fast`：单线程初版因原版 `dirty>=3` 已并行而出现 `+56.5% / +21.4%` 回归，升级为**按管理器互不重叠 `Parallel.For` + `ReferenceEquals` 1–2 脏对象快筛 + 稀疏 `unDirty` + 融合单遍 `Subspecies.cacheCounters`**（`PlotManager.cancelPlot` 延后至主线程 + 空 `kingdom` 防护）后成功反转，6 号存档单路隔离 **`units -44.5% / -34.2%`**；
    - `map_layers_fast`：针对无 mipmap 辅助图层跳过零像素变动上传，改用稀疏单像素或子矩形 `SetPixels32 + Apply(false)`（不 Patch `MapLayer.updatePixels`），`1536×1536` 单路隔离 **`layers -24.6% / -18.5%`**、6 号存档 **`mapL -62.3% / -61.0%`**。
  - **诚实淘汰 `vegetation_spread_fast`**：虽通过 `rngDiff=0, diff=0`，但 `1536×1536` 均摊仅 `0.40 ms/f` 且爆发大头为不可跳过的 `addBuilding()`，同时 `DiplomacyOverhaul` 对 `BuildingManager.canBuildFrom` 挂有永久 `Transpiler` 导致同开恒定降级，已彻底清除代码与配置。
  - **冻结快照等价探针（全部 `diff=0`）**：6 号存档与 `1536×1536` 上全部 4 项（含 `BitConverter` 浮点位与 GPU `GetPixels32()` 回读及 `Randy.rand` 双随机数校验）均为 **`diff=0`**。
  - **全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）**：
    - **M1**（全默认 22 模块，`DO Perf=OFF`，6 号存档 3 轮，`120FPS` 共存）：`22/1/0`，整帧 **`-22.0% / -25.7% / -26.0%`**（均 **`-24.6%` / `-7.90 ms`**，P95 `-10.79 ms`）；`u10 -15.2%~-27.6%`、`units -36.5%~-47.0%`、`mapL -61.3%~-62.3%`。
    - **M2**（14 号小人口）：**`-0.5%`**（`-0.04 ms`，`120.0 FPS` 稳定）。
    - **M3**（`1536×1536` `tides_endless`，`2,000` 单位 / `94k–114k` 建筑，2 轮）：`22/1/0`，整帧 **`-28.8% / -29.2%`**（均 **`-29.0%` / `-5.49 ms`**，P95 `-9.60 ms`）；`layers -30.1%/-28.8%`、`bComp -95.8%/-95.4%`、`u5 -35.9%/-39.0%`、`stat -66.1%/-72.8%`。
    - **M4**（**三方同开** `SWB + TAC + DO Perf=ON + 120FPS`，6 号存档 2 轮）：**`15/8/0`**（v0.6+v0.7 新增 6 模块与 DO 零重叠！），整帧 **`-19.4% / -19.8%`**（均 **`-19.6%` / `-5.15 ms`**）。
    - **M5**（**三方同开**，14 号小人口）：**`0.0%`**（`8.35 ms`，`120.0 FPS` 稳定）。
    - **合成冲突探针**：3/3 新子路径精准单子路径降级为 `DegradedByConflict (patches=0, trips=0)`，其余 21 默认模块保持 `Active`。
  - **离线零警告构建与部署**：版本号升至 `0.7.0`，`dotnet build -c Release --no-incremental` **`0 Warning(s), 0 Error(s)`**；同步 **44** 项配置 1:1 文档（[../USER_GUIDE.md](../USER_GUIDE.md) 与 `src/SmoothWorldBox/guide.html`）；已部署纯净 `v0.7.0` 至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`。

- **v0.6.0 P0 三大核心热点无损加速与 `1536×1536` 破案反转（全部 3 条留存，详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#12-v060-p0-三大核心热点无损深挖破案反转与全矩阵实机验收)）**：
  - **Phase 0 零失真白箱破案**：
    - `u5_curTileAction`：6 号存档 `0.864–0.952 ms/f`，**`99.6%–99.9%`** 为提前跳过或普通平地零操作；`WorldBehaviourActionFire._tiles/_fires` 与 `WorldTile.setFireData` 严格同步。
    - `stasuses`：常规起量后稳态达 `2,600–2,800` 状态（`0.86–0.92 ms/f`），`1536×1536` 达 `1,664` 状态（`0.49–0.55 ms/f`）。
    - **`buildings.update_components`（重大破案）**：`1536×1536`（`116k` 建筑、515 batch）高达 `4.296 ms/f`，根因为 `c_components` 中 **100%（7,241/7,241）为 `FULL_IDLE` 满果子 `BuildingFruitGrowth`**，每帧反复执行 `HashSet<string>.Contains("has_resources")` 冷缓存查询（单次 `0.9523 ms/tick`）。
  - **新增 3 条严格等价 `diff=0` 子路径（均接入三阶段 `HarmonyGuard`、`bool __runOriginal` 防护及单子路径热摘除/恢复）**：
    - `actor_tile_action_fast`：零线程池火焰计数无损快筛，6 号存档单路隔离 **`-36.2% / -36.5%`**；
    - `status_update_fast`：低数量单遍融合 + 免空扫 `checkDead`、高数量无锁并行计时预筛（兼容第三方自定义 `StatusAsset`），6 号存档单路隔离 **`-60.6% / -77.9%`**，`1536×1536` **`-61.5% / -69.3%`**；
    - `buildings_components_fast`：彻底取代 v0.5 已淘汰跨批并行老路，零线程池**按批稀疏活跃缓存**休眠满果子灌木与空操作 `Beehive` + 事件精准唤醒 + 内联 `Wheat`/`BuildingSmokeEffect`，`1536×1536` 单路隔离 **`-96.6% / -96.9%`（`-4.170 / -4.427 ms/f`）**、6 号常规存档 **`-17.4% / -28.9%`**。
  - **冻结快照等价探针（全部 `diff=0`）**：6 号存档（`7,946` 单位 / `3,049` 组件）与 `1536×1536`（`2,000` 单位 / `6,324` 满果子灌木）全部 3 项（含合成火焰测试与果树采摘唤醒测试）一次性 `diff=0` 通过。
  - **全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）**：
    - **M1**（全默认 19 模块，`DO Perf=OFF`，6 号存档 3 轮，`120FPS` 共存）：`19/1/0`，整帧 **`-15.5% / -22.0% / -20.1%`**（均 **`-19.2%` / `-5.51 ms`**，`35.1 → 43.5 FPS`，P95 **`-9.85 ms`**）；`u5 -35.6%~-38.1%`、`stat -74.9%~-76.8%`、`bComp -18.7%~-35.3%`。
    - **M2**（14 号小人口）：`8.35 / 8.34 / 8.34 ms`（`0.0%`，`120.0 FPS` 稳定），`bComp -94.4%`。
    - **M3**（**`1536×1536` `tides_endless`**，2,000 单位 / `112k–133k` 建筑，2 轮）：整帧 **`-33.4% / -34.8%`**（均 **`-34.1%` / `-7.22 ms`**，P95 `31.08/32.83 → 20.92/20.59 ms`）；`bComp -96.7%/-96.9%`、`u5 -39.8%/-40.2%`、`stat -65.5%/-73.8%`；零越界/零 OOM。
    - **M4**（**三方同开** `SWB + TAC + DO Perf=ON + 120FPS`，6 号存档 2 轮）：`12/8/0`（v0.6.0 新增 3 模块与 DO 零重叠！），整帧 **`-10.2% / -13.7%`**（均 **`-11.9%` / `-2.81 ms`**）。
    - **M5**（**三方同开**，14 号小人口）：`8.34 / 8.33 / 8.35 ms`（`-0.2%`，`120.0 FPS` 稳定）。
    - **合成冲突探针**：3/3 新子路径精准单子路径降级为 `DegradedByConflict (patches=0, trips=0)`，其余 18 模块保持 `Active`。
  - **离线零警告构建与部署**：版本号升至 `0.6.0`，`dotnet build -c Release --no-incremental` 达成 **`0 Warning(s), 0 Error(s)`**；同步更新 **40** 项配置 1:1 文档（[../USER_GUIDE.md](../USER_GUIDE.md) 与 `src/SmoothWorldBox/guide.html`）；已部署纯净 `v0.6.0` 至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`。

- **v0.5.1 真实第三方大 Mod 深度兼容性加固与 8 组实机联调闭环**（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#11-v051-真实第三方大-mod-深度兼容性审计与实机联调实证tidesandcities-0380--diplomacyoverhaul-v0180)）：
  - **核心守卫升级**：`FeatureCircuitBreaker` + `HarmonyGuard` 升级为声明式 `FeaturePatchPlan` + 三阶段复检（`PostInit` + `PostStartup` + 运行期 `1.5s` / `PostLoad`）+ 单子路径精准热摘除/恢复 + `DiplomacyOverhaul.Perf` fail-safe 软开关透传识别（`Opt.verify == false && Opt.<flag> == false`）；全 17 个 Pilot 接入 `bool __runOriginal` 短路防守，并补齐 `MetaDirtyBuildingsParallel`（`CityManager`/`WildKingdomsManager.beginChecksBuildings`）、`EnemiesFinderFastPilot`（`BaseSimObject.findEnemyObjectTarget(bool)`）与 `RegionPathCacheOptimizer`（原子预检 + `RegionPathFinder.startWave`）漏扫伴随方法。
  - **超大地图（`1536×1536`）边界加固**：`EnemiesFinderFastPilot.OtherRangeDict` 升级为 64 位无碰撞复合键并在 `DisposeAll` 释放超大槽位；全部并行 Pilot 分片改为 64 位乘法并补充 `tile / chunk / zone / pixels.Length` 越界防护。
  - **离线零警告构建**：版本号升至 `0.5.1`；`dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release --no-incremental` 达成 **`0 Warning(s), 0 Error(s)`**。
  - **8 组实机联调矩阵（正常图形模式、只读 + SaveGuard，全 8 组 `trips=0`、零 SmoothWorldBox 异常）**：
    - **A1**（`SWB + TAC + 120FPS`，6 号存档 2 轮）：全 16 默认模块 `Active`，整帧 **`-14.3% / -20.6%`**（均 **`-17.5%`**）；
    - **A2**（14 号小人口）：`+0.1%`，零负优化；
    - **A3**（`1536×1536` `tides_endless` 只读生成，`9,216` chunks，2,000 单位 / 106k–119k 建筑）：零越界/零 OOM，整帧 **`-14.4% (-2.92 ms)`**（`SimZones -76.9%`）；
    - **B1**（`SWB + DO Perf=ON + 120FPS`，6 号存档 2 轮）：整帧 **`-9.5% / -10.8%`**（均 **`-10.2%`**）；
    - **B2**（`ON→OFF→ON` 动态热恢复/热摘除探针 + `DO Perf=OFF` 2 轮）：三态往返 **`9/8/0 → 16/1/0 → 9/8/0`** 100% 通过，`Perf=OFF` 下整帧 **`-22.9% / -21.2%`**（均 **`-22.1%`**）；
    - **B3**（`SWB + DO Perf=ON`，14 号小人口）：`0.0%`，零负优化；
    - **C1**（**三方同开** `SWB + TAC + DO Perf=ON + 120FPS`，6 号存档 2 轮）：`9/8/0` 协同生效，整帧 **`-8.7% / -11.7%`**（均 **`-10.2%`**）；
    - **C2**（**三方同开**，14 号小人口）：`+0.1%`，零负优化。
  - **本地部署状态**：已部署纯净 `SmoothWorldBox v0.5.1`（无临时报告与触发文件残留），并按用户偏好在 `<WORLDBOX_STEAM_DIR>/Mods/` 保留 `SmoothWorldBox`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 共 4 个有效 Mod（已按用户指示移除编译失效的旧版 `日式中文名`）。

- **v0.5 世界循环无损加速（`WorldTick` 4 条留存核心子路径 + 默认关闭 `FramePacing`）已完成全流程实证闭环**：
  - 在全部 v0.4 默认模块开启态下运行白箱探针并完成定向反编译，落地 `actors_fill_visible`、`fav_switcher_scan`、`meta_history_collect`、`enemies_finder_fast` 4 条严格等价核心子路径与默认关闭的 `adaptive_fps_unlock`（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#10-v05-世界循环无损深挖与诚实淘汰实证worldtick--framepacing)）；**诚实淘汰并彻底移除 `buildings_components`**（单路隔离两轮实测 `update_components +10.2% / +16.0%` 负优化）。
  - 严格坚持 **100% 模拟与字段等价** 与 1:1 子路径隔离（规避 `Actor.hasHouse()->checkHomeBuilding()` 副作用 `RISK-013`，对齐原版 `Alliance.countFamilies()` 求和口径），版本号升至 `0.5.0`。
  - 同步更新 [../USER_GUIDE.md](../USER_GUIDE.md) 与离线双语网页 `src/SmoothWorldBox/guide.html`（完整 1:1 注释全部 **36** 项配置）；离线 `dotnet build -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **冻结快照等价、大小人口多轮对照、4+1 冲突探针与 `120FPS` 共存验证**：
  - **严格等价探针（6 号存档冻结快照）**：`TEST_ACTORS_FILL_VISIBLE`（`parDelta=1, diff=0`）、`TEST_FAV_SWITCHER`（`itemParDelta=1, diff=0`）、`TEST_META_HISTORY`（`parDelta=1, rows=1424/1424, 81.841 -> 19.698ms [4.15x], diff=0`）、`TEST_ENEMIES_FINDER`（`tested=808, cacheHitOk=768, diff=0`）。
  - **单路隔离（6 号存档，各 2 轮，60 帧默认口径）**：`enemies_finder_fast`（`b3 -19.3% / -20.5%`）、`fav_switcher_scan`（`cac -38.4% / -39.8%`）、`actors_fill_visible`（`fv -13.5% / -19.8%`）、`meta_history_collect`（`hist -53.5% / -56.8%`，稳态单次 `6.168ms`）；`buildings_components`（`+10.2% / +16.0%`）已诚实淘汰。
  - **全默认 16 模块叠加（6 号存档，`7,091–7,642` 人口，`x5`，60 帧默认口径，3 轮）**：整帧 **`-28.3% / -21.2% / -22.8%`**（三轮均值 **`-24.1%` / `-7.94 ms`**，等效 **`30.4 → 40.1 FPS`，`+31.9%`**），P95 平均压降 **`14.5 ms`**；`MetaChain -47.7%`、`SimZones -72.3%`、`minimap -63.8%`、`layers -12.9%`、`qs -34.1%`、`fv -34.0%`、`cac -44.3%`、`b3 -19.9%`；全 16 默认模块 `Active`（23 处补丁）、`trips=0`、`Player.log` 零 SmoothWorldBox 异常/警告。
  - **小人口（`<500`，14 号存档，`11–43` 单位，`x5`，2 轮）**：稳定 `16.67 ms (60.0 FPS)` 零负优化，高阈值并行分支自动回退串行（`par=0`）。
  - **4+1 冲突探针与 `120FPS` 还原共存**：4 条核心新子路径合成冲突探针 **4/4** 精准单子路径降级为 `DegradedByConflict (patches=0)`；已完整还原第三方 `Mods/120FPS`，实机开启 `adaptive_fps_unlock` 时精准识别 `OneHundredTwentyFPS_NML` 并降级为 `DegradedByConflict (patches=0)`（含 `120FPS` 环境参考单轮：`32.09 / 25.66 / 31.28 ms`，`-19.0% / -6.03 ms`）。
- **前序基线完整保留**：v0.4（`RenderingPrep` 4 子路径）、v0.3（`sim_zones` 4 子路径 + 使用说明及浏览器跳转按钮）、v0.2（元对象脏检查链）与 v0.1（自适应并行调度与区域寻路缓存）全部叠加生效。

## 阻塞与缺口

1. **超大规模（`>15,000` 人口）与高频跨国割地长时回放待补测**：已覆盖大人口（`~7,500`）、小人口（`<500`）、`1536×1536` 超大地图（`2,000` 单位 / `~120k` 建筑）及 `TidesAndCities + DiplomacyOverhaul + 120FPS` 三方同开联调，超大规模人口档位仍待专项长时回归。
2. **浏览器唤起动作人工目视确认**：按钮创建与 `guide.html` 合法 `file://` URI 已核实，待玩家在游戏内配置面板亲自点击确认默认浏览器拉起体验。
3. **B1 单轮报告中 2 个 favorite 模块末态为 `Active` 的原因未取到独立日志**：B1 当时 `Player.log` 被后续轮次覆盖，未做推测；B2/B3/C1/C2 四组均稳定精准降级，B2 `ON→OFF→ON` 探针已验证热恢复与热摘除闭环可靠。

## 下一步

1. 收集玩家在 `TidesAndCities + DiplomacyOverhaul + SmoothWorldBox v0.5.1` 组合下的长时游玩反馈与 `>15,000` 超大人口存档数据，按需评估后续调优方向。

## 证据入口

- 用户使用说明与全开关注释：[../USER_GUIDE.md](../USER_GUIDE.md)
- 原版并行管线与 v0.2/v0.3 实证审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
