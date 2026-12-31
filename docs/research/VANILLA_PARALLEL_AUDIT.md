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
