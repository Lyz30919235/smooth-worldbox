# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：完成 `SmoothWorldBox v0.1` 编码与离线 Release 零警告编译验证）

## 当前目标

完成 `SmoothWorldBox v0.1` 的实机加载与大人口存档 A/B/A 热点采集，敲定开源许可证并打通 GitHub SSH 推送认证，为 v0.2 首个高收益并行子系统提供实测依据。

## 已核实进展

- **v0.1 代码完成且离线编译通过**：在 `src/SmoothWorldBox/` 实现 `SmoothWorldBoxMod`（`BasicMod<T>`）、`HarmonyGuard` + `FeatureCircuitBreaker`、`PerfCollector` + `BenchmarkRunner` + `DiagnosticWindow`（`F10` 白箱面板）以及 3 个低冲突调优试点（`AdaptiveParallelScheduler`、`ChunkBatchesPilot`、`RegionPathCacheOptimizer`）；`dotnet build -c Release` **0 Warning(s), 0 Error(s)**；`scripts/package_mod.sh` 打包布局校验通过（见 [RUNBOOK.md](RUNBOOK.md)）。
- **项目命名、开源与路线决策已确认**：正式定名 **SmoothWorldBox**（开源，`DEC-006`）、高 Mod 兼容性优先（`DEC-004`）、工具链授权（`DEC-005`），详见 [DECISIONS.md](DECISIONS.md)。
- **调研、审计与技术方案已完成**：见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)、[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md) 与 [../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)。
- **实机状态（明确区分）**：**尚未部署至 Steam 游戏目录运行验证，尚未取得实机 `Player.log` 与 A/B/A 压测数据，尚未发布。**

## 阻塞与缺口

1. **WSL 缺少 GitHub SSH 公钥认证，暂未完成 `git push`**：`origin` 远端已配置，但因 WSL 未配置 SSH 密钥（`Permission denied (publickey)`），既有提交**暂仅存本地，尚未推送至远端**（规则六要求见 [../../AGENTS.md](../../AGENTS.md#5-检查交付与-git-同步规则)）。
2. **开源许可证尚未选定**：待用户在 `MIT` / `Apache-2.0` / `GPL-3.0` 间决定后补入 `LICENSE`。
3. **缺少实机加载验证与热点数据**：待运行 `scripts/package_mod.sh` 部署到游戏内并导出 `F10` 诊断报告。

## 下一步

1. 用户选定开源许可证（补 `LICENSE`）并完成 GitHub SSH 认证以推送已有提交。
2. 将 `SmoothWorldBox v0.1` 部署到 Steam 版 WorldBox 执行实机验证与大人口存档 A/B/A 压测，回传 `F10` 复制的诊断报告。
3. 基于真实 Top 3 热点设计并实施 **SmoothWorldBox v0.2** 首个高收益并行子系统（如 Thread-Local 无共享寻路或并行敌对粗筛）。

## 证据入口

- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
