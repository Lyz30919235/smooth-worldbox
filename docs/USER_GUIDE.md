# SmoothWorldBox 使用说明与全开关参数注释（v0.9.0）

> 适用版本：**WorldBox `0.51.2`**（Steam）+ **NeoModLoader `1.2.0.1`**
> 模组理念：**100% 严格模拟等价（无有损节流）** + **高 Mod 兼容性优先** + **白箱可观测与自动冲突降级**

---

## 1. 快速上手

1. **安装方式**：将打包后的 `SmoothWorldBox/` 文件夹放入 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox/` 并启动游戏。
2. **打开配置面板**：在游戏主界面或模组列表中点击 **NeoModLoader → Mods → SmoothWorldBox → 配置（Config）**。
   - 面板顶部配有 **「打开使用说明（浏览器）」** 按钮，点击即可在系统默认浏览器中打开随 Mod 一同分发的离线网页版说明（`guide.html`，无需联网）。
3. **打开 F10 白箱诊断面板**：在游戏内任意时刻按 **`F10`** 可呼出/关闭实时诊断窗口，包含四个分页：
   - **总览（Overview）**：FPS、P95/P99 帧时间、核心数、各并行模块实时执行次数与最近耗时；
   - **热点 Top-N（Hotspots）**：直接展示原版 `actors` / `game_total` / `sim_zones` / `buildings` / `chunks` 实时热点排名；
   - **试点与冲突（Pilots & Conflicts）**：查看每个子路径的实时状态（`Active` / `DisabledByUser` / `DegradedByConflict` / `TrippedByException`）及 1:1 热开关；
   - **A/B/A 压测（Benchmark）**：一键在本机当前存档上执行 A1（原版）→ B（开启试点）→ A2（恢复原版）只读对照压测（期间自动延后自动存档）。

---

## 2. 全部配置开关与参数注释（1:1 对照 `default_config.json`）

> 所有布尔开关与数值滑块均可直接在 NML 配置面板或 F10 面板中热调节，**无需重启游戏**；冲突检测采用 **三阶段动态复检**（`PostInit` 启动预检 + 首帧后 `PostStartup` 复检 + 运行期每 `1.5s` 与读档后低频复检），发现外部 Mod 补丁冲突即精准热摘除单条子路径，外部冲突解除后可自动热恢复。

### 2.1 分组一：`Diagnostics`（诊断面板）

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_use_chinese_ui` | **F10 面板使用中文界面**<br>`Use Chinese UI (F10 Panel)` | 开关 | `true` | `true / false` | 控制按 `F10` 打开的白箱诊断窗口界面语言（也可在 F10 窗口右上角点击 `EN / 中文` 按钮即时切换）。不影响游戏本体语言。 |

---

### 2.2 分组二：`Pilots`（核心调度、寻路缓存与元对象脏检查并行）

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_enable_adaptive_parallel` | **自适应并行调度**<br>`Adaptive Parallel Scheduler` | 开关 | `true` | `true / false` | 优化原版 `JobManagerBase.updateBaseJobsParallel`：当活跃批次数低于阈值时自动改走主线程串行，规避小地图/低人口下的线程池唤醒反噬（实测小人口存档 `actors` 步耗 `-19% ~ -48%`）；同时将 `MaxDegreeOfParallelism` 同步到原版并行调度器。**推荐常开**。 |
| `swb_min_parallel_batches` | **最小并行批次数**<br>`Min Parallel Batches` | 整数滑块 | `4` | `1 ~ 32` | 活跃批次数（原版每批最多 256 个单位/建筑）达到此值后才调用 `Parallel.ForEach`，低于此值走主线程串行。默认 `4`（约 1,000 实体起并行）；CPU 核数少或偏好低抖动可微调至 `4 ~ 6`。 |
| `swb_max_parallel_threads` | **最大并行线程数（0=自动）**<br>`Max Parallel Threads (0=Auto)` | 整数滑块 | `0` | `0 ~ 32` | 限制 `World.world.parallel_options.MaxDegreeOfParallelism`（同时作用于原版与 SmoothWorldBox 全部并行模块）。`0` 表示跟随原版/Mono 默认（`-1`，由系统线程池自动分配）；若玩游戏同时录屏/直播想留余量，可设为 CPU 物理核数或逻辑核数的 75%。 |
| `swb_enable_chunk_batches` | **原版 ChunkBatches 分批开关**<br>`Vanilla ChunkBatches Option` | 开关 | `false` | `true / false` | 安全开关原版内置但默认关闭的 `DebugOption.ChunkBatches`（大地图实测提升有限且可能随 CPU/地图变化）。**默认关闭**，仅建议在 F10 A/B/A 压测中用于对照实验。 |
| `swb_chunk_batch_size` | **区块批处理大小**<br>`Chunk Batch Size` | 整数滑块 | `128` | `4 ~ 1024` | 仅当 `swb_enable_chunk_batches` 开启时生效，用于设置 `ParallelHelper.DEBUG_BATCH_SIZE`。默认 `128`。 |
| `swb_enable_region_path_cache` | **区域寻路零分配缓存**<br>`RegionPath Zero-Alloc Cache` | 开关 | `true` | `true / false` | 替代原版 `RegionPathFinder` 的字符串拼接缓存键与满 `1000` 条整表清空抖动，改为 64 位整数复合键 + 有界 FIFO 淘汰，降低 GC 分配与寻路尖刺。**推荐常开**。 |
| `swb_region_path_cache_cap` | **区域寻路缓存上限**<br>`RegionPath Cache Capacity` | 整数滑块 | `4096` | `512 ~ 16384` | 每个 `RegionPathFinder` 实例可缓存的最大区域路径条数，超出后按 FIFO 逐条淘汰。超大地图（多岛屿/多文明）可保持 `4096` 或调高至 `8192`；内存吃紧可调低至 `2048`。 |
| `swb_enable_meta_dirty_buildings` | **元对象脏建筑并行重建（v0.8 增量升级）**<br>`Parallel Meta Dirty Buildings` | 开关 | `true` | `true / false` | **v0.8.0 升级为严格等价增量脏城市局部重建**（追踪 `setDirtyBuildings`、`TileZone.setCity`、`City.setKingdom`、`Building.setState/setAnimationState/kill/addBook` 等全部入口，仅重建真正标脏的 1–3 个城市，超过半数或全量标脏自动回退全量并行），并将 `WildKingdomsManager` 优化为连续大块并行与容量预扩容。6 号存档实测 `check_dirty_meta_objects` **`-61.1% ~ -77.5%`**，`1536×1536` 实测 **`-13.7% ~ -34.1%`**。若检测到其他 Mod 修改了城市/建筑归属伴随方法会自动降级。**强烈推荐常开**。 |
| `swb_min_parallel_cities` | **并行城市最小阈值**<br>`Min Parallel Cities` | 整数滑块 | `4` | `2 ~ 32` | 当世界城市数量达到该阈值时才对 `CityManager.updateDirtyBuildings` 启用多线程并行，低于阈值自动走主线程原版路径。默认 `4`。 |
| `swb_enable_meta_units_and_houses` | **元对象单位与住房并行检查**<br>`Parallel Meta Units & Houses` | 开关 | `true` | `true / false` | 并行加速 `MapBox.checkEventHouses`（住房引用扫描，实测 **`-40% ~ -42%`**）与 `ActorManager.prepareForMetaChecks`（元对象单位分桶，实测 **`-54% ~ -55%`**），主线程按原版顺序提交结果。**推荐常开**。 |
| `swb_min_parallel_meta_actors` | **元对象并行最小人口阈值**<br>`Min Parallel Meta Actors` | 整数滑块 | `1024` | `256 ~ 8192` | 世界总人口达到该值后才对住房引用和元对象单位分桶启用并行扫描；小人口存档自动回退原版串行，杜绝负优化。默认 `1024`。 |

---

### 2.3 分组三：`SimZones`（v0.3 空间索引无损加速——四条 1:1 独立子路径）

> 原版 `SimObjectsZones.recalc()` 每 `0.1s` 模拟时间运行一次，在大人口存档中单次可达 `~12–14 ms`（是导致 P95/P99 卡顿毛刺的主因之一）。v0.3 **不修改 0.1s 触发频率，100% 保持严格模拟等价**，将其拆分为 4 条完全独立、可单独开关且单独做冲突降级的子路径，6 号大人口存档三轮实测 `sim_zones` 均摊耗时压降 **`-71.7% ~ -73.0%`**，P95 帧时间降低 **`6.2 ~ 12.7 ms`**。

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_enable_sim_zones_buildings` | **空间索引脏区块建筑重建**<br>`SimZones Dirty-Chunk Buildings` | 开关 | `true` | `true / false` | 替换 `SimObjectsZones.checkBuildings` 的全图建筑遍历（原版每次任意区块变脏都会重扫全图 2 万+建筑），改为仅遍历 `buildings_dirty` 的脏区块内 `zone.buildings_all`（6 号存档平均减少 **~97.6%** 冗余扫描，`checkBuildings` 压降 **`-85% ~ -96%`**；小图同样有 **`-74%`** 收益）。遇第三方 Mod 补丁仅精准降级本子路径。**强烈推荐常开**。 |
| `swb_min_parallel_dirty_chunks` | **脏区块并行最小阈值**<br>`Min Parallel Dirty Chunks` | 整数滑块 | `32` | `4 ~ 256` | 单次重建中实际脏区块数量达到该阈值（如全图重建/大灾变）时启用多线程并行；低于此值走零线程开销的主线程脏区块快路径。默认 `32`。 |
| `swb_enable_sim_zones_units` | **空间索引单位分区并行重建**<br>`SimZones Partitioned Parallel Units` | 开关 | `true` | `true / false` | 并行加速 `SimObjectsZones.checkUnits`（`sim_zones` 最大头）：按 `chunk.id` 模分区把全图单位无锁并行写入各自的 `WorldTile._units` 与 `ChunkObjectContainer`，保持与原版完全一致的元素顺序，并在主线程提交占领（`updateConquest`）与危险区（`isEnemy`）更新。6 号存档实测 `checkUnits` 压降 **`-71% ~ -76%`**。**推荐常开**。 |
| `swb_min_parallel_sim_units` | **空间索引并行最小人口阈值**<br>`Min Parallel SimZones Units` | 整数滑块 | `1024` | `256 ~ 8192` | 世界人口达到此阈值后，才对 `sim_zones_units` 与 `sim_zones_islands` 启用并行；小人口存档（如 `<500`）自动回退原版串行，防止线程池开销反噬。默认 `1024`。 |
| `swb_enable_sim_zones_clear` | **空间索引格子/区块并行清理**<br>`SimZones Parallel Tile & Chunk Clear` | 开关 | `true` | `true / false` | 并行清理 `SimObjectsZones.clearTileUnits` 与 `SimObjectsZones.clearChunkObjects` 中的独立格子/区块容器，隐藏大规模随机内存访问延迟。6 号存档实测 `clear_tiles` 压降 **`-71% ~ -76%`**、`clear_chunks` 稳态压降 **`-55% ~ -74%`**。**推荐常开**。 |
| `swb_min_parallel_clear_tiles` | **并行清理最小格子阈值**<br>`Min Parallel Clear Tiles` | 整数滑块 | `1024` | `256 ~ 8192` | 待清理格子数达到该值后才对 `clear_tiles` / `clear_chunks` 启用并行。默认 `1024`。 |
| `swb_enable_sim_zones_islands` | **空间索引岛屿单位并行重算**<br>`SimZones Parallel Island Actors` | 开关 | `true` | `true / false` | 并行预解析 `IslandsCalculator.recalcActors` 中的 `actor → current_tile → region → island` 三级指针跳转，随后在主线程严格按原版顺序写入 `TileIsland.actors`。6 号存档实测压降 **`-42% ~ -54%`**。共享 `swb_min_parallel_sim_units` 人口阈值保护。**推荐常开**。 |

---

### 2.4 分组四：`RenderingPrep`（v0.4–v0.8 渲染准备层无损加速——六条零玩法冲突独立子路径）

> v0.4 在**完全不碰玩法 AI 与单位行为**的前提下，切入小地图与量子精灵的纯渲染准备层。4 条子路径均坚持 **100% 比特级像素/元素等价**，所有 Unity 纹理上传与精灵绘制严格保留在主线程；6 号大人口存档（`7,115–7,645` 人口，`x5` 倍速）三轮叠加实测 `redraw_mini_map` **`-60.9% ~ -68.5%`**、`map_layers_draw` **`-6.0% ~ -15.4%`**、`quantum_sprites` **`-25.3% ~ -28.8%`**，带动整帧三轮均值压降 **`-17.8%`（`-6.20 ms`）**、P95 尖刺下降 **`11.5 ms`**。

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_enable_map_edges_redraw` | **小地图边缘重绘加速（v0.8 局部上传升级）**<br>`Minimap Edges Redraw Acceleration` | 开关 | `true` | `true / false` | 优化 `WorldLayerEdges.redraw`：当无脏区块时直接跳过空上传；**v0.8.0 新增 3×N 增量脏格直算路径**（脏区块与 `tiles_dirty` 严格一致且 `<=256` 格时免扫整块）以及**零变动跳过 / 稀疏单像素 / 子矩形 `SetPixels32 + Apply(false)` 局部 GPU 上传**；大范围脏区块仍保留多核并行重绘。与 `swb_enable_minimap_dirty_upload` 叠加时，6 号存档 `redraw_mini_map` **`-93.8% ~ -94.4%`**，`1536×1536` **`-75.0% ~ -75.3%`**（零次全量上传）。**强烈推荐常开**。 |
| `swb_min_parallel_edge_chunks` | **边缘并行最小区块阈值**<br>`Min Parallel Edge Chunks` | 整数滑块 | `16` | `4 ~ 256` | 展开 8 邻域后的待重绘区块数达到此值时启用并行重绘，低于阈值走主线程串行。默认 `16`。 |
| `swb_enable_map_unit_layer` | **小地图单位层像素并行计算**<br>`Minimap Unit Layer Parallel` | 开关 | `true` | `true / false` | 并行预计算 `UnitLayer.UpdateDirty` 中每位单位的小地图像素颜色（并在主线程预热 `MetaObject._cached_color` 杜绝懒初始化竞态），最后在主线程严格按原版顺序写入 `prevTiles` 与 `pixels[]` 并上传纹理。6 号存档实测 `map_layers_draw` 压降 **`-6.0% ~ -15.4%`**。**推荐常开**。 |
| `swb_min_parallel_unit_layer_actors` | **单位层并行最小人口阈值**<br>`Min Parallel UnitLayer Actors` | 整数滑块 | `1024` | `256 ~ 8192` | 世界总人口达到该值后才对小地图单位层像素计算启用并行，小人口存档自动回退原版串行。默认 `1024`。 |
| `swb_enable_qs_family_icons` | **家族物种图标并行预筛**<br>`QuantumSprite Family Icons Parallel Filter` | 开关 | `true` | `true / false` | 并行过滤 `QuantumSpriteLibrary.drawFamilySpeciesIcons` 中的可见家族；`Family.getActorAsset()`、`getSpriteIcon()` 与 `drawQuantumSprite()` 严格保留在主线程按原版顺序执行。6 号存档三轮叠加实测 `family_species_icons` 压降 **`-22.5% ~ -25.4%`**。**推荐常开**。 |
| `swb_min_parallel_families` | **家族图标并行最小数量**<br>`Min Parallel Families` | 整数滑块 | `256` | `64 ~ 4096` | 世界家族总数达到该值后才并行预筛可见家族，小地图自动回退原版串行。默认 `256`。 |
| `swb_enable_qs_favorite_items` | **收藏物品图标并行预筛**<br>`QuantumSprite Favorite Items Parallel Filter` | 开关 | `true` | `true / false` | 并行只读扫描 `ItemManager.list` 并筛选可见收藏物品（不 Hook `Item.switchFavorite`，兼容任意直接改 `data.favorite` 的 Mod），主线程仅绘制极少数命中物品。6 号存档实测 `favorites_items` 压降 **`-50.2% ~ -57.2%`**。**强烈推荐常开**。 |
| `swb_min_parallel_favorite_items` | **收藏物品并行最小数量**<br>`Min Parallel Favorite Items` | 整数滑块 | `512` | `128 ~ 8192` | 世界物品总数达到该值后才并行预筛收藏物品，小地图自动回退原版串行。默认 `512`。 |
| `swb_enable_minimap_dirty_upload` | **小地图主层脏像素局部上传**<br>`Minimap Dirty Pixel Upload` | 开关 | `true` | `true / false` | 针对无 mipmap 的 `WorldLayer`（`MapBox.redrawMiniMap`）：跳过零像素变动上传，改用稀疏单像素（`<=64`）或子矩形（外接矩形 `<=25%`）`SetPixels32 + Apply(false)` 比特级等价更新（不将 `WorldLayerEdges.redraw` 列入伴随扫描，与 `DiplomacyOverhaul.Perf` **零冲突**）。`1536×1536` 单开 `redraw_mini_map` **`-19.9% ~ -36.3%`**，与 `map_edges_redraw` 叠加 **`-75.0% ~ -75.3%`**；6 号图 `DO Perf=ON` 共存实测 **`-40.1% ~ -41.0%`**。**强烈推荐常开**。 |
| `swb_enable_map_layers_fast` | **辅助地图图层脏像素局部上传**<br>`Aux MapLayers Dirty Texture Upload` | 开关 | `true` | `true / false` | 针对无 mipmap 的 `PixelFlashEffects`、`LavaLayer`、`BurnedTilesLayer` 与 `FireLayer`：跳过零像素变动上传，改用稀疏单像素或子矩形 `SetPixels32 + Apply(false)` 比特级等价更新（不 Hook `MapLayer.updatePixels`，与 v0.4 模块零自冲突）。`1536×1536` 超大地图实测 `map_layers_draw` **`-26.2% ~ -32.7%`**，6 号常规存档 `map_layers` **`-58.5% ~ -60.0%`**。**强烈推荐常开**。 |

---

### 2.5 分组五：`WorldTick`（v0.5–v0.7 世界循环无损加速——九条核心留存独立子路径）

> v0.5 基于 v0.4 全量白箱画像切入 4 条低冲突主循环与空间索敌缓存子路径；v0.6 落地 `actor_tile_action_fast`、`status_update_fast`、`buildings_components_fast` 三条严格等价子路径；**v0.7** 新增 `smooth_movement_fast`（零线程内联纯插值）与 `meta_dirty_units_fast`（按管理器互不重叠 `Parallel.For` + `ReferenceEquals` 快筛 + 融合 `Subspecies.cacheCounters`），全部通过 **`diff=0`** 冻结快照探针与合成冲突探针。在 6 号大人口存档（`7,339–7,647` 人口，`x5` 倍速，`120FPS` 共存环境）全默认 **22** 模块 3 轮叠加实测中，整帧均值压降 **`-24.6%`（`-7.90 ms`）**，P95 尖刺平均下降 **`10.79 ms`**；在 `1536×1536` 超大地图（`~94k–114k` 建筑）两轮叠加实测中，整帧均值压降 **`-29.0%`（`-5.49 ms`，P95 `-9.60 ms`）**。

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_enable_actors_fill_visible` | **可见单位列表并行构建**<br>`Parallel Visible Actors List Build` | 开关 | `true` | `true / false` | 两阶段无锁并行加速 `ActorManager.fillVisibleObjects`（8 类可见单位列表），主线程前缀和后按原版顺序并行分片写回。6 号存档 3 轮叠加实测 **`-31.5% ~ -36.1%`**（均值 `-0.201 ms/f`）。**推荐常开**。 |
| `swb_min_parallel_visible_actors` | **可见列表并行最小人口阈值**<br>`Min Parallel Visible Actors` | 整数滑块 | `1024` | `256 ~ 8192` | 世界总人口达到该值后才并行构建可见单位列表，小人口自动回退原版串行。默认 `1024`。 |
| `swb_enable_fav_switcher_scan` | **收藏按钮图标并行早停扫描**<br>`Parallel Favorite Switcher Scan` | 开关 | `true` | `true / false` | 加速 `check_anything_changed` 中 `FavoriteItemSpriteSwitcher.hasAny()` 与 `FavoriteUnitSpriteSwitcher.hasAny()` 的全表扫描（0 收藏物品时原版每帧全扫 8,500+ 物品），不 Hook `switchFavorite`，兼容任意直接修改 `data.favorite` 的 Mod。6 号存档 3 轮叠加实测 `check_anything_changed` **`-41.2% ~ -48.4%`**（均值 `-0.214 ms/f`）。**推荐常开**。 |
| `swb_min_parallel_fav_scan` | **收藏扫描并行最小数量**<br>`Min Parallel Favorite Scan Count` | 整数滑块 | `1024` | `256 ~ 8192` | 物品或单位总数达到该值后才启用多线程早停扫描（单位先串行探测前 256 项，命中即返回）。默认 `1024`。 |
| `swb_enable_meta_history` | **年度元对象历史单遍并行采集**<br>`Single-Pass Parallel Meta History` | 开关 | `true` | `true / false` | 重构每年 12 月触发的 `MapBox.updateMetaHistory`，用共享王国缓存与单遍并行聚合消除 `War` / `City` / `Kingdom` / `Religion` / `Alliance` 等 4–15 遍重复单位遍历；失效房屋清理严格留在主线程执行，与原版 1,424 行全部字段 **`diff=0`** 等价。6 号存档冻结快照单次 **`81.84 → 19.70 ms`（`4.15×`）**，稳态实测 **`6.17 ms`（`13.3×`）**。**强烈推荐常开**。 |
| `swb_min_parallel_history_units` | **历史采集优化最小人口阈值**<br>`Min Parallel History Units` | 整数滑块 | `1024` | `256 ~ 8192` | 世界总人口达到该值后才启用单遍并行年度历史采集，小人口自动回退原版。默认 `1024`。 |
| `swb_enable_enemies_finder_fast` | **索敌空间缓存快速路径**<br>`EnemiesFinder Fast Cache Path` | 开关 | `true` | `true / false` | **不动战斗 AI 本体（`b3_findEnemyTarget`）**，仅在单线程零竞态下用扁平 `chunk.id` 槽位数组、按帧 `kingdomId → isEnemy` 缓存、缓存 `peaceful_monsters` 法则与零装箱循环取代 `EnemiesFinder` 的嵌套字典与装箱 `AddRange`；100% 保持 `Randy.randomChance(0.8f)` 顺序与结果列表一致。6 号存档 3 轮叠加实测 `b3_findEnemyTarget` **`-16.4% ~ -21.8%`**（均值 `-0.263 ms/f`）。**强烈推荐常开**。 |
| `swb_enable_actor_tile_action_fast` | **单位地形交互无损快筛**<br>`Actor Tile Action Fast Filter` | 开关 | `true` | `true / false` | 零线程池开销快筛 `BatchActors.u5_curTileAction`：结合全图/分区火焰计数 `WorldBehaviourActionFire._tiles/_fires`，跳过 **99.6%–99.9%** 位于普通平地零操作或已提前跳过状态的单位，命中特殊单位（岩浆/火焰/水陆交互/踏板建筑等）严格按原版顺序调用 `Actor.u5_curTileAction()`。6 号存档实测 `u5_curTileAction` **`-35.6% ~ -38.1%`**（约 `-0.31 ms/f`），`1536×1536` 实测 **`-40.0%`**。**强烈推荐常开**。 |
| `swb_enable_status_update_fast` | **状态更新融合与并行预筛**<br>`Status Update Fused/Parallel Path` | 开关 | `true` | `true / false` | 两级自适应优化 `StatusManager.update`：低状态数走单遍融合循环并在零死亡状态/零回调时跳过 `checkDead` 倒序空扫；高状态数自动切入无锁并行计时预筛 + 主线程有序提交，兼容第三方自定义 `StatusAsset.get_sprites_count` 委托。6 号存档稳态实测 `stasuses` **`-74.9% ~ -76.8%`**（约 `-0.66 ~ -0.70 ms/f`），`1536×1536` 实测 **`-65.5% ~ -73.8%`**。**强烈推荐常开**。 |
| `swb_min_parallel_statuses` | **状态并行最小数量阈值**<br>`Min Parallel Statuses` | 整数滑块 | `1024` | `256 ~ 8192` | 世界活跃状态总数达到该值后才启用无锁并行预筛，小规模自动走单遍融合快速路径。默认 `1024`。 |
| `swb_enable_buildings_components_fast` | **建筑组件稀疏活跃缓存**<br>`Building Components Sparse Cache` | 开关 | `true` | `true / false` | 彻底取代 v0.5 已淘汰的跨批并行方案：零线程池开销按批维护有序活跃组件列表，休眠 **100% 空转的满果子灌木**（消除冷缓存 `HashSet<string>.Contains("has_resources")`）与空操作 `Beehive`，并通过 Postfix 事件精准唤醒，内联 `Wheat` 与 `BuildingSmokeEffect`（提取 `Time.deltaTime`）。`1536×1536` 超大地图实测 `update_components` **`-95.4% ~ -96.9%`**，6 号常规存档实测 **`-18.7% ~ -38.3%`**。**强烈推荐常开**。 |
| `swb_enable_smooth_movement_fast` | **平滑移动无锁内联快路径**<br>`Smooth Movement Inline Fast Path` | 开关 | `true` | `true / false` | 零线程池开销内联优化 `BatchActors.u10_checkSmoothMovement` 中 **90.5%–91.1%** 的未跨格纯坐标插值单位（前置 `beh_actor_target != null` 短路、消除默认恒真 `check_flip` 委托与二次 `Sqrt`）；跨格单位（`5.2%`）100% 原样委托原版 `Actor.updateMovement`，与 `TidesAndCities`（`Actor.moveTo` / `findCurrentTile`）零冲突。6 号存档单路隔离实测 `u10` **`-22.1% / -26.2%`**，叠加实测 **`-15.2% ~ -27.6%`**。**强烈推荐常开**。 |
| `swb_enable_meta_dirty_units_fast` | **元对象脏单位并行快筛**<br>`Meta Dirty Units Parallel Fast` | 开关 | `true` | `true / false` | 保留原版按元对象管理器互不重叠的多核 `Parallel.For`，叠加直接下标稀疏收集、**1–2 脏对象 `ReferenceEquals` 零解引用快筛**（如 `families` 仅 `0.1%` 对象标脏）、稀疏 `unDirty` 与单遍融合 `Subspecies.cacheCounters()`；`PlotManager.cancelPlot` 严格延迟至主线程。6 号存档单路隔离实测 `check_dirty_meta_units` **`-34.2% / -44.5%`**，叠加实测 **`-36.5% ~ -47.0%`**。**强烈推荐常开**。 |
| `swb_min_parallel_dirty_units_actors` | **脏单位并行最小人口阈值**<br>`Min Parallel Dirty Units Actors` | 整数滑块 | `1024` | `256 ~ 8192` | 存活单位总数达到此值且有 `>=2` 个脏管理器时才启用按管理器多核并行，小人口自动回退串行。默认 `1024`。 |

---

### 2.6 分组六：`FramePacing`（v0.5 可选自适应帧率控制——默认关闭）

> **注意**：若已安装第三方 `120FPS` Mod（如 `OneHundredTwentyFPS_NML`），SmoothWorldBox 启动期会自动检测并把 `adaptive_fps_unlock` 标记为 `DegradedByConflict (patches=0)`，绝不互相争抢 `Application.targetFrameRate`。

| 配置 ID | 面板名称（中文 / English） | 类型 | 默认值 | 范围 | 详细说明与调优建议 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `swb_enable_adaptive_fps` | **自适应帧率解锁（默认关闭）**<br>`Adaptive Frame Rate Unlock (Default Off)` | 开关 | `false` | `true / false` | 未安装第三方高刷 Mod、且原版未开启 VSync 或 30 帧锁定时，轻负载（EMA `< 13.5 ms` 且人口 `< 4000` 持续 1.5s）自动放开至目标高刷；大人口重负载（EMA `> 19.0 ms` 或人口 `>= 4000` 持续 1.0s）自动平滑退回 `60` 限帧防 CPU 争抢。关闭或退出时自动恢复原版设置。**默认关闭**，按需开启。 |
| `swb_adaptive_fps_target` | **自适应目标高刷上限**<br>`Adaptive Target High FPS` | 整数滑块 | `120` | `60 ~ 240` | 轻负载时放开的目标最高帧率（仅当 `swb_enable_adaptive_fps` 开启时生效）。默认 `120`。 |

---

## 3. 冲突自动降级、动态热摘除/恢复与 F10 状态徽章说明

SmoothWorldBox 通过 `HarmonyGuard` 在 `PostInit`、首帧后 `PostStartup` 以及运行期（每 `1.5s` 及读档完成后）对每个子路径的目标方法与全部伴随方法执行原子扫描，支持单子路径精准热摘除与热恢复，并在运行期由 `FeatureCircuitBreaker` 逐模块监控异常：

- **`Active`**：该子路径正常启用，无外部冲突且零运行期异常。
- **`DisabledByUser`**：你在配置面板或 F10 面板中手动关闭了该开关。
- **`DegradedByConflict (patches=0)`**：检测到其他 Mod 对该子路径的目标方法或伴随方法存在生效中的 Harmony 补丁。SmoothWorldBox 会**仅将该条受冲突子路径原子热摘除并降级为原版主线程执行（零补丁注入）**，其余未冲突子路径不受影响、继续保持 `Active` 加速；当外部冲突（如 `DiplomacyOverhaul` 的 `vd_perf_enabled` 软开关）关闭后，将在约 `1.5s` 内自动热恢复为 `Active`。
- **`TrippedByException`**：运行期捕获到未预期异常，该子路径已自动熔断并立即回退原版主线程逻辑（永不自动恢复），避免游戏崩溃或存档损坏。

> **真实第三方大 Mod 共存实测（v0.9.0，WorldBox `0.51.2`）**：
> - **`TidesAndCities 0.38.0`（奔流：海权与王冠）**：与 SmoothWorldBox 全部 **23** 个默认模块零冲突；`1536×1536` 超大地图（`9,216` chunks、`85k–95k` 建筑）两轮叠加整帧均值 **`-32.1%`（`-5.43 ms`，`B` 绝对整帧 `11.45–11.49 ms`，P95 `-11.19 ms`）**，`map_layers_draw` **`-42.0% ~ -44.4%`**、`SimZones` **`-71.8% ~ -74.1%`**、`redraw_mini_map` **`-72.9% ~ -76.7%`**。
> - **`DiplomacyOverhaul v0.18.0`（外交大修）**：开启自带 `vd_perf_enabled` 时自动精准降级重叠旧模块，而 **v0.6.0–v0.9.0 新增/升级的底层零冲突路径与 `DiplomacyOverhaul.Perf` 全部协同生效**（6 号存档三方同开均值 **`-17.6%` / `-4.78 ms`**，`SimZones -64.3% ~ -65.4%`、`MetaChain -38.2% ~ -40.2%`、`u10 -19.6% ~ -24.3%`）。
> - **三方同开（`SmoothWorldBox + TidesAndCities + DiplomacyOverhaul + 120FPS`）**：全程 `trips=0`、零 SmoothWorldBox 异常，6 号大人口存档两轮整帧均值 **`-19.5%`（`-5.05 ms`，P95 `-9.76 ms`）**，14 号小人口存档稳定 `120.0 FPS`（`+0.1%`）零负优化。

> **注（诚实淘汰与演进记录）**：
> - `cities`（`CityManager.update`，v0.3 实证）：纯统计段仅 `0.112 ms/f`，`updateCityStatus` 每帧仅 `1.61` 个脏城市且含非线程安全随机遍历，近半为高冲突玩法 AI，故不强行并行化。
> - `buildings_components`（`BatchBuildings.updateComponents` 跨批 `Parallel.For`，v0.5 实证）：单路隔离两轮负优化（`+10.2% / +16.0%`）并已诚实淘汰；**v0.6.0** 查明真正根因（`FULL_IDLE` 满果子 `BuildingFruitGrowth` 反复查询 `HashSet<string>.Contains("has_resources")`），改用零线程池**稀疏活跃缓存** `buildings_components_fast` 后彻底反转。
> - `vegetation_spread_fast`（`BatchBuildings.updateSpreadPlants/Trees/Fungi`，v0.7 实证）：虽实现 `rngDiff=0, diff=0`，但 `1536×1536` 均摊仅 `0.40 ms/f` 且爆发大头为不可跳过的 `addBuilding()`，更因 `DiplomacyOverhaul` 在 `BuildingManager.canBuildFrom` 挂有永久 `Transpiler`（`Patch_BuildBiome`）导致同开时恒定触发 `DegradedByConflict`，故诚实淘汰并彻底移除。
> - `meta_dirty_units_fast` 单线程单遍版（v0.7 初期实证）：因原版在 `dirty>=3`（63% 帧）已启用 12 核 `Parallel.ForEach`，改为单线程反而将工作塞回主线程（`+21.4% / +56.5%`）；升级为**按管理器互不重叠 `Parallel.For` + `ReferenceEquals` 快筛 + 融合 `cacheCounters`** 后成功反转至 **`-34.2% / -44.5%`**。
> - `actor_post_jobs_fast`（`BatchActors` 5 项零冲突 Post-jobs 内联，v0.8 实证）：`u1_checkInside` 被 `TidesAndCities` 占用、`b4_checkTaskVerifier` 被 `DiplomacyOverhaul/Isolation.cs` 挂永久 Prefix；其余 5 项虽通过 `diff=0`，但 6 号大人口两轮单路隔离均负优化（**`+19.6% / +20.7%`**，Harmony 入口 + `IsRunnable` 锁开销超过短循环收益），已诚实淘汰。
> - `world_beh_fast`（`WorldBehaviourTilesRunner` 冰冻计数 + 并行预筛，v0.8 实证）：虽去除 `MapBox.clearWorld`（被 NML 占用）并通过 `rngDiff=0, diff=0`，但在严格等价前提下主线程随机 `ShuffleOne` 19 MB 大数组仍是核心瓶颈，两阶段 `Parallel.For` 在三场景均负优化（`1536×1536` **`+12.4% / +23.0%`**、6 号图 **`+20.4% / +23.0%`**、14 号图 **`+9.8%`**），已诚实淘汰。

---

## 4. 常见场景推荐预设

| 使用场景 | 推荐配置 |
| :--- | :--- |
| **默认均衡（推荐大多数玩家）** | 保持全部默认即可（除 `swb_enable_chunk_batches = false` 外其余加速模块全开，阈值保持默认）。 |
| **大型玩法整合包（几十个 Mod）** | 保持默认即可依靠 `HarmonyGuard` 自动精准隔离冲突子路径；若个别玩法 Mod 通过非 Harmony 方式魔改了空间索引，可在 `SimZones` 分组中按 1:1 开关单独关闭对应子路径。 |
| **小地图 / 前期低人口（< 500 人口）** | 保持默认即可：所有并行子路径均内置最小人口/批次阈值保护，小人口下自动回退串行，同时仍享受 `adaptive_parallel` 与 `sim_zones_buildings` 的正向加速。 |
| **边玩边直播 / 录屏 / 多开降占用** | 将 `swb_max_parallel_threads` 从 `0` 调为 CPU 逻辑核数的 `50% ~ 75%`（例如 12 核设为 `6 ~ 8`），为编码器预留线程余量。 |
| **纯诊断排障模式** | 关闭所有优化开关，仅按 `F10` 查看热点 Top-N 与复制诊断报告，定位是哪类系统或第三方 Mod 导致卡顿。 |
