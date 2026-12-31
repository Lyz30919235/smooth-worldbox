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

---

## 二、待确认建议 / 开放选项（**非已确认决定**）

- **v0.3 方向候选**：待用户确认是否继续探索 `sim_zones`（`~1.5 ms`）、`cities`（`~1.2 ms`）或设计主线程预热 + 线程局部只读索敌的 `b3_findEnemyTarget` 优化。
