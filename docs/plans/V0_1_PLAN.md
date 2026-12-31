# SmoothWorldBox v0.1 技术实现方案（草案，待审批）

> 状态：**规划草案，尚未进入 C# 代码编写、编译或实机测试阶段**。
> 编写日期：`2026-12-31`
> 依据：WorldBox `0.51.x` 原版并行管线反编译审计（[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)）、高 Mod 兼容性决策 `DEC-004`（[../context/DECISIONS.md](../context/DECISIONS.md)）及 NeoModLoader `1.2.0.1` 公开 API（`BasicMod<T>`、`ModDeclare`、`ModConfig`）。

---

## 1. 目标与边界

`SmoothWorldBox v0.1` 不急于盲目多线程化高冲突的 AI/战斗循环，而是先建起**高 Mod 兼容底座 + 白箱多核诊断 + 3 个低冲突调优试点**，用来回答一个核心问题：

> 在真实大人口/大规模会战存档中，究竟是哪 Top 3 子系统吃掉了最多帧时间？开启低风险并行调优后，收益和稳定性如何？

**明确不做（v0.1 边界）**：
- 不修改原版 `Actor.b6_updateAI`、`Actor.b6_0_updateDecision`、`Actor.u5_curTileAction`、`Actor.getHit` 等高冲突玩法热路径；
- 不强行把原版 `AStarFinder` / `RegionPathFinder` / `PathfinderTools` 塞进 `Parallel.ForEach`（见 `RISK-007`）；
- 不修改任何游戏本体文件与玩家 `.wbox` 存档格式。

---

## 2. 工程脚手架规划（`src/SmoothWorldBox/`）

```text
src/SmoothWorldBox/
├── SmoothWorldBox.csproj       # 引用 game_refs/，所有游戏/NML DLL 设 <Private>false</Private>
├── mod.json                    # 按 NeoModLoader.api.ModDeclare 真实字段填写
├── default_config.json         # 默认保守安全配置，自动合并进 NML ModConfig
├── Locales/
│   ├── en.json
│   └── cz.json                 # 中文界面文案（具体语言键名实施期核对 NML 规范）
├── SmoothWorldBoxMod.cs        # 入口：BasicMod<SmoothWorldBoxMod>
├── Core/
│   ├── HarmonyGuard.cs         # PostInit 跨 Mod Harmony 冲突自检与降级登记
│   ├── FeatureCircuitBreaker.cs# 逐模块异常熔断器
│   └── ModSettings.cs          # 配置读取与热开关包装
├── Diagnostics/
│   ├── PerfCollector.cs        # 低侵入读取原版 Bench.dict + 补测 parallel 墙钟耗时
│   ├── BenchmarkRunner.cs      # A1 → B → A2 自动基准测试（含 SaveGuard 与人口归一化）
│   └── DiagnosticWindow.cs     # F10 轻量 IMGUI 白箱面板
└── Pilots/
    ├── AdaptiveParallelScheduler.cs  # JobManagerBase<,>.updateBaseJobsParallel 自适应阈值
    ├── ChunkBatchesPilot.cs          # 对照开关 DebugOption.ChunkBatches 与 DEBUG_BATCH_SIZE
    └── RegionPathCacheOptimizer.cs   # RegionPathFinder.getGlobalPath 零字符串分配缓存
```

- **目标框架（TFM）**：实施首步先读取 `game_refs/Managed/Assembly-CSharp.dll` 与 `game_refs/NML/NeoModLoader.dll` 的目标框架元数据后再锁定（预计 `net48` 或 `netstandard2.1`）。
- **`mod.json` 核心字段**（对应 `NeoModLoader.api.ModDeclare` 已核实属性）：
  - `name`: `"SmoothWorldBox"`
  - `GUID`: `"smooth_worldbox"`（推荐，待用户确认）
  - `ModType`: `"NEOMOD"`
  - `UsePublicizedAssembly`: `true`
  - `targetGameBuild`: 实施期核对 NML 匹配规则（当前 Steam BuildID `19962337`）
- **生命周期分工**（对应 `BasicMod<T>` 已核实顺序 `OnModLoad → Init → PostInit`）：
  - `OnModLoad()`：初始化配置、日志、UI 挂件（不提前打侵入式业务补丁）。
  - `PostInit()`：在所有 Mod 加载完成后执行 `HarmonyGuard` 跨 Mod 补丁扫描，仅对**无高侵入冲突**的目标按需应用补丁。

---

## 3. 四大核心模块设计

### 模块 A：`HarmonyGuard` + `FeatureCircuitBreaker`
- **冲突探测**：在 `PostInit()` 对每个试点目标 `MethodBase` 调用 `Harmony.GetPatchInfo(target)`，检查是否存在第三方 `Prefix` 或 `Transpiler`（`Postfix` 仅作提示，不强制阻断，除非目标方法涉及替换逻辑）。
- **自动降级**：命中高侵入冲突时，仅把该子模块标记为 `DegradedByConflict(ownerIds)` 并跳过注入（或在运行时直通原版），在诊断面板明确列出冲突 Mod ID 与方法名。
- **异常熔断**：每个补丁逻辑包在独立 `try/catch` 中，配合原子状态位；一旦某子模块抛出未预期异常，立即熔断该子模块并永久回退到原版路径（本次会话内不再重试，避免刷屏与二次崩溃）。

### 模块 B：白箱多核诊断面板与 A/B/A 基准器
- **低侵入采集**：复用原版 `Bench.dict`（仅在面板打开或基准测试期间将 `Bench.bench_enabled` 置为 `true`，退出时恢复原值）。
- **补齐原版 `Bench` 盲区**：原版 `JobManagerBase.saveJobBenchmarks()` 漏统计 `jobs_parallel` 内部明细。本模块轻量包测 `JobManagerActors` 与 `JobManagerBuildings` 的：
  - `update_jobs_parallel` 墙钟耗时（ms）；
  - `apply_parallel_results` 主线程提交耗时（ms）；
  - 当前 `_batches_active.Count` 与实际并行路径标记（`Parallel` vs `SerialFallback`）。
- **A/B/A 自动压测器**：
  - 流程：A1（原版基线）→ B（开启选定试点组合）→ A2（恢复原版基线），每阶段剔除前 `1.5s` 过渡帧；
  - **SaveGuard**：压测期间临时拦截自动存档触发，避免污染玩家存档；
  - **人口波动修正**：除 `ms/tick`、P95/P99 帧时间外，同时输出归一化指标 **`us/actor/tick`**（每实体每 tick 耗时），避免 B/A2 阶段大量死亡造成假加速。
- **`F10` 面板**：总览 / 子系统 Top-N / 并行与冲突状态 / A-B-A 压测 / 独立热开关，支持中英切换与一键导出文本报告。

### 模块 C：3 个低冲突调优试点（默认保守，均可单独热开关）

| 试点模块 | 补丁目标 | 改动要点 | 风险控制 |
| :--- | :--- | :--- | :--- |
| **`AdaptiveParallelScheduler`** | `JobManagerBase<BatchActors, Actor>.updateBaseJobsParallel` / `JobManagerBase<BatchBuildings, Building>.updateBaseJobsParallel` | 活跃批次数低于 `MinParallelBatches` 时直走串行循环，避开小规模线程池调度开销；支持按配置限制 `MapBox.parallel_options.MaxDegreeOfParallelism`。 | 仅影响调度阈值，不改 Job 内部逻辑；冲突或异常立即回退原版。 |
| **`ChunkBatchesPilot`** | 原版 `DebugOption.ChunkBatches` 与 `ParallelHelper.DEBUG_BATCH_SIZE` | 无需 Harmony 重写方法体，直接安全暴露原版内置但默认关闭的分批选项，用于 A/B/A 对比实测。 | 关闭开关即瞬时恢复原版默认值（`false`）。 |
| **`RegionPathCacheOptimizer`** | `RegionPathFinder.getGlobalPath` | 消除 `pFrom.region.id + "_" + pTarget.region.id` 字符串拼接 GC，改用 `long` 复合键 + 有界容量淘汰（替代原版 `> 1000` 条整表 `Clear()` 抖动）。 | **零语义变更**，保留原版 `DebugOption.UseCacheForRegionPath` 开关控制与 `clearCache` 行为；受 `HarmonyGuard` 保护。 |

---

## 4. 验收与验证清单

### 自动化验证（实施期执行）
- `dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release`：零错误、零新增关键警告。
- 校验输出目录包含 `mod.json`、`default_config.json`、`Locales/` 及编译后的 `SmoothWorldBox.dll`，无多余游戏本体 DLL 混入。

### 实机手动验证（需用户配合运行 Steam 版 WorldBox）
1. 部署至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox/`（首次实机同时核实 NML 优先加载目录及 `Config.versionCodeText` 实际值）。
2. 与用户常用 Mod 联合加载，确认 `Player.log` 无新增错误，按 `F10` 检查冲突状态面板。
3. 在大人口/大规模会战存档分别执行 3 个试点的 A/B/A 压测，记录 Top-N 串行 Job 耗时与 `us/actor/tick` 变化，导出报告用于敲定 **v0.2 首个真正并行的重计算子系统**。

---

## 5. 待用户确认的 2 个小细节

1. **开源许可证**：推荐 `MIT`（简洁宽松，便于社区借鉴与共存），也可选择 `Apache-2.0` 或 `GPL-3.0`。
2. **NML `GUID`**：推荐 `"smooth_worldbox"`；确认后即可直接转入 v0.1 代码实现。
