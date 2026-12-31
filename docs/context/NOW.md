# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：完成 SmoothWorldBox v0.2 实现、3 组 7 轮 6 号存档只读真机对照压测与零异常验证）

## 当前目标

完成 **SmoothWorldBox v0.2** 文档同步与 GitHub 推送，并基于 v0.2 实测后的新 Top 热点规划 v0.3 低冲突优化方向。

## 已核实进展

- **v0.2 元对象脏检查链并行化已落地并完成多轮真机闭环**：
  - 定向反编译审计 `MapBox.updateDirtyMetaContainersAndCleanup`、`CityManager`、`WildKingdomsManager`、`ActorManager`、`Building`、`TileZone`、`Actor` 及 `EnemiesFinder`，明确了原版 `check_dirty_meta_objects`（`~2.5 ms`）、`prepare_for_meta_checks`（`~0.76 ms`）、`check_references_houses`（`~0.77 ms`）与 `check_dirty_meta_units`（`~0.88 ms`）的串行瓶颈与安全边界（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#7-v02-定向反编译审计与多轮对照实测元对象脏检查链)）。
  - 新增两个独立可开关模块：`MetaDirtyBuildingsParallel`（`meta_dirty_buildings`）与 `MetaUnitsAndHousesParallel`（`meta_units_and_houses`）；升级 `HarmonyGuard` 支持伴随方法外部补丁自检；升级 `BenchmarkRunner` 改为按帧 `latest_result` 采样并支持多轮单模块隔离自动压测；版本号升至 `0.2.0`。
  - 离线 `dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **6 号存档（`Plemonora`，`7,100–7,979` 人口 / `22,600–24,252` 建筑，`x5` 倍速，只读 + SaveGuard）3 组 7 轮实机对照压测**：
  - **实验 1（仅 `meta_dirty_buildings`，2 轮）**：稳态整帧 **`-6.9%`（`-1.74 ms`）**，P95 降 `~2.2 ms`，`check_dirty_meta_objects` **`-62.7%`**。
  - **实验 2（仅 `meta_units_and_houses`，2 轮）**：稳态整帧 **`-3.2%`（`-0.81 ms`）**，`prepare_for_meta_checks` **`-48.2%`**、`check_references_houses` **`-15.5%`**、`check_dirty_meta_units` **`-16.3%`**。
  - **实验 3（v0.2 全部默认模块叠加，3 轮）**：整帧 **`-11.6% / -8.2% / -10.2%`**（三轮均值 **`-10.0%` / `-2.68 ms`**），P95 降 **`3.6–4.1 ms`**，元对象链稳态总耗时压降 **`-38.5% ~ -43.5%`（`-2.00 ~ -2.32 ms`）**。
  - 3 组实验全部 `Player.log` 零 SmoothWorldBox 异常、5 个模块均 `trips=0`（共挂载 8 处补丁）、人口与建筑演化无发散、原存档未改动。

## 阻塞与缺口

1. **第三方 Mod 联调待覆盖**：当前实机环境仅有一个旧版不兼容 Mod（自身编译报错跳过），尚未在真实安装多个主流 0.51.x 第三方 Mod 的环境中实测 `HarmonyGuard` 冲突降级分支。
2. **更多地图/人口档位待测**：当前多轮压测集中在 6 号大人口存档（`~7,500` 人口），极小人口（`<500`）与超大规模（`>15,000`）存档尚未跑满对照曲线。
3. **`checkDirtyUnits` 单独收益偏小且波动**：因原版在脏管理器 `>=3` 时已并行，本模块该子项收益幅度小（整体小幅正向、零回归），主要大头来自 `meta_dirty_buildings` 与 `prepareForMetaChecks` / `checkEventHouses`。

## 下一步

1. 若继续演进 v0.3：反编译审计当前新 Top 低冲突候选 **`sim_zones`（`~1.5–1.6 ms`）**、**`cities`（`~0.8–1.4 ms`）**，或评估主线程预热 + 线程局部只读索敌的 **`b3_findEnemyTarget`（`~1.0 ms`）**。
2. 补充多存档档位与第三方 Mod 共存验证（包含构造合成冲突 Mod 验证 `HarmonyGuard` 自动降级）。

## 证据入口

- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
