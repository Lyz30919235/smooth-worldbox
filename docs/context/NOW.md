# NOW.md — 当前状态与下一步

> 最后更新：`2027-01-01`（对象：完成 SmoothWorldBox v0.5.1 双真实第三方大 Mod——`TidesAndCities 0.38.0` 与 `DiplomacyOverhaul v0.18.0`——实战兼容性深度审计、三阶段动态冲突复检与热摘除/恢复加固、`1536×1536` 超大地图边界压测及 8 组全矩阵实机验收）

## 当前目标

完成 **SmoothWorldBox v0.5.1** 交付收口（文档同步、36 项配置 1:1 / 隐私 / 断链核验、Git 提交并推送至 GitHub `main`），并在本地游戏 `<WORLDBOX_STEAM_DIR>/Mods/` 保留纯净 `SmoothWorldBox v0.5.1`、`TidesAndCities`、`DiplomacyOverhaul`、`120FPS` 及原有 Mod。

## 已核实进展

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
