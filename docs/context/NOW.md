# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：完成 SmoothWorldBox v0.2 复核修复、多轮 6 号存档只读真机对照压测与合成冲突 Mod 降级实证）

## 当前目标

完成 **SmoothWorldBox v0.2** 修订定稿同步与 GitHub 推送，并基于 v0.2 实测后的新 Top 热点规划 v0.3 低冲突优化方向。

## 已核实进展

- **v0.2 元对象脏检查链并行化已完成复核加固与多轮真机闭环**：
  - 定向反编译审计 `MapBox.updateDirtyMetaContainersAndCleanup`、`CityManager`、`WildKingdomsManager`、`ActorManager`、`BuildingManager`、`ObjectContainer`、`Building`、`TileZone`、`Actor` 及 `EnemiesFinder`，明确了原版 `check_dirty_meta_objects`（`~2.5 ms`）、`prepare_for_meta_checks`（`~0.76 ms`）与 `check_references_houses`（`~0.77 ms`）的串行瓶颈与安全边界；同时实证 `MapBox.checkDirtyUnits`（原版 `>=3` 脏管理器时已并行）无稳定正向收益并诚实淘汰该子补丁（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#7-v02-定向反编译审计与多轮对照实测元对象脏检查链)）。
  - 新增两个独立可开关模块：`MetaDirtyBuildingsParallel`（`meta_dirty_buildings`，`WildKingdomsManager` 采用 `getSimpleList()` 与 `_container._hashSet` 严格对齐）与 `MetaUnitsAndHousesParallel`（`meta_units_and_houses`，`checkEventHouses` 并行预解析 `residents` / `component_docks`）；升级 `HarmonyGuard` 支持全部 16 处伴随方法外部补丁自检、空方法安全熔断及多目标原子预检；修复压测报告模块状态同步问题；版本号升至 `0.2.0`。
  - 离线 `dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **6 号存档（`Plemonora`，`7,003–7,979` 人口 / `22,603–24,252` 建筑，`x5` 倍速，只读 + SaveGuard）真机对照与冲突实测**：
  - **单模块拆分（初版，各 2 轮）**：仅 `meta_dirty_buildings` 稳态整帧 **`-6.9%`（`-1.74 ms`）**；仅 `meta_units_and_houses` 稳态整帧 **`-3.2%`（`-0.81 ms`）**。
  - **修订定稿全默认模块叠加（3 轮）**：整帧 **`-10.2% / -8.9% / -11.7%`**（三轮均值 **`-10.3%` / `-2.57 ms`**），P95 降 **`2.1–4.0 ms`**，稳态元对象链总耗时压降 **`-46.4% ~ -54.0%`（`-2.19 ~ -2.65 ms`）**，其中 `check_dirty_meta_objects` **`-67.5% ~ -69.7%`**、`prepare_for_meta_checks` **`-44.6% ~ -47.3%`**、`check_references_houses` **`-34.9% ~ -41.5%`**。
  - **合成冲突 Mod 真机验证**：使用临时第三方 NML 探针 Mod 对 `City.listBuilding`（Postfix）与 `Actor.checkHomeBuilding`（Prefix）打补丁，实机证实 `HarmonyGuard` 在 `PostInit` 将对应两模块原子降级为 `DegradedByConflict (patches=0, trips=0)` 并安全回退原版，其余模块保持 `Active`。
  - 全部实机测试 `Player.log` 零 SmoothWorldBox 异常/警告、正常模式下全模组 7 处补丁 `trips=0`、人口与建筑演化一致、6 号存档保持完全只读。

## 阻塞与缺口

1. **真实多第三方 Mod 组合待覆盖**：已完成合成冲突 Mod 真机验证，尚未在同时安装多个主流 0.51.x 玩法 Mod 的真实玩家组合中做长时联调。
2. **更多地图/人口档位待测**：当前多轮压测集中在 6 号大人口存档（`~7,000–7,979` 人口），极小人口（`<500`）与超大规模（`>15,000`）存档尚未跑满对照曲线。
3. **跨国割地延迟提交分支待覆盖**：6 号存档压测期间未发生建筑跨国归属漂移（`CityDeferredKingdomFixes=0`），大规模战争城池易主高频帧仍待专项回放验证。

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
