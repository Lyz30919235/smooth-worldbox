# WorldBox `0.51.x` 原版并行管线反编译审计报告

> 审计日期：`2026-12-31`
> 审计对象：`game_refs/NML/Assembly-CSharp-Publicized.dll`（Steam BuildID `19962337`；Unity `2022.3.60f1`）
> 版本核验说明：`globalgamemanagers` 与 `resources.assets` 中出现的最高 `0.5x` 版本号为 `0.51.2`（`Config.versionCodeText` 默认 `string.Empty`，运行时最终赋值待实机确认）。
> 审计方式：使用 `ilspycmd 9.0.0.7889` 将目标类型定向反编译至仓库外临时目录 `<SCRATCH_DIR>` 进行人工精读（**静态代码证据**；尚未进行实机运行时 Profiler 采样）。

---

## 1. 原版整体并行执行架构

`MapBox.Awake()` 初始化了 `parallel_options = new ParallelOptions { CancellationToken = base.destroyCancellationToken }`——**未显式设置 `MaxDegreeOfParallelism`**（即默认交由 Mono 线程池自动调度）。

核心开关由 `DebugConfig.enableDefaultOptions()` 设定，并在 `MapBox` 每帧同步：
- `DebugOption.ParallelJobsUpdater` → 默认 **`true`**（同步至 `Config.parallel_jobs_updater`）
- `DebugOption.ParallelChunks` → 默认 **`true`**（`MapChunkManager._is_parallel_enabled`）
- `DebugOption.ChunkBatches` → 默认 **`false`**（`MapChunkManager._batches_enabled`）
- `DebugOption.UseCacheForRegionPath` → 默认 **`true`**
- `DebugOption.SystemSplitAstar` → 默认 **`true`**

> 注：`DebugConfig.editorMastefOptions()` 会把 `ParallelJobsUpdater` 与 `ParallelChunks` 置为 `false`，但仅在开发者编辑器标记生效时触发，不影响 Steam 正式版。

### `JobManagerBase<TBatch, T>.updateBase()` 管线
- 批大小常量：`JobConst.MAX_ELEMENTS = 256`。
- 执行顺序：`clearJobBenchmarks()` → `updateBaseJobsPre()`（主线程）→ `updateBaseJobsParallel()`（`clearParallelResults()` → 若 `Config.parallel_jobs_updater` 为真则 `Parallel.ForEach(_batches_active, parallel_options, ...)`，否则串行 → `applyParallelResults()`）→ `updateBaseJobsPost()`（主线程）→ `saveJobBenchmarks()`。
- **两个值得注意的细节**：
  1. `updateBaseJobsParallel()` **没有最小批次/实体数阈值**，即使只有 1 个批次也会走 `Parallel.ForEach`。
  2. 原版内置 `Bench` 性能统计在 `JobManagerBase.saveJobBenchmarks()` 中**只汇总了 `jobs_pre` 与 `jobs_post`，漏掉了 `jobs_parallel` 内部的单项耗时**（仅记录了整体 `update_jobs_parallel`）。

---

## 2. 原版已并行 vs 仍串行清单

### 2.1 `BatchActors`（共 29 个 Job）

| 阶段 | 原版 Job ID | 说明 |
| :--- | :--- | :--- |
| **Parallel（4 个）** | `prepare`、`update_timers`（`updateParallelChecks`）、`update_visibility`、`update_stats` | 仅包含容器准备、计时器检查、可见性标记与脏属性重算。 |
| **Pre（0 个）** | （无） | 未使用。 |
| **Post / 主线程串行（25 个）** | `update_events_become_adult`、`update_events_hatched`、`update_action_landed`、`update_hunger`、`u1_checkInside`、`u2_updateChildren`、`u3_spriteAnimation`、`u4_deadCheck`、`u5_curTileAction`、`u6_checkFrozen`、`u7_checkAugmentationEffects`（skip=20）、`u8_checkUpdateTimers`、`b1_checkUnderForce`、`b2_checkCurrentEnemyTarget`、`b3_findEnemyTarget`（skip=5）、`b4_checkTaskVerifier`、`b5_checkPathMovement`、`b6_0_update_decision`、`b55_update_natural_death`（skip=20）、`b6_update_ai`、`u10_checkSmoothMovement`、`update_shake`、`update_hovering`、`update_pollinating`、`update_death` | **真正重负荷的 AI、索敌、寻路、移动、动画、瓦片效果全部仍在主线程串行执行。** |

> 附注：`BatchActors.clearParallelResults` 挂载了 `clearParallelSprites()`（清空 `l_parallel_update_sprites`），但目前 `BatchActors` 内部并未挂载 `applyParallelResults` 回调。

### 2.2 `BatchBuildings`（共 15 个 Job）

| 阶段 | 原版 Job ID | 说明 |
| :--- | :--- | :--- |
| **Parallel（7 个）** | `prepare`、`update_scale`、`update_angle`、`update_resource_shaker`、`update_dirty_stats`、`update_shake`、`update_visibility` | 渲染几何插值、摇晃与脏属性重算均已并行。 |
| **Post / 主线程串行（8 个）** | `update_dirty_tiles`、`update_auto_remove`、`update_components`、`update_spread_trees`、`update_spread_plants`、`update_spread_fungi`、`update_poop_turning_into_flora`、`update_dirty_positions` | 建筑逻辑组件、植被扩散与脏瓦片/位置仍在主线程。 |

> 附注：`BatchBuildings.applyParallelResults` 挂载了 `applyTweenActions()`，说明原版已经实现了“并行阶段攒回调、主线程统一执行”的范式。

### 2.3 其他已并行系统

| 系统 | 并行实现 | 观察到的特征 |
| :--- | :--- | :--- |
| `MapBox.updateDirtyMetaContainersAndCleanup()` | `Parallel.ForEach(_list_meta_main_managers, parallel_options, pSystem => pSystem.parallelDirtyUnitsCheck())` | 元管理器的脏单位检查已并行。 |
| `ActorManager.precalculateRenderDataParallel()` | `Parallel.For` 按固定批大小 `256` 预计算渲染数据 | 已并行且已按 256 分批。 |
| `BuildingManager.precalculateRenderDataParallel()` | `Parallel.For` 按固定批大小 `256` 预计算建筑渲染与阴影数据 | 已并行且已按 256 分批。 |
| `MapChunkManager` | `calc_regions`、`calc_links`、`calc_linkedRegions`、`calc_tileEdges`、`calc_neighbourIslands` 均支持 `Parallel.For` / `Parallel.ForEach` | **关键发现**：`DebugOption.ChunkBatches` 默认为 **`false`**，导致前几步默认是**逐个脏区块/岛屿**派发任务，而非使用 `ParallelHelper.getDynamicBatchSize()` 分批；`calc_shuffleRegionTiles` 仍串行。 |

---

## 3. 寻路与全局静态状态审计（关键并发陷阱）

静态反编译揭示：**原版寻路与射线工具重度依赖全局共享可变状态，严禁直接塞进 `Parallel.ForEach`！**

1. **`EpPathFinding.cs.AStarFinder`（静态单例状态）**：
   - 使用静态字段 `_open_list`（`IntervalHeap<Node>`）、`_last_global_region_id`、`result_split_path`；
   - 搜索过程直接原地写入 `StaticGrid.m_nodes[x][y]` 的 `isOpened` / `isClosed` / `parent` / `startToCurNodeLen` 与 `MapRegion.region_path_id` / `used_by_path_lock`（`pParam.use_global_path_lock`）。
2. **`RegionPathFinder`（实例共享临时列表 + 原地染色）**：
   - `MapBox.region_path_finder` 为全局单例，复用 `_temp_regions_cur_wave`、`_temp_regions_next_wave`、`_temp_regions_checked`、`last_globalPath`、`currentWave`；
   - BFS 波前扩散直接原地读写 `MapRegion.is_checked_path`、`path_wave_id`、`region_path`；
   - `cachedPaths` 使用 `string` 键（`pFrom.region.id + "_" + pTarget.region.id`），**每次查询都拼接字符串产生 GC**，且超过 `1000` 条时直接整表 `cachedPaths.Clear()` 引发缓存抖动（thrashing）。
3. **`PathfinderTools`（静态列表复用）**：
   - `raycast()` 复用并清空静态 `List<WorldTile> _raycast_result` 返回给调用方。

---

## 4. 高 Mod 兼容性视角：补丁冲突热区分级

结合 `DEC-004`（**高 Mod 兼容性优先**），我们按第三方内容/玩法 Mod 的常见侵入面将候选目标分为三级：

| 风险等级 | 典型目标类/方法 | 第三方 Mod 侵入概率 | 兼容性策略 |
| :--- | :--- | :--- | :--- |
| **低冲突区（优先切入）** | 原版 `Bench` 观测接口、`JobManagerBase.updateBaseJobsParallel` 参数/阈值调度、`MapChunkManager` 的 `ChunkBatches` 分批策略、`RegionPathFinder` 缓存键/淘汰策略（零改语义）、独立无状态并行算法（Thread-Local 寻路/空间查询引擎） | 低 | 优先在此区开展 v0.1 观测与 v0.2 试点；启动期仍执行 Harmony 补丁检查，命中第三方 Prefix/Transpiler 则自动降级。 |
| **中冲突区（谨慎 + 自动降级）** | `BatchActors` 的局部 Job（如 `u3_spriteAnimation`、`update_shake`、`u10_checkSmoothMovement` 的只读预计算部分）、`BatchBuildings` 的纯几何更新、`b3_findEnemyTarget` / `b5_checkPathMovement` 的只读寻路/目标预筛 | 中 | 绝不整函数 `return false` 粗暴覆盖；仅在**确认无第三方补丁**时将纯计算部分前置到快照并行阶段，结果经主线程提交；异常即时熔断回退。 |
| **高冲突禁区（默认不碰）** | `Actor.b6_updateAI`、`Actor.b6_0_updateDecision`、`Actor.u5_curTileAction`、`Actor.getHit`、特质/事件/王国/外交状态变更逻辑 | **极高** | 各类修仙/种族/战争/剧情 Mod 最爱 Hook 的核心入口。**默认保持主线程原版执行**，绝不为追求“全多核”牺牲生态兼容性。 |

---

## 5. 基于源码证据的 v0.1 / v0.2 落地建议

1. **v0.1 — 白箱多核诊断与低风险调优试点（几乎零 Mod 冲突）**：
   - 复用原版 `Bench` 体系（无需强插大量重型 Harmony Hook），补齐 `jobs_parallel` 单项耗时与 `BatchActors` 25 个 `Post` Job 的耗时分布统计，先在真实大人口存档上**实测定位 Top 3 热点**。
   - 提供可对照的开关与测量：验证 ① 开启 `DebugOption.ChunkBatches`（分批并行区块）、② 为 `JobManagerBase.updateBaseJobsParallel` 加最小批次阈值与可调 `MaxDegreeOfParallelism` 的真实收益。
   - 对 `RegionPathFinder` 做轻量无语义变更优化实验（消除 `id + "_" + id` 字符串分配、避免 1000 条一刀切清空缓存）。
2. **v0.2 — 首个真正高收益并行子系统（按 v0.1 实测 Top 3 决定）**：
   - 若实测寻路（`b5_checkPathMovement` / `RegionPathFinder` / `AStarFinder`）占比较高：优先构建**线程局部（Thread-Local）无锁/无共享状态寻路缓冲**（彻底避开原版静态 `_open_list` 和 `MapRegion` 原地染色），结合只读地形快照 + 主线程回写。
   - 若实测 `b3_findEnemyTarget` 占比较高：优先把周围敌对候选收集/距离粗筛拆为快照并行只读阶段，最终选目标与副作用仍在主线程完成。
   - 所有子系统统一走「Harmony 冲突自检 → 异常熔断回退 → A/B/A 实测验证」闭环。

> **数据驱动更新**：以下静态分析已完成首轮 7,500–7,979 人口实机热点基线采样核验（见第 6 节），证实了「先测量再并行」的必要性——真正的大头与静态直觉存在显著差异。

---

## 6. v0.1 实机热点实测基线（`0.51.2`，约 7,500–7,979 人口）

> 测量日期：`2026-12-31`；环境：WorldBox `0.51.2`（`Game Version: 719`）、Unity `2022.3.60f1`、12 逻辑核 CPU、`x5` 倍速（`ticks=1, mult=5`）；存档：本地 6 号存档（`Plemonora`，`8×8`，初始 `Actors=7979, Buildings=24252`，全程只读 + SaveGuard 保护）。

### 6.1 模块挂载与 A/B/A 单轮实测结果

- **补丁挂载与泛型共享验证**：实机日志确认 `Mono generic sharing detected; patching shared updateBaseJobsParallel once.`，`adaptive_parallel` **`Active (patches=1)`**、`region_path_cache` **`Active (patches=2)`**、`chunk_batches` **`DisabledByUser`**，全程零异常、零熔断。
- **A/B/A 单轮结果**（每阶段预热 `1.5s`、采样 `8.0s`）：
  - `A1 (Vanilla)`：`frame=23.55 ms`（`P95=33.08`），`actors=7.491 ms`，`pop=7649`，`norm=0.98 us/actor`
  - `B  (Pilots)`：`frame=23.74 ms`（`P95=32.26`），`actors=6.557 ms`，`pop=7507`，`norm=0.87 us/actor`
  - `A2 (Vanilla)`：`frame=27.44 ms`（`P95=35.63`），`actors=7.046 ms`，`pop=7399`，`norm=0.95 us/actor`
  - `Delta B vs avg(A1, A2)`：`frame=-6.9%`、`actors=-9.8%`、`norm=-9.6%`（**注**：单轮采样受世界动态波动影响，需后续多轮复测与拆分单试点对照确认）。
- **遥测摘要**：`actors` 并行阶段 `batches=32, parallelWall=0.814 ms, apply=0.001 ms`；`buildings` `batches=96, parallelWall=0.227 ms, apply=0.013 ms`；`RegionPathCache`: `hits=1142, misses=1899, evictions=0`（命中率约 `37.6%`）。

### 6.2 真实 Top 热点排行（来自最终完整快照 & A1 原版基线）

**`[game_total]`（末段帧平均 `27.66 ms` / `36.2 FPS`）**：
1. `actors`：`7.212 ms`（A1 基线 `6.184 ms`）
2. `check_dirty_meta_objects`：`2.495 ms`（**意外大头！**）
3. `cities`：`1.491 ms`
4. `sim_zones`：`1.488 ms`（A1 `1.295 ms`）
5. `redraw_mini_map`：`1.259 ms`
6. `buildings`：`1.088 ms`
7. `quantum_sprites`：`1.013 ms`
8. `map_layers_draw`：`1.012 ms`
9. `check_dirty_meta_units`：`0.883 ms`（A1 `0.729 ms`）
10. `check_references_houses`：`0.770 ms`（A1 `0.852 ms`）
11. `prepare_for_meta_checks`：`0.759 ms`（A1 `0.724 ms`）

**`[actors]` 内部排行（末段合计约 `7.2 ms`）**：
1. `b6_update_ai`：`1.437 ms`（高冲突禁区，默认不动）
2. **`u10_checkSmoothMovement`：`1.358 ms`**（中低冲突，极适合只读位置/插值预计算并行）
3. **`b3_findEnemyTarget`：`1.019 ms`**（中低冲突，只读空间索敌粗筛并行首选）
4. `update_jobs_parallel`：`0.848 ms`（原版已并行）
5. `u5_curTileAction`：`0.785 ms`（高冲突禁区，默认不动）
6. `b6_0_update_decision`：`0.341 ms`（高冲突禁区）
7. `b5_checkPathMovement`：仅 `0.243 ms`（A1 `0.156 ms`——**远低于静态猜测！**）

### 6.3 据实修正的 v0.2 优先级排序

1. **第一优先（低冲突 + 最高总收益）：审计并优化/并行化元对象脏检查链** — `check_dirty_meta_objects`（`2.495 ms`）+ `check_dirty_meta_units`（`0.883 ms`）+ `check_references_houses`（`0.770 ms`）+ `prepare_for_meta_checks`（`0.759 ms`）合计高达 **`4.91 ms`**，几乎占了整帧模拟 CPU 的极大份额，且极少被第三方玩法 Mod Hook！
2. **第二优先（中低冲突 + 高收益）：`u10_checkSmoothMovement`（`1.358 ms`）与 `b3_findEnemyTarget`（`1.019 ms`）** — 两者合计 `2.38 ms`，可通过快照并行预计算 + 主线程提交安全加速。
3. **降级项**：`b5_checkPathMovement` 仅 `0.243 ms`，暂不急于投入复杂 Thread-Local A* 改造（除非后续更大规模/多岛屿存档证实寻路上升为大头）。

---

## 7. v0.2 定向反编译审计与多轮对照实测（元对象脏检查链）

> 审计与实测日期：`2026-12-31`；环境：WorldBox `0.51.2`（`Game Version: 719`）、Unity `2022.3.60f1`、12 逻辑核 CPU、`x5` 倍速；存档：6 号存档（`Plemonora`，`8×8`，初始 `7,979` 人口 / `24,252` 建筑，全程只读 + SaveGuard 保护）。

### 7.1 反编译实证（为什么原版元对象链耗时高达 `4.91 ms`）

1. **`MapBox.checkDirtyMetaObjects()`（`2.495 ms`）**：
   - 串行调用 `kingdoms_wild.beginChecksBuildings()`、`kingdoms.beginChecksBuildings()`、`cities.beginChecksBuildings()` 等 10 个检查项，其中 `Religion/Culture/Language` 仅遍历少量国家/城市，绝大多数开销集中在两个全量建筑重建：
   - **`CityManager.updateDirtyBuildings()`**：`setDirtyBuildings(City pCity)` 接受单个 `pCity` 参数却直接忽略，只设全局 `_dirty_buildings = true`；任意城市有建筑变更时，串行清空所有城市建筑列表并遍历全部城市的所有 `TileZone.buildings_all` 调用 `setKingdomCiv` + `listBuilding`。但每个 `City` 拥有互不相交的 `zones` 与完全独立的 `buildings / buildings_dict_type / buildings_dict_id / stockpiles / storages / _cached_book_ids`，99.9%+ 建筑 `item.kingdom == kingdom` 无需修改，极少数跨国建筑可延后到主线程统一 `setKingdomCiv`。
   - **`WildKingdomsManager.updateDirtyBuildings()`**：任意野生建筑（树木/灌木/矿石等）增删或状态变化即触发，原版通过 `foreach (Building b in World.world.buildings)` 经装箱 `IEnumerator<Building>` 串行扫描全部 `24,252` 栋建筑并写入少数野生王国列表。改用 `getSimpleList()`（直接同步自 `_container._hashSet`，确保与 `foreach` 集合计数严格一致、规避 `dict.Count` 漂移与 `getSimpleArray()` 尾部残留槽位风险）+ 分片 `Parallel.For`（配合单槽 last-kingdom 指针缓存零分配分桶）+ 主线程按分片顺序 `AddRange` 合并，语义与顺序完全等价。
2. **`ActorManager.prepareForMetaChecks()`（`0.759 ms`）**：
   - 位于 `units.checkContainer()` 之后，每帧首次调用 `getSimpleList()` 时因 `_dirty_list` 触发 `HashSet -> List` 拷贝，随后串行扫描约 `7,500–8,000` 个 Actor 按 `isAlive() / kingdom.wild` 分入 4 个列表；将分类扫描改为分片 `Parallel.For` + 预容量主线程合并，无任何 Unity API 或跨对象写入。
3. **`MapBox.checkEventHouses()`（`0.770 ms`）**：
   - `buildings.event_houses` 为真时先清空 `occupied_buildings` 住户与船只计数，再串行遍历全部 Actor 检查 `_home_building` 和 `inside_building`。可将全部 Actor 的只读判定（`isUsable()`、`isAbandoned()`、`city` 归属）及 `home.residents` / `actor.data.id` / `component_docks` 引用预解析前移至分片 `Parallel.For` 收集 `InvalidHome / ValidResidents / ValidBoats / InvalidInside` 四张紧凑表，主线程仅执行确定顺序的提交（免去数千次冷指针解引用）并在末尾复位 `event_houses = false`。
4. **`MapBox.checkDirtyUnits()`（`0.883 ms`，实测后诚实淘汰）**：
   - 原版在 `_list_meta_main_managers`（共 14 个管理器）中脏管理器数 `>= 3` 时本就已调用 `Parallel.ForEach` 并行；大人口存档几乎每帧都有 `>= 3` 个脏管理器。试做紧凑脏数组补丁在 5 轮对照中表现纯噪声波动（`+10.9%` 至 `-16.3%`）且需额外承担未覆盖 `beginChecksUnits/parallelDirtyUnitsCheck` 的冲突面，因此按“无稳定正向收益即淘汰”原则已移除该子补丁，将 `MapBox` 补丁面收窄至收益明确的 2 处（全模组共 7 处补丁）。
5. **暂缓 `u10_checkSmoothMovement` 与 `b3_findEnemyTarget` 的实证依据**：
   - **`b3_findEnemyTarget`**：反编译 `EnemiesFinder` / `EnemyFinderContainer` 证实其内部维护全局静态可变 `Dictionary<Kingdom, EnemyFinderContainer>`、`UnsafeGenericPool<EnemyFinderData>` 且调用非线程安全 `Randy.randomChance()`，并行化需主线程预热 + 绕开静态池且与战斗/AI Mod 冲突面高于元对象链。
   - **`u10_checkSmoothMovement`**：反编译 `Actor.precalcMovementSpeed` 与 `updateMovement` 证实 `x5` 倍速下 `movementDelta` 较大，大量移动单位每帧跨越格边界进入写 Tile/路径的 `updatePathMovement()`，纯插值快路径占比受限。两者留待 v0.3 评估。

### 7.2 v0.2 多轮拆分与叠加对照实测结果（6 号存档，`x5`，每阶段 `1.5s` 预热 + `8.0s` 按帧 `latest_result` 采样）

> 注：v0.2 改进了 `BenchmarkRunner`，由读取原版滑动平均改为按帧累加 `Bench.getBenchResultAsDouble(..., pAverage: false)`（`latest_result`），彻底消除 A1 / B / A2 跨阶段窗口串扰。同时 `Round 1` 处于存档载入初期热身（`A1` 阶段 `check_dirty_meta_objects` 仅 `~0.2 ms`），`Round 2 / Round 3` 代表稳态模拟负载（`check_dirty_meta_objects` 稳定在 `2.30–3.24 ms`）。

| 实验组 | 轮次 | 整帧均耗时 A1 / B / A2 (ms) | 整帧 Delta | P95 A1 / B / A2 (ms) | 元对象链总耗时 A1 / B / A2 (ms) | 元对象链 Delta | `obj` Delta | `prep` Delta | `houses` Delta | `units` Delta |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **实验 1（初版）**：仅 `meta_dirty_buildings` | R1 | 22.81 / 23.09 / 26.92 | **`-7.1%` (`-1.78 ms`)** | 31.75 / 31.85 / 34.31 | 2.631 / 2.963 / 4.711 | `-19.3%` (`-0.708 ms`) | **`-57.7%`** | -2.2% | -4.5% | +14.9% |
| **实验 1（初版）**：仅 `meta_dirty_buildings` | R2（稳态） | 25.53 / **23.37** / 24.68 | **`-6.9%` (`-1.74 ms`)** | 33.14 / **30.55** / 32.40 | 4.679 / **3.064** / 4.686 | **`-34.6%` (`-1.619 ms`)** | **`-62.7%`** | +2.5% | -1.3% | -8.3% |
| **实验 2（初版）**：仅 `meta_units_and_houses` | R1 | 23.40 / 24.23 / 26.59 | **`-3.1%` (`-0.77 ms`)** | 32.54 / 32.33 / 34.53 | 2.785 / 3.745 / 4.755 | `-0.7%` (`-0.025 ms`) | +22.7% | **`-43.4%`** | **`-11.3%`** | +10.9% |
| **实验 2（初版）**：仅 `meta_units_and_houses` | R2（稳态） | 25.42 / **24.14** / 24.47 | **`-3.2%` (`-0.81 ms`)** | 33.61 / **31.30** / 32.58 | 4.623 / **4.066** / 4.472 | **`-10.6%` (`-0.482 ms`)** | +4.0% | **`-48.2%`** | **`-15.5%`** | `-16.3%` |
| **实验 3（初版）**：v0.2 全默认模块叠加 | R2（稳态） | 27.38 / **24.82** / 26.68 | **`-8.2%` (`-2.21 ms`)** | 36.17 / **33.46** / 39.03 | 5.166 / **3.184** / 5.195 | **`-38.5%` (`-1.996 ms`)** | **`-55.4%`** | **`-49.3%`** | **`-12.6%`** | `+1.6%` |
| **实验 4（修订定稿）**：`getSimpleList` + `houses` 预解析 + 剔除 `checkDirtyUnits` 全叠加 | R1 | 22.74 / **22.61** / 27.64 | **`-10.2%` (`-2.58 ms`)** | 33.09 / **30.83** / 36.60 | 2.547 / **2.304** / 4.998 | **`-38.9%` (`-1.469 ms`)** | **`-69.7%`** | **`-44.6%`** | **`-39.7%`** | +18.9%（原版） |
| **实验 4（修订定稿）**：全默认模块叠加 | R2（稳态） | 25.01 / **22.73** / 24.87 | **`-8.9%` (`-2.21 ms`)** | 32.32 / **29.89** / 31.71 | 4.624 / **2.526** / 4.805 | **`-46.4%` (`-2.188 ms`)** | **`-67.7%`** | **`-44.9%`** | **`-34.9%`** | +16.3%（原版） |
| **实验 4（修订定稿）**：全默认模块叠加 | R3（稳态） | 24.56 / **21.93** / 25.14 | **`-11.7%` (`-2.91 ms`)** | 32.07 / **28.86** / 32.89 | 4.817 / **2.265** / 5.022 | **`-54.0%` (`-2.654 ms`)** | **`-67.5%`** | **`-47.3%`** | **`-41.5%`** | -7.0%（原版） |

### 7.3 实测结论、冲突探针实证与诚实评估

1. **修订定稿全面胜出且可复现**：在改用 `getSimpleList()` 对齐容器语义、在工作线程预解析 `home.residents` / `actor.data.id` / `component_docks` 并剔除无稳定收益的 `checkDirtyUnits` 补丁后，实验 4 在稳态 R2/R3 实测元对象链总压降达到 **`-46.4% ~ -54.0%`（`-2.19 ~ -2.65 ms`）**，整帧三轮均值 **`-10.3%`（`-2.57 ms`，单轮 `-8.9% ~ -11.7%`）**，P95 帧时间下降 **`2.1–4.0 ms`**。
2. **各子项拆解**：
   - `MetaDirtyBuildingsParallel`（`CityManager` + `WildKingdomsManager`）：最大贡献项，修订定稿 3 轮稳定压降 `check_dirty_meta_objects` **`67.5%–69.7%`**。
   - `MetaUnitsAndHousesParallel` 中 `prepareForMetaChecks` 稳定压降 **`44.6%–47.3%`**；`checkEventHouses` 经主线程零冗余解引用改造后，压降幅度由初版 `~13%` 跃升至 **`34.9%–41.5%`**。
   - `MapBox.checkDirtyUnits` 因原版 `>=3` 时已并行，无稳定收益且增加冲突面，已诚实移除。
3. **合成冲突 Mod 真机验证（`HarmonyGuard`）**：构造临时第三方 NML 探针 Mod 分别对 `City.listBuilding`（Postfix）与 `Actor.checkHomeBuilding`（Prefix）打补丁，实机启动加载 6 号存档证实 `PostInit` 准确拦截冲突，将 `meta_dirty_buildings` 与 `meta_units_and_houses` 原子降级为 `DegradedByConflict (patches=0, trips=0)` 并安全回退原版运行，其余无冲突模块（`adaptive_parallel`、`region_path_cache`）保持 `Active`，全程零异常（验证完成后已移除临时探针）。
4. **对 v0.1 单轮 `actors` 数据的修正**：多轮复测证实稳态下 `actors` 自身基本持平（`+0.6% / +0.9%`），说明 v0.1 单轮 `actors=-9.8%` 含有较高世界动态噪声；真正稳定可复现的整帧大头收益来自 v0.2 元对象脏检查链并行化。
5. **稳定性与模拟一致性**：全部实机压测中 `Player.log` 零 SmoothWorldBox 异常/警告、全模组 7 处补丁 `trips=0`，人口（`7,979 -> ~7,000`）与建筑（`24,252 -> ~22,600–24,025`）演化一致，且 6 号存档保持完全只读。

---

## 8. v0.3 定向反编译审计、白箱探针与多轮实测（`sim_zones` 无损深挖与 `cities` 实证评估）

> 核验日期：`2026-12-31`；核验对象：反编译 `SimObjectsZones`、`ChunkObjectContainer`、`MapChunk`、`MapChunkManager`、`WorldTile`、`TileZone`、`TileIsland`、`IslandsCalculator`、`Building`、`BuildingManager`、`Kingdom`、`City`、`CityManager`、`CityBehCheckFarms`，以及 6 号大人口存档与 14 号小人口存档只读实机压测。

### 8.1 白箱探针实证：`cities` 为何不硬做，而 `sim_zones` 是绝佳低冲突切入点

在 6 号存档（`Plemonora`，`~7,450–7,666` 人口 / `24,144` 建筑 / `32` 城市，`x5` 倍速）上运行临时白箱探针（已于测试后移除）得到两项关键实证：

1. **`CityManager.update`（`cities`，实测 `1.166 ms/帧`）不适合硬做跨城市并行**：
   - `updateTotalFood` 仅 `0.091 ms/帧`、`updateCitizens` 仅 `0.021 ms/帧`（合计仅 `0.112 ms/帧`，低于线程池同步收益门槛）；
   - `updateCityStatus` 为 `0.456 ms/帧`，但 **每帧平均仅 `1.61` 个脏城市**（`1,252` 次 / `776` 帧），缺乏跨城市并行宽度，且内部调用非线程安全的 `buildings.LoopRandom()`（`Randy`）、静态共享 `MetaObject<CityData>._family_counter` 及 `CityBehCheckFarms`；
   - `ai.update`（`0.120 ms/帧`）+ `ai.updateSingleTasks`（`0.434 ms/帧`）合计 `0.554 ms/帧`（占 `47.5%`），属于高冲突玩法 AI 状态写路径。
   - **结论**：诚实记录实证数据，v0.3 不强行并行化 `cities`。

2. **`SimObjectsZones.recalc`（`sim_zones`，`0.1s` 触发一次，均摊 `1.7–2.1 ms/帧`，每 ~6 帧爆发 `10.5–12.5 ms` 长帧尖刺）具备极高无损优化空间**：
   - `checkUnits`：`4.88–5.01 ms/次`（最大头；随机访问 `WorldTile._units` 与 `ChunkObjectContainer`）；
   - `checkBuildings`：`1.88–2.72 ms/次`（全图 `24,151` 栋建筑全扫，但 `buildings_dirty` 触发时平均仅 `17.89 / 1,024` 个脏区块、含 `571.7` 栋建筑——**`42x` 算法冗余**）；
   - `clear_tiles`：`1.58–1.80 ms/次`（平均清理 `6,471.5` 个互不重复 `WorldTile._units`）；
   - `islands.recalcActors`：`1.43–1.44 ms/次`（`actor → current_tile → region → island` 三级指针跳转缓存未命中）；
   - `clear_chunks`：`1.11–1.16 ms/次`（`1,024` 个独立 `MapChunk.objects` 容器清理）。

### 8.2 并发陷阱与严格模拟等价不变量

- **`Kingdom.isEnemy()` 静态字典竞态避坑**：反编译 `Kingdom.isEnemy` 证实其写入非线程安全的 `cache_enemy_check.dict`；因此 `sim_zones_units` 工作线程绝不调用 `isEnemy()`，仅基于纯只读字段预筛出极少数占领/敌对候选，统一交回主线程按原版顺序调用 `updateConquest` 与 `isEnemy`。
- **`Docks.hasOceanTiles()` 非只读副作用避坑**：反编译 `Docks.hasOceanTiles` 证实其内部调用 `recalculateOceanTiles()` 修改 `tiles_ocean`，且当海洋格归零时会直接调用 `building.startDestroyBuilding()`（进而触发 `MusicBox.playSound`、修改 `WorldTile.building` 与非线程安全的 `_dirty_building_chunks`）；因此 `sim_zones_buildings` 并行分支严禁在工作线程调用 `hasOceanTiles()`，仅做纯只读码头候选收集，统一回到主线程执行 `hasOceanTiles()` 与 `island.addDock()`。
- **`Building.chunk` 与 `TileZone.buildings_all` 严格对齐**：反编译 `Building.setBuilding`、`BuildingManager` 与 `MapChunkManager` 证实每栋建筑都在 `current_tile.zone.buildings_all` 中注册、`building.chunk == current_tile.chunk`，且每个 `MapChunk` 持有完整 `chunk.zones`；扫描全部 `chunks`（1,024 个 bool）即可覆盖通过 `setBuildingsDirty(chunk)` 或 `clearObjects(true)` 标脏的全部区块，不漏 `fullClear()` 路径。
- **零锁分片与顺序等价**：`sim_zones_units` 按 `(uint)chunk.id & (W - 1)` 模分区将所有格子与区块划归互不重叠的工作线程，阶段二按 `w = 0..W-1` 顺序写入，保证每个 `tile._units` 与 `chunk.objects` 的元素集合及顺序与原版完全一致；`sim_zones_islands` 并行预解析指针后在主线程按 `0..count-1` 顺序追加 `island.actors`。

### 8.3 v0.3 实机多轮 A/B/A 对照与合成冲突验证

1. **6 号大人口存档单子路径隔离（`x5`，各 2 轮，其余 8 项关闭）**：
   - 仅 `sim_zones_buildings`：`checkBuildings` **`-96.5% / -85.4%`**，`sim_zones` 总计 **`-10.3% / -15.0%`**（`trips=0`）。
   - 仅 `sim_zones_units`：`checkUnits` **`-71.4% / -73.1%`**，`sim_zones` 总计 **`-33.3% / -36.8%`**，P95 降 `8.1–9.2 ms`（`trips=0`）。
   - 仅 `sim_zones_clear`：`clear_tiles` **`-76.4% / -75.9%`**，`clear_chunks` 首轮 **`-74.1%`**（稳态 `last=0.279ms`，次轮 B 期偶发单次 GC 停顿），`trips=0`。
   - 仅 `sim_zones_islands`：`islands.recalcActors` **`-51.9% / -53.6%`**，`sim_zones` 总计 **`-20.4% / -15.3%`**（`trips=0`）。

2. **6 号大人口存档全默认模块叠加（3 轮，`1.5s` 预热 + `8.0s` 采样，`7,194–7,653` 人口 / `22,521–24,262` 建筑）**：

| 轮次 | 整帧 Delta (ms) | P95 (A均值 → B) | `MetaChain` Delta | `SimZones` 均摊 Delta | `SimZones` 各子项压降（`units / bld / tiles / chunks / isl`） |
| :--- | :---: | :---: | :---: | :---: | :--- |
| Round 1 | **`-20.4%` (`-6.90 ms`)** | `47.5 → 34.8 ms` (`-12.7 ms`) | `-43.3%` (`-2.096 ms`) | **`-72.8%` (`-1.501 ms/f`)** | `-76.1% / -93.9% / -71.2% / -69.1% / -46.9%` |
| Round 2 | **`-7.2%` (`-2.54 ms`)** | `47.5 → 41.3 ms` (`-6.2 ms`) | `-48.3%` (`-3.240 ms`) | **`-71.7%` (`-1.680 ms/f`)** | `-75.2% / -85.4% / -72.2% / -70.3% / -42.3%` |
| Round 3 | **`-9.6%` (`-3.22 ms`)** | `47.5 → 39.1 ms` (`-8.4 ms`) | `-49.3%` (`-2.976 ms`) | **`-73.0%` (`-1.754 ms/f`)** | `-75.8% / -92.9% / -72.4% / -54.5% / -54.3%` |
| **三轮均值** | **`-12.4%` (`-4.22 ms`)** | **`-9.1 ms`** | **`-47.0%` (`-2.771 ms`)** | **`-72.5%` (`-1.645 ms/f`)** | 全 12 处补丁 `trips=0` |

3. **小人口（`<500`）防负优化回归（14 号存档，`x5`，2 轮，实机 `9–46` 单位 / `1,859–2,287` 建筑）**：
   - 帧时间稳定 `16.67 ms (60.0 FPS)`（`0.0% / -0.1%`），零负优化；
   - `sim_zones_units` / `sim_zones_clear` / `sim_zones_islands` / `meta_units_and_houses` / `meta_dirty_buildings(city)` 并行分支均由阈值保护自动回退串行（`par=0`）；
   - `adaptive_parallel` 在 1 批次小人口下压降 `actors` 步耗 **`-48.1% / -19.0%`**，`sim_zones_buildings` 脏区块快路径仍贡献 **`-74.7% / -74.1%`** 收益。

4. **4 条 v0.3 子路径实机合成冲突探针（4/4 精准单子路径隔离通过）**：
   - 第三方探针打 `ChunkObjectContainer.addBuilding`（Postfix）→ 仅 `sim_zones_buildings` 降级为 `DegradedByConflict (patches=0, trips=0)`，其余 7 模块 `Active`；
   - 第三方探针打 `SimObjectsZones.addUnit`（Postfix）→ 仅 `sim_zones_units` 降级为 `DegradedByConflict (patches=0, trips=0)`，其余 7 模块 `Active`；
   - 第三方探针打 `WorldTile.clearUnits`（Postfix）→ 仅 `sim_zones_clear` 降级为 `DegradedByConflict (patches=0, trips=0)`，其余 7 模块 `Active`；
   - 第三方探针打 `IslandsCalculator.recalcActors`（Prefix）→ 仅 `sim_zones_islands` 降级为 `DegradedByConflict (patches=0, trips=0)`，其余 7 模块 `Active`。

5. **v0.3 复审深度加固与逐元素等价性真机实证（`2026-12-31`）**：
   - **逐元素严格等价验证**：在冻结的 6 号存档（`7,979` 单位 / `24,149` 建筑 / `1,024` 区块）上，对比原版与 SmoothWorldBox v0.3 在 `fullClear()+recalc()`（4 条并行路径全触发）与 5 脏区块局部重建（`sim_zones_buildings` 串行快路径）下的全部输出：`diffChunkBld=0`、`diffChunkUnits=0`、`diffChunkKingdomsSet=0`、`diffTileUnits=0`、`diffIslActors=0`、`diffIslDocks=0`、`diffConquest=0`、`diffDangers=0`。
   - **码头主线程安全回归**：全图 1,024 区块标脏触发 `SimZonesBuildingsPilot` 并行分支，实测 13 次 `Docks.hasOceanTiles()` 调用 **`offMainThread=0`**。
   - **多树木低人口防误触回归**：在 `buildings=24,149`、模拟 `units < MinParallelClearTiles` 下验证 `clearChunkObjects(false)` 正确回退串行（`par=0, fb=1`），`clearChunkObjects(true)` 允许并行（`par=1`）。
   - **复审后 6 号存档纯净版 A/B/A 回归**：`SimZones -75.1%`（`units -78.1% / bld -95.8% / tiles -74.8% / chunks -71.1% / isl -55.6%`）、`MetaChain -44.3%`、整帧均值 **`-17.0%`（`-6.18 ms`）**、P95 降 **`10.85 ms`**，全部 12 处补丁 `trips=0`。

---

## 9. v0.4 渲染准备层全量白箱画像、等价性与多轮实测（零玩法冲突）

> 核验日期：`2027-01-01`；核验对象：在全部 v0.3 默认模块开启态下反编译审计 `WorldLayerEdges`、`UnitLayer`、`QuantumSpriteLibrary`、`CoreSystemManager<,>`、`MetaObject<TData>`、`ItemManager`、`FamilyManager` 及 `AllianceManager`，并在 6 号大人口存档与 14 号小人口存档执行只读压测与合成冲突探针。

### 9.1 v0.3 开启后的全量剩余热点画像（6 号存档，`7,557` 人口 / `24,244` 建筑，`x5`，291 帧稳态）

在全部 v0.3 默认模块开启态下，使用临时只读白箱探针（测试后已清除）拆解出以下零/极低 Mod 冲突的渲染准备层热点：
1. **`WorldLayerEdges.redraw()`（`1.182 ms/f`）**：占 `redraw_mini_map`（`1.273 ms/f`）的 **93%**；`avgDirtyChunks=9.05`（展开 8 邻域后约 `45–80` 个区块），而 `edges.updatePixels` 仅占 `0.051 ms/f`（`world.updatePixels` 仅 `0.048 ms/f`），核心开销全在互不重叠 `chunk.tiles[]` 的纯 CPU `redrawTile`。
2. **`UnitLayer.UpdateDirty()`（`0.866 ms/f`）**：`updatePixels` 仅 `0.035 ms/f`，核心开销全在串行遍历全图约 `7,557` 个 Actor 计算小地图像素颜色。
3. **`QuantumSpriteManager`（`1.556 ms/f`）**：其中两项合计占 **`1.160 ms/f`**（比其余所有项之和还大 10 倍）：
   - `family_species_icons`（`0.642 ms/f`）：全表遍历 `World.world.families` 并做可见性过滤与图标绘制；
   - `favorites_items`（`0.518 ms/f`）：哪怕玩家 **0 件收藏物品**，依然每帧全扫上万件 `World.world.items`。
4. **其余项**：`b6_update_ai`（`2.049 ms/f`）/`u5_curTileAction`（`1.581 ms/f`）/`b6_0_update_decision`（`0.445 ms/f`）属高冲突玩法禁区；`b3_findEnemyTarget`（`1.622 ms/f`，其中 `findEnemiesFrom` `0.974 ms/f`）留待后续专项评估。

### 9.2 定向反编译并发避坑与 100% 比特级等价不变量

- **`MetaObject<TData>.getColor()` 懒初始化竞态避坑**：反编译证实 `getColor()` 在 `_cached_color == null` 时会写字段；因此 `MapUnitLayerPilot` 先在主线程极速预热全部国家/文化/氏族/联盟的 `_cached_color`，工作线程仅读 `_cached_color`（若偶发 `null` 则置 `NeedsMainColor` 交回主线程计算），零跨线程写入。
- **`Family.getActorAsset()` 懒缓存与 Unity 资源边界**：`family.getActorAsset()` 会延迟写入 `_cached_species`，`getSpriteIcon()` / `getSprite()` / `drawQuantumSprite()` 涉及 Unity 渲染状态；因此 `QuantumFamilyIconsPilot` 与 `QuantumFavoriteItemsPilot` 工作线程**仅做纯只读可见性预筛**，所有资产缓存与绘制均严格在主线程按原版顺序执行。
- **`CoreSystemManager<,>` 容器语义对齐**：`FamilyManager` 与 `ItemManager` 继承自 `CoreSystemManager<,>`，不具备 `getSimpleList()`，须先在主线程调用 `checkLists()` 将 `_hashset` 同步至 `list`，再并行只读遍历 `list`，确保与原版 `foreach` 严格等价。
- **零侵入收藏物品扫描**：`QuantumFavoriteItemsPilot` 不 Hook `Item.switchFavorite()`，因此兼容任何直接修改 `item.data.favorite` 的第三方 Mod。
- **异常回退不丢脏块**：`MapEdgesRedrawPilot` 将 `chunksToRedraw.Clear()` 放在 `Parallel.For` 之后（紧接 `updatePixels()` 之前），极端异常熔断回退原版时不丢帧。

### 9.3 逐像素 / 逐元素严格等价探针与 4 条子路径真机实测

1. **严格等价探针（6 号存档冻结快照，`7,979` 单位 / `24,149` 建筑 / `1,024` 区块 / `1,143` 家族 / `8,801` 物品）**：
   - `TEST_EDGES`（64 脏区块并行 + 空帧跳过）：`parDelta=1, emptySkipDelta=1, diffPixels=0, dirtyAfter=0, toRedrawAfter=0`。
   - `TEST_UNIT_LAYER`：`parDelta=1, diffPixels=0, prevVanilla=7979, prevPilot=7979, diffPrevElems=0`。
   - `TEST_QS_FAMILY_DELEGATE` / `TEST_QS_FAV_DELEGATE`（直接通过 `asset.draw_call` 静态委托触发，证实 Mono 下 Harmony Prefix 正常拦截已绑定静态委托）：`parDelta=1, diffSprites=0`；稳态压测中 `QsFamilyIcons` 正常绘制 `visible=1084–1103` 个家族图标。

2. **6 号大人口存档单子路径隔离（`x5`，各 2 轮，其余 12 项关闭）**：
   - 仅 `map_edges_redraw`：`redraw_mini_map` **`-64.1% / -64.8%`**（`-0.853 / -0.953 ms/f`），`par=277, serial=52`。
   - 仅 `qs_favorite_items`：`favorites_items` **`-57.2% / -54.3%`**（`-0.289 / -0.260 ms/f`），`quantum_sprites` **`-21.9% / -18.8%`**，`par=539`。
   - 仅 `map_unit_layer`：`map_layers_draw` **`-10.7% / -13.5%`**（`-0.168 / -0.206 ms/f`），`par=175`。
   - 仅 `qs_family_icons`：`family_species_icons` **`-12.2% / -14.9%`**（`-0.068 / -0.084 ms/f`），`quantum_sprites` **`-4.3% / -8.2%`**，`par=608`。
   - **全部 4 条子路径两轮均呈稳定显著正收益，全部留存（无淘汰项）。**

3. **6 号大人口存档全默认模块叠加（3 轮，`1.5s` 预热 + `8.0s` 采样，`7,115–7,645` 人口 / `22,818–24,276` 建筑）**：

| 轮次 | 整帧 A1 / B / A2 (ms) | 整帧 Delta | P95 A1 / B / A2 (ms) | `MetaChain` | `SimZones` | `RenderPrep`（`minimap / layers / qs / fam / fav`） |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| Round 1 | 32.03 / **26.69** / 34.38 | **`-19.6%` (`-6.51 ms`)** | 45.84 / **34.89** / 45.95 | `-45.1%` (`-2.203 ms`) | `-71.3%` (`-1.495 ms/f`) | `-65.5% / -10.2% / -25.3% / -22.5% / -50.2%` |
| Round 2 | 34.88 / **28.58** / 35.99 | **`-19.4%` (`-6.86 ms`)** | 45.28 / **34.92** / 48.93 | `-53.6%` (`-3.544 ms`) | `-74.6%` (`-1.713 ms/f`) | `-68.5% / -15.4% / -28.8% / -25.4% / -52.3%` |
| Round 3 | 35.60 / **31.03** / 36.94 | **`-14.4%` (`-5.24 ms`)** | 50.50 / **39.59** / 51.26 | `-49.9%` (`-3.485 ms`) | `-76.6%` (`-1.943 ms/f`) | `-60.9% / -6.0% / -28.6% / -24.8% / -54.9%` |
| **三轮均值** | — | **`-17.8%` (`-6.20 ms`)** | **`-11.5 ms`** | **`-49.5%` (`-3.077 ms`)** | **`-74.2%` (`-1.717 ms/f`)** | **`-65.0% / -10.5% / -27.6% / -24.2% / -52.5%`** |

4. **小人口（`<500`）防负优化回归（14 号存档，`x5`，2 轮，`30–44` 单位 / `2,090–2,243` 建筑）**：
   - 帧时间稳定 `16.67 ms (60.0 FPS)`（`-0.1% / 0.0%`），零负优化；
   - `MapUnitLayer`、`QsFamilyIcons`、`QsFavoriteItems` 及全部大人口阈值并行分支自动回退串行（`par=0`）；
   - `adaptive_parallel`（`actors -21.4% / -28.0%`）、`sim_zones_buildings`（`-76.8% / -68.4%`）与 `map_edges_redraw`（`-5.9% / -6.1%`）持续提供正收益。

5. **4 条 v0.4 子路径实机合成冲突探针（4/4 精准单子路径隔离通过）**：
   - 探针打 `WorldLayerEdges.redrawTile`（Postfix）→ 仅 `map_edges_redraw: DegradedByConflict (patches=0)`，其余 11 个默认模块 `Active`；
   - 探针打 `UnitLayer.clear`（Postfix）→ 仅 `map_unit_layer: DegradedByConflict (patches=0)`，其余 11 个默认模块 `Active`；
   - 探针打 `Family.getActorAsset`（Postfix）→ 仅 `qs_family_icons: DegradedByConflict (patches=0)`，其余 11 个默认模块 `Active`；
   - 探针打 `Item.getActor`（Postfix）→ 仅 `qs_favorite_items: DegradedByConflict (patches=0)`，其余 11 个默认模块 `Active`。
   - 全部 12 个默认启用模块正常态共 16 处补丁、`trips=0`，`Player.log` 零 SmoothWorldBox 异常/警告。

---

## 10. v0.5 世界循环无损深挖与诚实淘汰实证（`WorldTick` + `FramePacing`）

> 核验日期：`2027-01-01`；核验对象：在全部 v0.4 默认模块开启态下进行一次性白箱探针细拆与定向反编译（`MapBox`、`ActorManager`、`SpriteSwitcher`、`FavoriteItemSpriteSwitcher`、`FavoriteUnitSpriteSwitcher`、`MetaObject<T>`、`City`、`Kingdom`、`Alliance`、`War`、`Wheat`、`Poop`、`EnemiesFinder`、`EnemyFinderContainer`、`EnemyFinderData`、`PlayerConfig`、`OneHundredTwentyFPS_NML` 等），并在 6 号大人口存档与 14 号小人口存档执行等价探针、单路隔离、多轮叠加与合成冲突探针。

### 10.1 白箱探针实证与 `buildings_components` 诚实淘汰

在 6 号存档（`7,523` 人口 / `24,284` 建筑 / `8,587` 物品 / `1,143` 家族，`x5`，60 帧默认口径，400 帧稳态）上取得以下细拆数据：
1. **`update_meta_history`（单次爆发 `96.913 ms`，均摊 `0.242 ms/f`）**：最大头为 `WarManager`（`32.729 ms`，20 场战争占 `33.8%`），其次 `CityManager`（`10.307 ms`）、`world_object`（`8.624 ms`）、`KingdomManager`（`8.314 ms`）、`ReligionManager`（`8.312 ms`）、`AllianceManager`（`6.779 ms`）、`SubspeciesManager`（`3.984 ms`）、`CultureManager`（`3.360 ms`）、`FamilyManager`（`2.168 ms`）、`LanguageManager`（`2.032 ms`）、`ClanManager`（`0.808 ms`）。
2. **`check_anything_changed`（`0.537 ms/f`，391/400 帧触发）**：`SpriteSwitcher.checkAllStates()` 占 `99.8%`，其中 **`FavoriteItemSpriteSwitcher.hasAny()` 独占 `0.4364 ms/f`（`80%`，`trueCnt=0`）**。
3. **`actors_fill_visible`（`0.638–0.699 ms/f`）**：即使 `vis=0.0`，原版仍每帧串行遍历 `7,623.9` 个 Actor。
4. **`EnemiesFinder.findEnemiesFrom`（`0.959 ms/f`，188.2 次/帧，占 `b3_findEnemyTarget` 的 `74.4%`）**：`hitRate=28.8%`、`99.8%` 为默认 `pChunkRange`；`findInChunk` 占 `77.8%`，`addEnemyList`（装箱 `AddRange`）占 `12.6%`。
5. **`buildings.update_components`（实证淘汰）**：探针因对 121 万次组件调用插桩计时将其放大为 `2.274 ms/f`（其中 `Wheat` 占 `95.4%`），但实现跨批纯计时并行后在 6 号存档执行 2 轮无插桩单路隔离 A/B/A 压测，显示原版实际仅 **`0.54–0.68 ms/f`**，而并行版本 `update_components` 为 **`+10.2% / +16.0%`（`+0.067 / +0.087 ms/f` 负优化）**；因此按诚实淘汰原则彻底移除 `buildings_components`。

### 10.2 定向反编译避坑与严格等价探针

- **`Actor.hasHouse()` 隐蔽非只读副作用（已登记 `RISK-013`）**：`Actor.hasHouse()` → `getHomeBuilding()` → `checkHomeBuilding()` 会在房屋失效时原地调用 `clearHomeBuilding()` 与 `changeHappiness("just_lost_house")`。`MetaHistoryCollectPilot` 并行前在主线程统一清理失效房屋，工作线程仅只读校验 `_home_building`。
- **原版 `Alliance.countFamilies()` 口径差异**：反编译与等价探针证实原版 `Alliance.countFamilies()` 直接对各成员王国 `kingdom.getFamilies()` 求和，未做跨王国去重；`MetaHistoryCollectPilot` 严格对齐原版求和口径，实现全 1,424 行逐字段 `diff=0`。
- **冻结快照严格等价探针（6 号存档，`7,848` 人口 / `24,233` 建筑 / `8,772` 物品 / `1,142` 家族）**：
  - `TEST_ACTORS_FILL_VISIBLE`：`parDelta=1, diff=0, lastMs=0.216ms`；
  - `TEST_FAV_SWITCHER`：`itemParDelta=1, vItem0=False/pItem0=False, vItem1=True/pItem1=True, vUnit0=True/pUnit0=True, diff=0`；
  - `TEST_META_HISTORY`：`parDelta=1, rows=1424/1424, vanillaMs=81.841ms, pilotMs=19.698ms (4.15x), homeFixes=0, diff=0`；
  - `TEST_ENEMIES_FINDER`（`pRange=0` 与 `force_look_all_chunks=true` 确定性状态）：`tested=808, cacheHitOk=768, diff=0`。

### 10.3 单路隔离、全默认 16 模块 3 轮叠加、小人口回归与冲突探针

1. **6 号大人口存档单子路径隔离（`x5`，各 2 轮，60 帧默认口径，其余全关）**：
   - `enemies_finder_fast`：`b3_findEnemyTarget` **`-19.3% / -20.5%`**（`-0.250 / -0.277 ms/f`）→ **留存**；
   - `fav_switcher_scan`：`check_anything_changed` **`-38.4% / -39.8%`**（`-0.176 / -0.182 ms/f`）→ **留存**；
   - `actors_fill_visible`：`actors_fill_visible` **`-13.5% / -19.8%`**（`-0.082 / -0.114 ms/f`）→ **留存**；
   - `meta_history_collect`：`update_meta_history` **`-53.5% / -56.8%`**（稳态 `last=6.168ms`, `homeFixes=0`）→ **留存**；
   - `buildings_components`：`update_components` **`+10.2% / +16.0%`**（`+0.067 / +0.087 ms/f`）→ **淘汰移除**。

2. **纯净 v0.5 全默认 16 模块叠加（6 号存档，3 轮，`1.5s` 预热 + `8.0s` 采样，`7,091–7,642` 人口，`x5`，60 帧默认口径）**：

| 轮次 | 整帧 A1 / B / A2 (ms) | 整帧 Delta | P95 avgA → B (ms) | `MetaChain` | `SimZones` | `RenderPrep`（`minimap / layers / qs`） | `WorldTick`（`fv / cac / b3`） |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- | :--- |
| Round 1 | 31.28 / **23.86** / 35.28 | **`-28.3%` (`-9.42 ms`)** | 48.36 → **30.25** (`-18.1`) | `-48.2%` | `-72.4%` | `-67.5% / -13.5% / -35.3%` | **`-34.3% / -43.3% / -21.4%`** |
| Round 2 | 33.09 / **25.82** / 32.48 | **`-21.2%` (`-6.96 ms`)** | 43.64 → **31.68** (`-12.0`) | `-50.8%` | `-71.6%` | `-65.1% / -13.5% / -31.3%` | **`-36.1% / -41.2% / -16.4%`** |
| Round 3 | 33.86 / **25.19** / 31.41 | **`-22.8%` (`-7.44 ms`)** | 44.95 → **31.43** (`-13.5`) | `-44.1%` | `-72.9%` | `-58.8% / -11.8% / -35.7%` | **`-31.5% / -48.4% / -21.8%`** |
| **三轮均值** | **32.90 → 24.96 ms** | **`-24.1%` (`-7.94 ms`)** | **`-14.5 ms`** | **`-47.7%`** | **`-72.3%`** | **`-63.8% / -12.9% / -34.1%`** | **`-34.0% / -44.3% / -19.9%`** |

   > 等效帧率 **`30.4 → 40.1 FPS`（`+31.9%`）**；全 16 默认模块 `Active`（23 处补丁）、`trips=0`，`Player.log` 零 SmoothWorldBox 异常/警告。

3. **小人口（`<500`）防负优化回归（14 号存档，`x5`，2 轮，`11–43` 单位 / `2,198–2,658` 建筑）**：
   - 稳定 `16.67 ms (60.0 FPS)`（`0.0% / 0.0%`），零负优化；高阈值并行分支全自动回退串行（`ActorsFillVisible par=0, MetaHistoryCollect par=0, SimZonesUnits par=0, SimZonesClear par=0, SimZonesIslands par=0`）。

4. **4+1 合成与真实第三方冲突探针（5/5 精准单子路径隔离通过）**：
   - `Actor.isLying` (Postfix) → 仅 `actors_fill_visible: DegradedByConflict (patches=0)`，其余 15 个默认模块 `Active`；
   - `SpriteSwitcher.checkAllStates` (Postfix) → 仅 `fav_switcher_scan: DegradedByConflict (patches=0)`，其余 15 个默认模块 `Active`；
   - `WorldObject.startCollectHistoryData` (Postfix) → 仅 `meta_history_collect: DegradedByConflict (patches=0)`，其余 15 个默认模块 `Active`；
   - `EnemyFinderContainer.getData` (Postfix) → 仅 `enemies_finder_fast: DegradedByConflict (patches=0)`，其余 15 个默认模块 `Active`；
   - 真实第三方 `OneHundredTwentyFPS_NML` 共存且开启 `adaptive_fps_unlock` → 精准识别并降级 `adaptive_fps_unlock: DegradedByConflict (patches=0)`，其余 16 个默认模块 `Active`、`trips=0`；该含 `120FPS` 环境单轮参考对照（`7,440–7,684` 人口，`x5`）：`32.09 / 25.66 / 31.28 ms`（**`-19.0%` / `-6.03 ms`**，P95 `45.32 → 33.55 ms`）。

---

## 11. v0.5.1 真实第三方大 Mod 深度兼容性审计与实机联调实证（`TidesAndCities 0.38.0` + `DiplomacyOverhaul v0.18.0`）

> 核验日期：`2027-01-01`；环境：WorldBox `0.51.2` + NeoModLoader `1.2.0.1` + Unity `2022.3.60f1`（原有第三方 `120FPS` 全程保留共存；所有第三方源码仅在仓库外临时目录静态审计，严禁入库）。

### 11.1 静态深度审计与重叠冲突矩阵

1. **`TidesAndCities 0.38.0`（奔流：海权与王冠，`GUID: TidesAndCitiesNaval`，126 个源码文件，支持最大 `1536×1536` 地图）**：
   - 在 `OnModLoad()` 内完成全部 Harmony 补丁注册，与 SmoothWorldBox 16 个默认启用模块**无任何直接目标或伴随方法冲突**：
     - `VesselDisplay.cs` 对 `ActorManager.calculateVisibleActors` 打 Postfix（SmoothWorldBox `ActorsFillVisiblePilot` 仅优化其上游 `fillVisibleObjects()` 并保持输出顺序与原版一致，完全兼容）；
     - `Arsenal.cs` 对 `Item.getSprite` 打 Postfix（SmoothWorldBox `QuantumFavoriteItemsPilot` 仅在主线程调用 `Item.getSprite()`，完全兼容）；
     - `ProductionRuntime.cs` 对 `City.updateCityStatus` 与 `Building.hasResidentSlots` 打 Transpiler（SmoothWorldBox 未拦截这两个方法，完全兼容）。
   - **超大地图（`tides_endless`: `1536×1536`，`9,216` 个 chunk）边界排查**：
     - 修复 `EnemiesFinderFastPilot.OtherRangeDict` 原先的 `chunkId * 10000 + range` 整型键，升级为无碰撞 64 位复合键 `((long)chunkId << 20) | ((uint)range & 0xFFFFFu)`，并在 `DisposeAll` 释放超大 `DefaultSlots`；
     - 全部并行 Pilot（`MapEdgesRedrawPilot`、`MapUnitLayerPilot`、`SimZonesBuildingsPilot`、`SimZonesUnitsPilot`、`SimZonesClearPilot`、`SimZonesIslandsPilot`、`QuantumFamilyIconsPilot`、`QuantumFavoriteItemsPilot`、`FavSwitcherScanPilot`、`ActorsFillVisiblePilot`）统一将分片乘法改为 64 位整数运算，并补充 `tile / chunk / zone / pixels.Length` 越界与空指针防护。

2. **`DiplomacyOverhaul v0.18.0`（外交大修，`GUID: lapis0x0_diplomacy_overhaul`，162 个源码文件，共 198 处 Harmony 补丁）**：
   - 在 `OnModLoad()` 通过 `PatchAll()` 一次性挂载，其内置 `Code/Perf/` 目录采用 **软开关透传** 设计（关闭 `vd_perf_enabled` 时不卸载 Harmony 补丁，仅在 Prefix 内判断 `Opt.*` 放行），与 SmoothWorldBox 存在 **7 处直接/伴随重叠**：

| SmoothWorldBox 模块 | 重叠目标 / 伴随方法 | `DiplomacyOverhaul` 补丁位置 | v0.5.1 协同策略 |
| :--- | :--- | :--- | :--- |
| `meta_dirty_buildings` | `CityManager.updateDirtyBuildings`、`WildKingdomsManager.beginChecksBuildings`（**v0.5.1 补齐伴随扫描**） | `Code/Perf/CityBuildings.cs`、`WildBuildings.cs` | `Perf=ON` 精准降级为 `DegradedByConflict (patches=0)`；`Perf=OFF` 自动热恢复 `Active (patches=2)` |
| `sim_zones_buildings` | `SimObjectsZones.checkBuildings` | `Code/Perf/SimZones.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=1)` |
| `map_edges_redraw` | `WorldLayerEdges.redraw` | `Code/Perf/Edges.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=1)` |
| `qs_family_icons` | `QuantumSpriteLibrary.drawFamilySpeciesIcons` | `Code/Perf/VisualThrottle.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=1)` |
| `qs_favorite_items` | `QuantumSpriteLibrary.drawFavoriteItemsMap` | `Code/Perf/Favorites.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=1)` |
| `fav_switcher_scan` | `FavoriteItemSpriteSwitcher.hasAny`、`FavoriteUnitSpriteSwitcher.hasAny` | `Code/Perf/Favorites.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=2)` |
| `enemies_finder_fast` | `EnemyFinderContainer.findEnemiesOfKingdomInChunk`、`BaseSimObject.findEnemyObjectTarget`（**v0.5.1 补齐伴随扫描**） | `Code/Perf/EnemySearch.cs` | `Perf=ON` 降级 `patches=0`；`Perf=OFF` 热恢复 `Active (patches=3)` |

   - 另补齐 `RegionPathCacheOptimizer` 缺失的原子预检与伴随方法 `RegionPathFinder.startWave(MapRegion)`。

### 11.2 v0.5.1 三阶段动态冲突守卫加固（`HarmonyGuard` + `FeatureCircuitBreaker`）

- 将全部 17 个 Pilot 迁移至声明式 `FeaturePatchPlan`，新增单子路径追踪字典实现精准 `_harmony.Unpatch(target, patchMethod)` 热摘除与恢复（绝不影响其余模块，且绝不自动恢复 `TrippedByException`）。
- 三阶段复检生命周期：`PostInit`（初始预检挂载）→ `PostStartup`（首帧后 `1.0s` 复检，捕获晚于 SmoothWorldBox 的 `PostInit`/首帧注册补丁）→ `RuntimeCheck`（运行期每 `1.5s` 及每次读档结束后低频复检）。
- 针对 `DiplomacyOverhaul.Perf` 提供严格 fail-safe 的软开关透传识别白名单：仅当 `p.owner == "lapis0x0.diplomacy_overhaul"`、精确命名空间与类名命中、`Opt.verify == false` 且对应 `Opt.<flag> == false` 时放行，否则保守按冲突降级；所有 Prefix 补充 `bool __runOriginal` 首行短路，消除切换瞬间窗口双打风险。

### 11.3 8 组实机联调矩阵（正常图形模式、只读 + SaveGuard，全 8 组 `trips=0`、零 SmoothWorldBox 异常）

| 组别 | Mod 组合与场景 | 模块状态（Active / Degraded / Tripped） | 整帧 A1 / B / A2 (ms) | 整帧 Delta（平均） | 关键子系统表现 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **A1** | `SWB + TAC + 120FPS`（6 号存档 `7,279–7,650`，2 轮） | `16 / 1 / 0`（仅 `adaptive_fps_unlock` 降级） | R1: `27.51 / 25.51 / 32.02`<br>R2: `28.65 / 23.22 / 29.88` | **`-14.3%` / `-20.6%`**<br>（均 **`-17.5%`**） | `MetaChain -34.8%/-50.5%`、`SimZones -64.2%/-67.4%`、`minimap -60.3%/-64.6%`、`b3 -13.1%/-19.8%` |
| **A2** | `SWB + TAC + 120FPS`（14 号小人口 `8–37`，1 轮） | `16 / 1 / 0` | `8.34 / 8.35 / 8.34` | `+0.1%`（`+0.01 ms`） | 零负优化（`120.0 FPS` 稳定） |
| **A3** | `SWB + TAC + 120FPS`（`1536×1536` `tides_endless` 只读生成，`9,216` chunks，2,000 单位 / 106k–119k 建筑） | `16 / 1 / 0` | `20.69 / 17.36 / 19.87` | **`-14.4%`（`-2.92 ms`）** | `P95 32.70 → 23.79 ms`、`SimZones -76.9%`（`bld -96.3%`）、`MetaChain -39.0%`、`minimap -23.6%`；零越界/零 OOM |
| **B1** | `SWB + DO (Perf=ON) + 120FPS`（6 号存档 `7,066–7,647`，2 轮） | 末态 `11 / 6 / 0`\* | R1: `23.63 / 21.72 / 24.37`<br>R2: `24.30 / 21.57 / 24.10` | **`-9.5%` / `-10.8%`**<br>（均 **`-10.2%`**） | `SimZones -59.3%/-60.3%`、`MetaChain -26.2%/-25.6%`、`layers -9.4%/-5.3%`、`qs -26.6%/-33.4%` |
| **B2** | `SWB + DO (ON→OFF→ON 探针 + Perf=OFF) + 120FPS`（6 号存档 `7,010–7,595`，2 轮） | **Phase1**: `9/8/0` → **Phase2**: `16/1/0` → **Phase3**: `9/8/0` | R1: `24.93 / 22.10 / 32.43`<br>R2: `33.61 / 25.78 / 31.82` | **`-22.9%` / `-21.2%`**<br>（均 **`-22.1%`**） | 动态热恢复与热摘除 7/7 精准往返通过；`MetaChain -43.0%/-48.8%`、`SimZones -68.9%/-68.0%`、`minimap -64.7%/-62.3%`、`b3 -22.0%/-21.3%` |
| **B3** | `SWB + DO (Perf=ON) + 120FPS`（14 号小人口 `19–35`，1 轮） | `9 / 8 / 0` | `8.33 / 8.33 / 8.33` | `0.0%`（`0.00 ms`） | 零负优化（`120.0 FPS` 稳定） |
| **C1** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（6 号存档 `7,342–7,679`，2 轮） | `9 / 8 / 0` | R1: `22.97 / 21.52 / 24.18`<br>R2: `23.42 / 21.38 / 24.99` | **`-8.7%` / `-11.7%`**<br>（均 **`-10.2%`**） | `SimZones -58.7%/-61.5%`、`MetaChain -20.1%/-31.8%`、`layers -11.5%/-9.6%`、`fv -4.8%/-26.6%`；零异常 |
| **C2** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（14 号小人口 `13–40`，1 轮） | `9 / 8 / 0` | `8.34 / 8.34 / 8.33` | `+0.1%`（`+0.01 ms`） | 零负优化（`120.0 FPS` 稳定） |

> \* 注（如实记录观察边界）：**B1** 报告末态快照中 `qs_favorite_items` 与 `fav_switcher_scan` 处于 `Active`（其余 5 个重叠模块为 `DegradedByConflict`）；因该次 `Player.log` 被后续轮次覆盖，未进一步断定触发原因；在 **B2**、**B3**、**C1**、**C2** 四组实测中，全部 7 个重叠模块在 `DO Perf=ON` 时均精准保持 `DegradedByConflict (patches=0)`，且 **B2** 的 `ON→OFF→ON` 探针已 100% 证实运行期自动热恢复与热摘除闭环可靠。

---

## 12. v0.6.0 P0 三大核心热点无损深挖、破案反转与全矩阵实机验收

> 核验日期：`2027-01-01`；环境：WorldBox `0.51.2` + NeoModLoader `1.2.0.1` + Unity `2022.3.60f1`（保留 `TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 共 4 个有效 Mod 完整共存，全程正常图形模式、只读 + SaveGuard）。

### 12.1 Phase 0 零失真白箱根因剖析（吸取 v0.5 插桩教训，全程无逐项 `Stopwatch`）

1. **`u5_curTileAction`（`BatchActors.u5_curTileAction`）**：
   - P0-1（6 号存档 `DO Perf=ON`，`7,691` 单位）：原生 Bench **`0.952 ms/f`**；`skip_update_done=1,055 (13.9%)` + `pure_noop_ground=6,517 (85.8%)` = **`99.7%`** 无需主线程操作，仅 `hit_non_ground=26 (0.3%)`。
   - P0-2（6 号存档 `DO Perf=OFF`，`7,639` 单位）：原生 Bench **`0.864 ms/f`**；**`99.6%`** 跳过/无操作，仅 `hit_non_ground=30 (0.4%)`。
   - P0-3（`1536×1536`，`2,000` 单位）：原生 Bench **`0.281 ms/f`**；**`99.9%`** 跳过/无操作，仅 `hit_non_ground=2 (0.1%)`。
   - 源码确认 `WorldTile.setFireData(bool)` 与 `WorldBehaviourActionFire._tiles` / `_fires` 严格同步，可零线程开销按全局与分区火焰计数做 O(1) 无损快筛。

2. **`stasuses`（`StatusManager.update`）**：
   - P0-1（`532–540` 状态）：原生 Bench `0.090 ms/f`；`sleeping` 占 `70.7%`，`has_action=17 (3.2%)`，`checkDeadReadonlyScanMs=0.0204 ms`。
   - P0-2（`887–892` 状态）：原生 Bench `0.149 ms/f`（稳态后段涨至 **`2,600–2,800` 状态**、`0.86–0.92 ms/f`）。
   - P0-3（`1536×1536`，`1,515` 状态）：原生 Bench `0.259–0.383 ms/f`（稳态 `1,664` 状态约 `0.49–0.55 ms/f`）。
   - 采用两级自适应策略：低状态数（`<1024`）走单遍融合循环并在零死亡状态/零回调时跳过 `checkDead` 倒序空扫；高状态数自动切入无锁并行计时预筛 + 主线程有序提交；仅当 `StatusAsset.get_sprites_count` 等于原版默认方法句柄且 `sprite_list != null` 时工作线程直读长度，100% 兼容第三方自定义 `StatusAsset`。

3. **`buildings.update_components`（`1536×1536` `4.296 ms/f` 重大破案）**：
   - **P0-3（`1536×1536`，`116,119` 建筑、`515` batch）**：原生 Bench **`4.296 ms/f`**（`batch-level` 实测 `515/515` 全部非空，纯循环 **`2.0936 ms/f` / `4.07 us/batch`**，差值来自 `runUpdater` 计时开销）。
   - **惊人结构**：全图 `c_components` 里的全部 **`7,241` 个组件 100.0% 都是 `BuildingFruitGrowth`（`fruit_bush`），且 `7,241/7,241 (100.0%)` 处于 `FULL_IDLE` 满果子空转态**（无需倒计时！）。
   - **微基准铁证**：`fruit.hasResourcesToCollect() x7,241` 单次耗时高达 **`0.9523 ms/tick`**（内部走 `BaseSystemData.custom_data_flags` 的 **`HashSet<string>.Contains("has_resources")`** 字符串哈希查询！），`isUsable()` 仅 `0.1147 ms/tick`，`isNormal()` 仅 `0.0634 ms/tick`。
   - **P0-1 / P0-2（6 号常规存档，`24,214–24,251` 建筑、`95` batch）**：`c_components` 共 `3,049–3,050` 个（`Wheat=2,908`、`BuildingBiomeFoodProducer=55`、`BuildingFruitGrowth=51` [50–51 满果子空转]、`BuildingSmokeEffect=46`、`BuildingEffectSpawnDrop=14`、`Docks=13` 等），其中纯 `Wheat` 独占的 21 个 batch 仅 `0.0144–0.0155 ms/f`（`0.7 us/batch`）。
   - **破案反转**：彻底摒弃 v0.5 负优化的跨批 `Parallel.For` 老路，改用零线程池开销的**按批稀疏活跃组件缓存（`buildings_components_fast`）**：休眠 `FULL_IDLE` 果树与空操作 `Beehive`，通过 `setHaveResourcesToCollect` / `reset` / `setState` / `setAnimationState` / `clear` 精准唤醒或清理，内联 `Wheat` 与 `BuildingSmokeEffect`（提取单次 `Time.deltaTime`），其余/多组件/第三方自定义组件 100% 原序走原版 `Building.updateComponents`。

### 12.2 冻结快照严格等价探针（全部 `diff=0`）

- **6 号大人口存档（`7,946` 单位 / `24,231` 建筑）**：
  - `TEST_U5_TILE_ACTION`：`tested=7946, fastNoop=7850, anyFire=False, diff=0, fireSynthTested=1, fireSynthDiff=0`；
  - `TEST_STATUS_UPDATE`：`total=61, checked=61, skippedSideEffect=0, workers=4, diffSingle=0, diffPar=0, diff=0`；
  - `TEST_BLD_COMPONENTS`：`totalInC=3049, fullIdleFruit=51, beehiveNoop=0, activeExpected=2998, cacheActiveSeen=2998, wakeOk=1, wakeDiff=0, diff=0`。
- **`1536×1536` 超大地图（`2,000` 单位 / `88,253` 建筑）**：
  - `TEST_U5_TILE_ACTION`：`tested=2000, fastNoop=2000, anyFire=False, diff=0, fireSynthTested=1, fireSynthDiff=0`；
  - `TEST_STATUS_UPDATE`：`total=4, checked=4, skippedSideEffect=0, workers=4, diffSingle=0, diffPar=0, diff=0`；
  - `TEST_BLD_COMPONENTS`：`totalInC=6324, fullIdleFruit=6324, beehiveNoop=0, activeExpected=0, cacheActiveSeen=0, wakeOk=1, wakeDiff=0, diff=0`（遥测 `calls=8087, emptySkip=8086, dispatched=1`）。

### 12.3 单路隔离 A/B/A 实证（三条候选全部稳定正收益，全部留存）

| 候选子路径 | 6 号大人口存档（2 轮） | `1536×1536` 超大地图（2 轮） | 14 号小人口（1 轮） | 判定 |
| :--- | :--- | :--- | :--- | :---: |
| `actor_tile_action_fast` | `u5_curTileAction` **`-36.2% / -36.5%`**（`-0.308 / -0.306 ms/f`） | （见 M3 叠加 `-40.0%`） | `frame +0.2%`, `u5 -8.7%`（零负优化） | **留存** |
| `status_update_fast` | `stasuses` **`-60.6% / -77.9%`**（稳态 `-0.681 ms/f`，整帧 `-3.2%`） | `stasuses` **`-61.5% / -69.3%`**（`-0.225 / -0.342 ms/f`，整帧 `-3.9% / -2.6%`） | `frame -0.2%`, `stat -33.6%`（`par=0` 自动回退） | **留存** |
| `buildings_components_fast` | `update_components` **`-17.4% / -28.9%`**（`-0.095 / -0.152 ms/f`） | `update_components` **`-96.6% / -96.9%`**（**`-4.170 / -4.427 ms/f`**，整帧 **`-26.7% / -24.0%`**） | `update_components` **`-93.3%`**（`-0.076 ms/f`），`frame +0.3%` | **留存** |

### 12.4 全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）

| 组别 | 场景与 Mod 组合 | 状态（Active / Degraded / Tripped） | 整帧 A1 / B / A2 (ms) | 整帧 Delta（均值） | v0.6.0 新增 3 子项表现 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **M1** | 全默认 19 模块（`DO Perf=OFF` 内存态，6 号存档 `7,392–7,675`，3 轮，`120FPS` 共存） | `19 / 1 / 0` | R1: `23.51 / 21.93 / 28.37`<br>R2: `28.41 / 22.51 / 29.30`<br>R3: `29.04 / 24.49 / 32.30` | **`-15.5% / -22.0% / -20.1%`**<br>（均 **`-19.2%` / `-5.51 ms`**，`35.1 → 43.5 FPS`，P95 `-9.85 ms`） | `u5`: **`-38.1% / -38.0% / -35.6%`**<br>`stat`: R2 **`-76.8%`**, R3 **`-74.9%`**<br>`bComp`: **`-18.7% / -21.9% / -35.3%`** |
| **M2** | 全默认 19 模块（`DO Perf=OFF`，14 号小人口 `9–28`，1 轮） | `19 / 1 / 0` | `8.35 / 8.34 / 8.34` | **`0.0%`**（`120.0 FPS` 稳定） | `bComp -94.4%`（`-0.096 ms/f`），零负优化 |
| **M3** | 全默认 19 模块（`1536×1536` `tides_endless`，`2,000` 单位 / `112k–133k` 建筑，`DO Perf=OFF`，2 轮） | `19 / 1 / 0` | R1: `20.17 / 13.94 / 21.70`<br>R2: `20.90 / 13.97 / 21.92` | **`-33.4% / -34.8%`**<br>（均 **`-34.1%` / `-7.22 ms`**，P95 `31.08/32.83 → 20.92/20.59 ms`） | `bComp`: **`-96.7% / -96.9%`**（**`-4.267 / -4.525 ms/f`**）<br>`u5`: **`-39.8% / -40.2%`**<br>`stat`: **`-65.5% / -73.8%`** |
| **M4** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（6 号存档 `7,320–7,654`，2 轮） | `12 / 8 / 0`\* | R1: `22.65 / 20.47 / 22.96`<br>R2: `22.91 / 20.65 / 24.97` | **`-10.2% / -13.7%`**<br>（均 **`-11.9%` / `-2.81 ms`**） | `u5`: **`-38.1% / -37.8%`**<br>`stat`: **`-63.8% / -76.2%`**<br>`bComp`: **`-17.5% / -31.0%`** |
| **M5** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（14 号小人口 `7–18`，1 轮） | `12 / 8 / 0` | `8.34 / 8.33 / 8.35` | **`-0.2%`**（`120.0 FPS` 稳定） | `bComp -94.3%`，零负优化 |

> \* 注：v0.6.0 新增的 3 个模块与 `DiplomacyOverhaul.Perf` **零重叠**，故三方同开时活跃模块数由 v0.5.1 的 `9/8/0` 提升至 **`12/8/0`**，6 号存档平均收益由 `-10.2%` 提升至 **`-11.9%`**。

### 12.5 新子路径合成冲突探针（3/3 精准单子路径隔离通过）

- `Actor.checkDieOnGroundBoat` (Postfix) → 仅 `actor_tile_action_fast: DegradedByConflict (patches=0, trips=0)`，其余 18 个默认模块 `Active`；
- `Status.updateAnimationFrame` (Postfix) → 仅 `status_update_fast: DegradedByConflict (patches=0, trips=0)`，其余 18 个默认模块 `Active`；
- `BuildingFruitGrowth.update` (Postfix) → 仅 `buildings_components_fast: DegradedByConflict (patches=0, trips=0)`，其余 18 个默认模块 `Active`。

> 同步修复：`AutoBenchmarkRunner.DoPerfForceOffWait` 原先依赖 `_stateTimer < 0.05f` 触发切换，在大地图单帧耗时 `>50ms` 时可能被跳过；v0.6.0 改为 `_doPerfForceApplied` 一次性布尔保证必执行。

---

## 13. v0.7.0 P0 四大核心热点无损深挖、实证取舍与全矩阵实机验收

> 核验日期：`2027-01-02`；环境：WorldBox `0.51.2` + NeoModLoader `1.2.0.1` + Unity `2022.3.60f1`（全程保留 `SmoothWorldBox`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 共 4 个有效 Mod 完整共存，正常图形模式、只读 + SaveGuard）。

### 13.1 Phase 0 零失真白箱根因剖析（双阶段：Phase A 零插桩原生 `Bench` → Phase B 粗粒度只读统计）

1. **`u10_checkSmoothMovement`（`BatchActors.u10_checkSmoothMovement`）**：
   - Phase A 原生：6 号存档 `DO Perf=OFF` **`0.956 ms/f`**（均 `1.076`）、`DO Perf=ON` **`0.901 ms/f`**（均 `1.027`），`1536×1536`（2k 单位）`0.111 ms/f`。
   - **关键占比**：6 号存档 **`pureInterpNoCross` 高达 `90.5%–91.1%`**，`willCrossTile` 仅 **`5.2%`**，`needsCalibrate` 仅 **`3.82%–4.44%`**；`hasCanFlip=99.8%` 但全部单位共用 `ActorAssetLibrary` 默认恒真 `check_flip` 委托（`<>c.<linkAssets>b__15_0`）；`TidesAndCities` 仅补丁 `Actor.moveTo` / `findCurrentTile`，零冲突。
   - **方案**：零线程池内联快路径 **`smooth_movement_fast`**（前置 `beh_actor_target != null` 短路、消除默认委托与二次 `Sqrt`、跨格单位 100% 原样委托原版 `Actor.updateMovement`）。

2. **`buildings.update_spread_plants / trees / fungi`（诚实淘汰）**：
   - Phase A 原生：6 号存档 `0.026 + 0.013 + 0.017 = 0.056 ms/f`；`1536×1536` **`0.164 + 0.207 + 0.032 = 0.403 ms/f`**（427 个 batch 同帧同步爆发，`plants` `68.2%`、`trees` `53.4%` 撞区块上限，但仍真实触发 `6,327` 植物 / `3,818` 树木 `addBuilding()`）。
   - **淘汰铁证**：`DiplomacyOverhaul/Code/Government/Reforms.Settle.cs` 对 `BuildingManager.canBuildFrom` 挂有永久 Harmony **`Transpiler`（`Patch_BuildBiome`）**，即使 `DO Perf=OFF` 也恒定触发 `HarmonyGuard` 安全降级 `DegradedByConflict (patches=0)`；结合均摊收益有限且核心爆发成本在不可跳过的 `addBuilding()`，决定**诚实淘汰并彻底移除代码与配置**。

3. **`check_dirty_meta_units`（`MapBox.checkDirtyUnits` —— 单线程负优化 → 并行反转）**：
   - Phase A 原生：6 号存档 **`0.757–0.843 ms/f`**（`dirty>=3` 占 `62%–64%`，均值 `1.01–1.05 ms/call`）；脏对象极稀疏（`families` `1.5/1,136 = 0.1%`，`subspecies` `1.1%–1.2%`，`kingdoms_wild` `0.6%`）。
   - **单线程版教训**：首版单线程合并虽然省下总 CPU，但因原版在 `dirty>=3` 时已使用 12 核 `Parallel.ForEach`，单线程塞回主线程导致单路隔离负优化 **`+56.5% / +21.4%`**。
   - **并行升级方案 **`meta_dirty_units_fast`****：保留按管理器互不重叠的 `Parallel.For`（阈值 `swb_min_parallel_dirty_units_actors=1024`），叠加直接下标稀疏收集、**1–2 脏对象 `ReferenceEquals` 零解引用快筛**、稀疏 `unDirty` 与单遍融合 `Subspecies.cacheCounters()`（`PlotManager.cancelPlot` 严格延迟至主线程），并补齐 `dying/civ` 空 `kingdom` 防空保护。

4. **`map_layers_draw` 与 GPU 纹理上传**：
   - Phase A 原生：6 号存档 **`0.709–0.777 ms/f`**（`LavaLayer` 437/437 帧无条件上传 **`0.080–0.090 ms/f`**），`1536×1536` **`1.161 ms/f`**（`PixelFlashEffects` 独占 **`0.408 ms/f`**，其中 92.6% 为 9.4 MB RGBA32 纹理上传）。
   - **方案**：**`map_layers_fast`**（仅针对无 mipmap 的 `PixelFlashEffects` / `LavaLayer` / `BurnedTilesLayer` / `FireLayer` 跳过零变动上传，改用稀疏单像素 `<=64` 或子矩形 `SetPixels32 + Apply(false)`；绝不 Patch `MapLayer.updatePixels`，与 v0.4 模块零自冲突）。

### 13.2 冻结快照严格等价探针（全部 `diff=0`、`rngDiff=0`）

- **6 号大人口存档**：
  - `TEST_SMOOTH_MOVEMENT`: `tested=705–1238, diff=0`（精确 `BitConverter` 浮点位一致）；
  - `TEST_META_DIRTY_UNITS`（并行升级后）: `handled=True, dirtyMgrs=11, didScan=True, objsCompared=54, nullKingDying=2, nullKingCiv=0, diff=0`；
  - `TEST_VEGETATION_SPREAD`（淘汰前核验）: `tested=2000, rngDiff=0, diff=0`（修正 `Randy.rand` 状态快照后）；
  - `TEST_MAP_LAYERS_FAST`: `Flash(20,d=0) FlashRect(144,d=0) Lava(15,d=0) Burned(15,d=0) Fire(15,d=0) diff=0`（GPU `GetPixels32()` 回读比特级一致）。
- **`1536×1536` 超大地图**：`TEST_SMOOTH_MOVEMENT (824, diff=0)`、`TEST_META_DIRTY_UNITS (10, diff=0)`、`TEST_VEGETATION_SPREAD (2000, rngDiff=0, diff=0)`、`TEST_MAP_LAYERS_FAST (diff=0)`。

### 13.3 单路隔离 A/B/A 实证与诚实淘汰

| 候选子路径 | 6 号大人口存档（2 轮） | `1536×1536` 超大地图 | 14 号小人口（1 轮） | 判定 |
| :--- | :--- | :--- | :--- | :---: |
| `smooth_movement_fast` | `u10` **`-22.1% / -26.2%`**（`-0.238 / -0.314 ms/f`） | `u10 -59.1% / +8.1%`（仅 ~300 移动单位） | `frame 0.0%` | **留存** |
| `map_layers_fast` | `mapL` **`-62.3% / -61.0%`**、`layers -7.7% / -3.7%` | `layers` **`-24.6% / -18.5%`**（`frame -2.3% / -1.5%`） | `frame 0.0%`, `layers -7.5%` | **留存** |
| `meta_dirty_units_fast`（单线程初版） | `units` **`+56.5% / +21.4%`**（负优化） | `units +7.8%` | `frame 0.0%` | 升级并行 |
| `meta_dirty_units_fast`（并行版） | `units` **`-44.5% / -34.2%`**（`R2: 0.788→0.520→0.791 ms/f`） | `units -64.3%`, `frame -2.3%` | `frame +0.3%`（`par=0` 回退） | **留存** |
| `vegetation_spread_fast` | 恒定 `DegradedByConflict`（`DO` 永久 `Transpiler`） | 恒定 `DegradedByConflict` | — | **诚实淘汰** |

### 13.4 全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）

| 组别 | 场景与 Mod 组合 | 状态（Active / Degraded / Tripped） | 整帧 A1 / B / A2 (ms) | 整帧 Delta（均值） | v0.7.0 新增 3 子项表现 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **M1** | 全默认 22 模块（`DO Perf=OFF`，6 号存档 `7,339–7,647`，3 轮，`120FPS` 共存） | `22 / 1 / 0` | R1: `27.13 / 23.14 / 32.20`<br>R2: `31.86 / 23.84 / 32.35`<br>R3: `32.71 / 25.25 / 35.57` | **`-22.0% / -25.7% / -26.0%`**<br>（均 **`-24.6%` / `-7.90 ms`**，P95 `-10.79 ms`） | `u10`: **`-27.6% / -15.2% / -19.7%`**<br>`units`: **`-36.5% / -47.0% / -46.0%`**<br>`mapL`: **`-62.3% / -61.8% / -61.3%`** |
| **M2** | 全默认 22 模块（`DO Perf=OFF`，14 号小人口，1 轮） | `22 / 1 / 0` | — | **`-0.5%`**（`-0.04 ms`，`120.0 FPS` 稳定） | 零负优化（`par=0` 自动回退） |
| **M3** | 全默认 22 模块（`1536×1536` `tides_endless`，2,000 单位 / `94k–114k` 建筑，2 轮） | `22 / 1 / 0` | R1: `18.60 / 13.46 / 19.20`<br>R2: `18.90 / 13.41 / 18.96` | **`-28.8% / -29.2%`**<br>（均 **`-29.0%` / `-5.49 ms`**，P95 `-9.60 ms`） | `layers`: **`-30.1% / -28.8%`**（`-0.441 / -0.411 ms/f`）<br>`bComp`: **`-95.8% / -95.4%`**<br>`u5`: **`-35.9% / -39.0%`**<br>`stat`: **`-66.1% / -72.8%`** |
| **M4** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（6 号存档 `7,353–7,664`，2 轮） | **`15 / 8 / 0`**\* | R1: `26.38 / 21.10 / 25.94`<br>R2: `25.16 / 21.18 / 27.66` | **`-19.4% / -19.8%`**<br>（均 **`-19.6%` / `-5.15 ms`**） | `u10`: **`-22.9% / -24.9%`**<br>`units`: **`-44.5% / -50.3%`**<br>`mapL`: **`-58.0% / -57.9%`**<br>`layers`: **`-9.0% / -15.3%`** |
| **M5** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（14 号小人口 `15–37`，1 轮） | `15 / 8 / 0` | `8.35 / 8.35 / 8.35` | **`0.0%`**（`120.0 FPS` 稳定） | 零负优化 |

> \* 注：v0.6.0 与 v0.7.0 新增的全部 6 个模块与 `DiplomacyOverhaul.Perf` **零重叠**，三方同开活跃模块从 v0.5.1 的 `9/8/0` → v0.6.0 的 `12/8/0` → v0.7.0 的 **`15/8/0`**，整帧收益从 `-10.2%` → `-11.9%` → **`-19.6%`（`-5.15 ms`）**。

### 13.5 新子路径合成冲突探针（3/3 精准单子路径隔离通过）

- `Actor.checkFlip` (Postfix) → 仅 `smooth_movement_fast: DegradedByConflict (patches=0, trips=0)`，其余 21 默认模块 `Active`；
- `SubspeciesManager.cacheCounters` (Postfix) → 仅 `meta_dirty_units_fast: DegradedByConflict (patches=0, trips=0)`，其余 21 默认模块 `Active`；
- `PixelFlashEffects.flashPixel` (Postfix) → 仅 `map_layers_fast: DegradedByConflict (patches=0, trips=0)`，其余 21 默认模块 `Active`。

---

## 14. v0.8.0 P0 四大核心热点无损深挖、实证取舍与全矩阵实机验收

> 核验日期：`2027-01-02`；环境：WorldBox `0.51.2` + NeoModLoader `1.2.0.1` + Unity `2022.3.60f1`（全程保留 `SmoothWorldBox`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 共 4 个有效 Mod 完整共存，正常图形模式、只读 + SaveGuard）。

### 14.1 Phase 0 双阶段零失真白箱根因剖析（Phase A 零插桩原生 `Bench` → Phase B 粗粒度只读统计）

> Phase A/B 一致性核验：6 号图 `DO Perf=OFF` 整帧 Delta `-21.4%` vs `-19.3%`、`minimap` `0.418` vs `0.467 ms/f`、`world_beh` `0.306` vs `0.324 ms/f`；`DO Perf=ON` 整帧 `-5.5%` vs `-4.1%`；`1536×1536` `minimap` `1.578` vs `1.457 ms/f`、`world_beh` `0.778` vs `0.645 ms/f`，无明显失真，全组 `trips=0`、零误降级。

1. **`redraw_mini_map` / `WorldLayer` / `WorldLayerEdges`**：
   - `1536×1536`：`mipmapCount=(1,1)`，`redrawMiniMap=1.448 ms/f`（485 次，`tiles_dirty` 中 `1-16` 占 **94.4%**、`<=64` 占 **97.1%**），`WorldLayer pixelDiff` `zero=10.7%, <=64=97.9%, avgChanged=46.2, avgBboxArea=2.87%`；**纯 GPU 全量上传占 `0.819 ms/f`**（`WorldLayer.updatePixels=0.489 ms/f` + `Edges.updatePixels=0.330 ms/f`）。
   - 6 号图：`mipmapCount=(1,1)`，`WorldLayer pixelDiff <=64` 占 **99.0%–99.3%**（均 `13.4–13.6` 像素）；`DO Perf=OFF` 下 `redrawMiniMap=0.463 ms/f`，`DO Perf=ON` 下 `0.160 ms/f`。
   - **方案**：新增独立零冲突模块 **`minimap_dirty_upload`**（不将 `WorldLayerEdges.redraw` 列入伴随扫描，与 `DiplomacyOverhaul.Perf` 零冲突），并升级既有 **`map_edges_redraw`**（3×N 增量脏格直算 + 零变动跳过 / 稀疏 `<=64` / 子矩形 `<=25%` `SetPixels32 + Apply(false)` 局部 GPU 上传）。

2. **`meta_dirty_buildings`（增量脏城市局部重建 + Wild 大块并行）**：
   - 6 号图 `DO Perf=OFF`：`CityManager.beginChecksBuildings=0.407 ms/f`（脏触发 `41.7%`）、`WildKingdomsManager.beginChecksBuildings=0.368 ms/f`（脏触发 `18.1%`, `avgPerDirty=1.018 ms`）、`KingdomManager=0.015 ms/f`；**每次触发平均仅 `2.81 / 32.0` 个脏城市**（`eq1=27.7%, <=2=54.2%, >50%=0.7%`，区块/建筑占比仅 **`11.1% / 11.5%`**）。
   - 6 号图 `DO Perf=ON`：`CityManager=0.527 ms/f`、`WildKingdomsManager=0.095 ms/f`（DO 软开关跳过）。
   - **隐式依赖排查**：定向反编译 `BookManager.cs` 查明写书仅调 `building.addBook(book); city.setStatusDirty();` 而未调 `setDirtyBuildings`，但 `City.listBuilding` 会把书 ID 缓存进 `_cached_book_ids`，故升级版显式补齐 `Building.addBook`、`TileZone.setCity`、`City.setKingdom`、`Building.setState/setAnimationState/kill` 及全量建/删/读档钩子。
   - **方案**：升级 **`meta_dirty_buildings`** 为严格等价增量脏城市局部重建（`dirty < cityCount/2` 走增量，1–3 城直走主线程），`WildKingdomsManager` 改为按 `workers<=8` 连续等长切片 + 目标列表容量预扩容。

3. **`BatchActors` 7 个高频 `c_main` Post-jobs（诚实淘汰）**：
   - 静态扫描确认 **`Actor.u1_checkInside` 被 `TidesAndCities/Source/Frontier.cs` 补丁**、**`BatchActors.b4_checkTaskVerifier` 被 `DiplomacyOverhaul/Code/Core/Isolation.cs` 挂永久 Prefix**，直接排除。
   - 其余 5 项零冲突方法实测空转率极高：`u4_deadCheck`（`99.90%–99.93%`）、`u6_checkFrozen`（`91.79%–91.92%`）、`u8_checkUpdateTimers`（`87.63%–87.92%`）、`b1_checkUnderForce`（`100.00%`）、`b5_checkPathMovement`（`99.47%–99.52%`, `skip=94.7%`）。
   - **淘汰铁证**：虽通过 `diff=0`，但在 6 号大人口两轮单路隔离压测中合计 `postJobs5` 出现 **`+19.6% / +20.7%`（`+0.101 / +0.135 ms/f`）负优化**（每帧 150 次 Harmony Prefix + `IsRunnable` 锁开销超过了 Mono JIT 已内联的极短原版循环收益），彻底删除代码与配置。

4. **`world_beh`（诚实淘汰）**：
   - Phase A 原生排行：`1536×1536` 上 **`tiles_unfreeze` `0.436 ms/f`** + **`biomes` `0.264 ms/f`** + **`erosion` `0.057 ms/f`** 占总耗时 `0.749–0.796 ms/f` 的 **95%+**；6 号图上集中在 `lava`（`0.116–0.148 ms/f`）+ `tiles_unfreeze`（`0.092–0.118 ms/f`）+ `biomes`（`0.075–0.093 ms/f`）。
   - 定向反编译查明三者共同根因：**共用 236 万元素（19 MB）数组 `WorldBehaviourTilesRunner._tiles_to_check` 逐格执行随机 `ShuffleOne` cache-miss 交换**；此外初版将 `MapBox.clearWorld` 列入 Target 被 NeoModLoader（`wbom.nml` Prefix）触发降级。
   - **淘汰铁证**：移除 `MapBox.clearWorld` 改用 O(1) `tiles_list` 引用对比重置冰冻计数并通过 `rngDiff=0, diff=0` 后，真实激活态（`Active, patches=7, trips=0`）单路隔离三场景全部负优化（**`1536×1536`：`+12.4% / +23.0%`**、`unfreezeZeroSkip=0`；**6 号图：`+20.4% / +23.0%`**；**14 号图：`+9.8%`**），彻底删除代码与配置。

### 14.2 冻结快照严格等价探针（全部 `diff=0`、`rngDiff=0`）

- **6 号大人口存档（`512×512`, `7,913` 单位, `32` 城市, `24,220` 建筑）**：
  - `TEST_MINIMAP_DIRTY_UPLOAD`: `mip=(1,1) sparse=(0,0) rect144=(0,0) zero=(0,0) edgesPar=0 diff=0`（GPU `GetPixels32()` 回读）；
  - `TEST_META_DIRTY_BUILDINGS_INC`: `cities=32 testedInc=3 cityDiff=0 wildDiff=0 diff=0`；
  - `TEST_ACTOR_POST_JOBS_FAST`（淘汰前核验）: `batches=6 tested=1526 u4=0 u6=0 u8=0 b1=0 b5=0 diff=0`；
  - `TEST_WORLD_BEH_FAST`（淘汰前核验）: `unfreezeZero=0 unfreezeSynth(10)=0 biomes=0 lava=0 rngDiff=0 diff=0`。
- **`1536×1536` 超大地图（`2,000` 单位, `93,162` 建筑，`world_beh_fast` 激活态）**：
  - `TEST_MINIMAP_DIRTY_UPLOAD`: `diff=0`；`TEST_META_DIRTY_BUILDINGS_INC`: `diff=0`；`TEST_WORLD_BEH_FAST`: `unfreezeZero=0 unfreezeSynth(10)=0 biomes=0 lava=0 rngD=(0,0,0,0) rngDiff=0 diff=0`（初轮探针未还原邻居状态致伪 `rngDiff=2`，修正快照还原后清零）。

### 14.3 单路隔离 A/B/A 实证与诚实淘汰

| 候选子路径 | 6 号大人口存档（2 轮） | `1536×1536` 超大地图（2 轮） | 14 号小人口（1 轮） | 判定 |
| :--- | :--- | :--- | :--- | :---: |
| `minimap_dirty_upload` | `OFF`: `minimap -15.2% / +1.0%`；`ON`: **`-27.3%`** | **`minimap -19.9% / -36.3%`**（整帧 `-3.7% / -4.4%`） | `frame -0.1%` | **留存** |
| `minimap_dirty_upload + map_edges_redraw` | （见 M1 叠加 `-94.4% / -94.4% / -93.8%`） | **`minimap -76.0% / -78.0%`**（`-1.480 / -1.314 ms/f`，整帧 `-8.5% / -7.4%`，**`full=0`**） | — | **留存** |
| `meta_dirty_buildings`（增量升级版） | **`obj -78.0% / -67.5%`**（`MetaChain -26.2% / -34.9%`, `cityInc=519`） | `obj -9.0% / -34.8%`（`wildPar last=1.759ms`） | `frame -0.1%` | **留存** |
| `actor_post_jobs_fast` | `postJobs5` **`+19.6% / +20.7%`**（负优化） | `postJobs5 -21.6%`（绝对值仅 `-0.034ms`） | `frame -0.3%` | **诚实淘汰** |
| `world_beh_fast`（去冲突真实激活态） | `worldBeh` **`+20.4% / +23.0%`**（负优化） | `worldBeh` **`+12.4% / +23.0%`**（负优化） | `worldBeh +9.8%` | **诚实淘汰** |

### 14.4 全矩阵实机验收（正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）

| 组别 | 场景与 Mod 组合 | 状态（Active / Degraded / Tripped） | 整帧 A1 / B / A2 (ms) | 整帧 Delta（均值） | v0.8.0 新增/升级子项表现 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **M1** | 全默认 23 模块（`DO Perf=OFF`，6 号存档 `7,357–7,652`，3 轮，`120FPS` 共存） | `23 / 1 / 0` | R1: `26.04 / 23.07 / 29.48`<br>R2: `35.13 / 24.41 / 37.54`<br>R3: `34.34 / 24.40 / 34.98` | **`-16.9% / -32.8% / -29.6%`**<br>（均 **`-26.4%` / `-8.96 ms`**，P95 `-12.40 ms`） | `minimap`: **`-94.4% / -94.4% / -93.8%`**<br>`obj`: **`-77.5% / -72.2% / -61.1%`**（`cityInc=879, cities=2129`）<br>`MetaChain`: **`-53.2% / -63.7% / -56.7%`** |
| **M2** | 全默认 23 模块（`DO Perf=OFF`，14 号小人口，1 轮） | `23 / 1 / 0` | — | **`-0.3%`**（`-0.03 ms`，`120.0 FPS` 稳定） | `minimap -77.1%`，零负优化 |
| **M3** | 全默认 23 模块（`1536×1536` `tides_endless`，2,000 单位 / `74k–89k` 建筑，`DO Perf=OFF`，2 轮） | `23 / 1 / 0` | R1: `20.55 / 11.47 / 22.05`<br>R2: `21.40 / 11.81 / 21.66` | **`-46.2% / -45.1%`**<br>（均 **`-45.7%` / `-9.77 ms`**，P95 `-13.95 ms`） | `minimap`: **`-75.0% / -75.3%`**（`full=0`）<br>`bComp`: **`-97.8% / -98.0%`**<br>`layers`: **`-32.7% / -26.2%`**<br>`obj`: **`-13.7% / -34.1%`** |
| **M4** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（6 号存档 `7,382–7,686`，2 轮） | `18 / 6 / 0`\* | R1: `26.95 / 21.83 / 25.68`<br>R2: `24.86 / 19.90 / 26.17` | **`-17.0% / -22.0%`**<br>（均 **`-19.5%` / `-5.05 ms`**，P95 `-9.76 ms`） | `minimap_dirty_upload: Active (patches=1)`<br>`minimap`: **`-40.1% / -41.0%`** |
| **M5** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（14 号小人口 `13–31`，1 轮） | `16 / 8 / 0` | `8.36 / 8.37 / 8.36` | **`+0.1%`**（`120.0 FPS` 稳定） | `minimap_dirty_upload: Active`，零负优化 |

> \* 注（如实记录观察边界）：**M4** 末态快照中 `qs_favorite_items` 与 `fav_switcher_scan` 处于 `Active`（与 v0.5.1 B1 现象一致，其余 5 个重叠旧模块精准降级）；在 **M5** 中 7 个重叠旧模块全部精准保持 `DegradedByConflict (patches=0)`，新模块 `minimap_dirty_upload` 在 M4/M5 均稳定 `Active (patches=1, trips=0)`。

### 14.5 新子路径合成冲突探针

- `MapBox.updateDirtyTile` (Postfix) → 注入前 `Active=23, Degraded=1, Tripped=0`；注入后 2.5s `RuntimeCheck` 精准变为 `Active=22, Degraded=2, Tripped=0`（**仅 `minimap_dirty_upload: DegradedByConflict (patches=0, trips=0)`**，其余 22 个默认模块保持 `Active`）。

---

## 15. v0.9.0 底层零锁重构、GPU 零拷贝局部写、SimZones 三联动与诚实淘汰实证

> 测试日期：`2027-01-02`｜环境：WorldBox `0.51.2` + NeoModLoader `1.2.0.1` + `TidesAndCities 0.38.0` + `DiplomacyOverhaul v0.18.0` + `120FPS`（正常图形模式、只读 + SaveGuard）｜范围：全项目 **23** 个默认模块 / **45** 项 1:1 配置（**零新增冲突面**）

### 15.1 Phase 0 零失真白箱剖析实证（双图粗粒度统计）

1. **`map_layers_draw` 精确拆账**：
   - 6 号大人口存档（`7,476` 单位, `23,716` 建筑, `32` 城市）：`UnitLayer` **`0.6398 ms/f`**（`avgChangedPx=2458.6`, `512×512 RGBA32 mip=1 readable=True`）；`ZoneRedraw` 仅 `0.0002 ms/f`。
   - `1536×1536` 超大图（`2,016` 单位, `91,844` 建筑, `0` 城市）：`UnitLayer` **`0.6742 ms/f`**（`avgChangedPx=527.8` / `2,359,296` 像素放大 **4,470 倍**，`1536×1536 RGBA32 mip=1 readable=True`）；`ZoneRedraw` 仅 `0.0002 ms/f`。
2. **`Batch<T>.prepare()` 冗余同步**：
   - 6 号图：`Actors` `0.7544 ms/f`（`dirtyListSyncs=50,584`）、`Buildings` `0.3772 ms/f`（`dirtyListSyncs=29,174`）。
   - `1536×1536`：`Actors` `0.1761 ms/f`（`dirtyListSyncs=25,427`）、`Buildings` `1.0799 ms/f`（`dirtyListSyncs=12,797`）。
3. **`City.update` 细分（6 号图总 `1.2168 ms/f`）**：`updateCityStatus` `0.5336 ms/f`、`CityBehBuild` `0.3166 ms/f`、`CityBehCheckCitizenTasks` `0.0521 ms/f`（`estWasteLoops=78,062 / 169,128`）、`updateCitizens` `0.0194 ms/f`。
4. **`MetaDirtyBuildings` 健康度**：6 号图 `incRuns=153, incCities=300, fullFallbacks=2`（98.7% 命中增量）。

### 15.2 留存 5 大底层零膨胀升级与 2 项诚实淘汰

**留存 5 大升级（复用既有 23 个默认模块 / 45 项配置，零新增 Harmony 冲突面）**：
1. **底座无锁化 + `u10` 反射消除**：`FeatureCircuitBreaker` 新增槽位表 `FastRunnable[]` 与 `IsRunnableFast`/`IsDegradedOrTrippedFast`（批量替换 17 个高频 Pilot 的锁+字典查询）；`SmoothMovementFastPilot` 按 `ActorAsset` 缓存翻转模式 + 单元素热缓存彻底消除 `cf.Method` 反射，并用 `sqDist < sqDelta * 0.999f` 省去多余 `Math.Sqrt` 及内联 `checkCalibrateTargetPosition` 前置早退。
2. **GPU `GetRawTextureData<Color32>()` 零拷贝局部写**：`MapUnitLayerPilot` 改为代际时间戳 + 零拷贝直接写 `NativeArray<Color32>` + `tex.Apply(false)` 并解除 `<1024` 单位大图回退盲区；`MapLayersFastPilot` 大散点分支同步复用零拷贝局部写。
3. **`MetaUnitsAndHousesParallel` 分桶全并行与死引用预筛**：`checkEventHouses` 升级为 8 哈希桶无锁全并行 `residents.Clear() + 按原序 Add()`；新增去装箱并行预筛 `checkEventUnitsDestroy` 与 `checkEventBuildingsDestroy`（`lover` 双向清零保留主线程有序提交）。
4. **`SimZones` 三联动升级**：`SimZonesClearPilot` 维护 `ChunkObjectContainer` 同步态世代标记（严格先判 `chunk.buildings_dirty`、统一使用 `chunk.id` 并清理 `_temp_tiles`/`_new_hashes`），O(1) 跳过纯建筑 chunk 与已同步 chunk 的 `kingdoms`/`_hash_kingdoms` 重建；`SimZonesUnitsPilot` 配合热缓存 + 单次 `_dict_units.TryGetValue`；`SimZonesIslandsPilot` 升级为每 worker 按岛分桶 + 主线程 `AddRange`。
5. **`AdaptiveParallelScheduler` 瘦身**：接管 `Batch<T>.prepare()` 跳过冗余 `checkSimpleListDirty()`（保留 `checkAddRemove()` 兼容 `DiplomacyOverhaul/Perf/SimZones.cs`）；`RunManaged` 实证保留 `Parallel.ForEach(activeBatches, ...)` 以维持 358 批不均匀建筑负载的动态平衡。

**诚实淘汰 2 项候选（代码与配置已彻底清除）**：
- **`cities_fast`**：`TidesAndCities/Source/ProductionRuntime.cs:35` 对 `City.updateCityStatus` 挂有永久 `Transpiler`（Owner: `tides.cities.housing`），实机环境恒定触发 `DegradedByConflict (patches=0, trips=0)`；剩余零冲突的 `CityBehCheckCitizenTasks` 仅 `0.0521 ms/f` 不足单立模块，故彻底淘汰。
- **`panel_stats_fast`**：`MapStats.recalcCounters` 并行版在 `1536×1536` 上因双 `Parallel.For` 屏障与 L3 争抢导致负优化（`0.553/0.448 → 0.670 ms`）；单线程版在 6 号图（`0.494/0.464 → 0.461 ms`，`-0.018 ms`）与 `1536×1536`（`0.481/0.534 → 0.465 ms`，`-0.042 ms`）均收益微弱，根因为 24k–115k 离散 `Building` 堆对象的随机 LLC Cache Miss 而非 `hasTrait` 字符串字典，故彻底淘汰。

### 15.3 冻结快照等价与 GPU `GetPixels32()` 回读探针（`diff=0, rngDiff=0, pixelDiff=0, totalTrips=0`）

| 探针项 | 6 号大人口存档 | `1536×1536` 超大地图 |
| :--- | :--- | :--- |
| `SmoothMovementFastPilot (u10)` | `checked=1460, diff=0, rngDiff=0` | `checked=412, diff=0, rngDiff=0` |
| `MapUnitLayerPilot` GPU 回读 | `len=262144, pixelDiff=0, rawUploads=131, fullUploads=2` | `len=2359296, pixelDiff=0, rawUploads=204, fullUploads=2` |
| `MapLayersFastPilot` GPU 回读 | `layers=4, pixelDiff=0, rawSparse=187, sparse=34, subRect=1, zeroSkips=426, full=0` | `layers=4, pixelDiff=0, rawSparse=59, sparse=251, subRect=1, zeroSkips=625, full=0` |
| `MetaUnitsAndHousesParallel` | `houseDiff=0`（探针初版 `boatDiff=12` 核实为探针误用 `asset.id` 而非 `asset.boat_type`） | `houseDiff=0, boatDiff=0, staleDeadRefs=0` |
| `SimZones` 同步态恒等式 | `fastChunkClears=50,902, diff=0` | `fastChunkClears=99,646, diff=0` |
| `PanelStatsFastPilot` / `CitiesFastPilot`（淘汰前） | `Panel: diff=0, rngDiff=0`；`Cities: cities=8, statusDiff=0, taskDiff=0, rngDiff=0` | `Panel: diff=0, rngDiff=0` |

### 15.4 单路隔离 A/B/A 核心结果

- **`sim_zones` 三联动（6 号图）**：`simZones` **`-54.6% (-1.103 ms/f)`**（`units -64.5%`、`tiles -68.6%`、`chunks -76.6%`、`isl -62.0%`、`fastSynced=44,221`）。
- **`meta_units_and_houses`（6 号图）**：`MetaChain` **`-21.4% (-0.947 ms/f)`**（`prep -50.5%`、`houses -29.7%`）。
- **`map_unit_layer` 零拷贝（`1536×1536`）**：`layers` **`-11.7% (-0.224 ms/f)`**（`rawUp=138, full=2`）。
- **`adaptive_parallel`（静态分片回退前/后对比）**：静态分片在 `1536×1536` 上使 358 批 `buildings` `+16.5%`（`0.439/0.428 → 0.505 ms`），故回退 `RunManaged` 为 `Parallel.ForEach` 并仅留存 `Batch<T>.prepare()` 去 `_simple_list` 冗余同步。
- **`panel_stats_fast`（淘汰依据）**：并行版 `1536` `0.553/0.448 → 0.670 ms`；单线程版 6 号 `-0.018 ms`、`1536` `-0.042 ms`。

### 15.5 全矩阵实机验收（M1–M5，正常图形模式、只读 + SaveGuard，全组 `trips=0`、零 SmoothWorldBox 异常）

| 组别 | 场景与 Mod 组合 | 状态（Active / Degraded / Tripped） | 整帧 A1 / B / A2 (ms) | 整帧 Delta（均值） | v0.9.0 核心子项实测表现 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **M1** | 全默认 23 模块（`DO Perf=OFF`，6 号存档 `7,265–7,616`，3 轮，`120FPS` 共存） | `23 / 1 / 0` | R1: `27.07 / 22.62 / 31.35`<br>R2: `35.14 / 24.44 / 33.99`<br>R3: `33.90 / 23.78 / 35.31` | **`-22.5% / -29.3% / -31.3%`**<br>（均 **`-27.7%` / `-9.17 ms`**，P95 `-12.73 ms`） | `SimZones`: **`-70.5% / -74.7% / -74.8%`**（`chunks -76.8%~-80.3%`, `fastSynced=155,042`）<br>`MetaChain`: **`-58.0% / -60.3% / -61.7%`**（`houses -35.5%~-44.2%`, `prep -57.7%~-64.5%`）<br>`minimap`: **`-94.6% / -94.6% / -94.3%`**；`u10`: **`-18.0%~-27.0%`**；`mapL`: **`-59.2%~-61.0%`** |
| **M2** | 全默认 23 模块（`DO Perf=OFF`，14 号小人口，1 轮） | `23 / 1 / 0` | `8.48 / 8.34 / 8.34` | **`-0.8%`**（`-0.07 ms`，`120.0 FPS` 稳定） | `minimap -71.9%`、`SimZones -16.8%`、`zeroSkip=246/2631`，零负优化 |
| **M3** | 全默认 23 模块（`1536×1536` `tides_endless`，2,000 单位 / `85k–95k` 建筑，`DO Perf=OFF`，2 轮） | `23 / 1 / 0` | R1: `16.92 / 11.45 / 17.51`<br>R2: `16.62 / 11.49 / 16.55` | **`-33.5% / -30.7%`**<br>（均 **`-32.1%` / `-5.43 ms`**，P95 `-11.19 ms`） | `layers`: **`-42.0% / -44.4%`**（`-0.646 / -0.656 ms/f`, `rawUp=557, full=2`）<br>`SimZones`: **`-74.1% / -71.8%`**（`chunks -75.5%/-75.6%`, `fastSynced=289,923`）<br>`minimap`: **`-76.7% / -72.9%`**；`B` 绝对整帧降至 **`11.45–11.49 ms`** |
| **M4** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（6 号存档 `7,316–7,667`，2 轮） | `19 / 6 / 0`\* | R1: `22.38 / 21.24 / 26.15`<br>R2: `26.00 / 22.39 / 31.83` | **`-12.5% / -22.6%`**<br>（均 **`-17.6%` / `-4.78 ms`**，P95 `-9.03 ms`） | `SimZones`: **`-64.3% / -65.4%`**（`chunks -77.9%/-79.6%`, `fastSynced=105,867`）<br>`MetaChain`: **`-38.2% / -40.2%`**（`houses -39.1%/-34.5%`, `prep -59.1%/-57.9%`）<br>`u10`: **`-19.6% / -24.3%`**；`mapL`: **`-58.2% / -57.8%`** |
| **M5** | **三方同开** `SWB + TAC + DO (Perf=ON) + 120FPS`（14 号小人口，1 轮） | `16 / 8 / 0` | `8.39 / 8.35 / 8.34` | **`-0.2%`**（`120.0 FPS` 稳定） | 零负优化，`trips=0` |

> \* 注：与 v0.8.0 M4 一致，M4 末态快照中 5 个重叠旧模块与 `adaptive_fps_unlock` 处于 `DegradedByConflict (patches=0, trips=0)`，M5 中 7 个重叠旧模块与 `adaptive_fps_unlock` 全部精准降级。v0.9.0 的 5 大底层升级零新增冲突面，全场景 `trips=0`。
