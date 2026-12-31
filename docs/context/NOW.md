# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：MIT 协议落地、首轮实机部署加载核验、修复 `internal` 反射问题并打通 GitHub 推送）

## 当前目标

重启已更新的 WorldBox 复验 `adaptive_parallel` 补丁挂载成功，并在大人口/会战存档中通过 `F10` 执行首轮 A/B/A 压测采集 Top-N 热点数据，以拍板 `v0.2` 首个高收益并行子系统。

## 已核实进展

- **开源协议与远端同步完成**：已新增标准 **MIT** [../../LICENSE](../../LICENSE)（`DEC-007`）；已通过 Windows 侧已登录凭据将 `main` 分支推送至 GitHub 仓库 `smooth-worldbox`。
- **v0.1 离线编译 + 首轮实机加载验证完成**：
  - `dotnet build -c Release` **0 Warning(s), 0 Error(s)**，已部署至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`；
  - Steam WorldBox 实机 `Player.log` 核实游戏版本为 **`0.51.2`**（Unity `2022.3.60f1`），NML 成功编译 `SMOOTH_WORLDBOX.dll`（40 KB）并完成 `OnLoad → Init → PostInit`；
  - 首轮实机中 `region_path_cache` 直接 `Active (patches=2)`，`chunk_batches` 按预期保持 `DisabledByUser`，且 **`FeatureCircuitBreaker` 成功零崩溃拦截了** `adaptive_parallel` 因运行时 `updateBaseJobsParallel` 为 `internal` 导致的 `MissingMethodException`；
  - 已在 `AdaptiveParallelScheduler.cs` 与 `RegionPathCacheOptimizer.cs` 补齐 `BindingFlags.NonPublic` 并重编重新部署（**修复后待重启游戏复验**）。
- **其他既有文档**：见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)、[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md) 与 [../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)。

## 阻塞与缺口

1. **修复后复验待重启游戏**：`SMOOTH_WORLDBOX.dll` 已重新部署，需用户重启一次已打开的 WorldBox 确认 `adaptive_parallel` 变为 `Active`。
2. **缺少大人口存档 A/B/A 实测热点报告**：尚未取得 `F10` 诊断导出的真实 Top-N 耗时数据。
3. **第三方旧 Mod 注意**：用户环境中原有旧版 `日式中文名` Mod 在启动日志中有自身编译报错（`Race` / `AssetManager.instance` 缺失），与 `SmoothWorldBox` 无关。

## 下一步

1. 重启 WorldBox 确认 `Player.log` 中 `adaptive_parallel` 与 `region_path_cache` 均为 `Active`。
2. 载入大人口/正在交战的存档，按 `F10` 跑完一轮 A/B/A 压测并点击「复制诊断报告」回传。
3. 基于实测 Top 3 热点设计并实现 **SmoothWorldBox v0.2** 首个高收益并行子系统。

## 证据入口

- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
