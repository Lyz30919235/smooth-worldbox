# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：完成只读自动压测模式与 6 号存档约 8,000 人口实机热点基线采样）

## 当前目标

基于已取得的 `0.51.2` 约 8,000 人口实机热点基线，反编译审计真实 Top 1 低冲突热点链（元对象脏检查链合计约 `4.91 ms`）及 `u10_checkSmoothMovement` / `b3_findEnemyTarget`，设计并启动 **SmoothWorldBox v0.2**。

## 已核实进展

- **v0.1 全链路实机闭环已跑通**：
  - 新增自解除武装、全程禁用自动存档的只读自动压测入口 `AutoBenchmarkRunner.cs`；
  - `dotnet build -c Release` **0 Warning(s), 0 Error(s)**，并在本地 6 号存档（`Plemonora`，初始 `7,979` 人口 / `24,252` 建筑，`x5` 倍速）61 秒自动跑完 A1→B→A2 压测且安全退出；
  - 实机验证 **Mono 泛型共享防双打补丁命中**，`adaptive_parallel` **`Active (patches=1)`**、`region_path_cache` **`Active (patches=2)`**、`chunk_batches` **`DisabledByUser`**，全程零异常、零熔断；
  - 单轮 A/B/A 初步显示 `B vs avg(A1,A2)`：`frame=-6.9%`、`actors=-9.8%`、`norm=-9.6%`（待多轮复测确认）。
- **拿到真实 Top 热点并修正 v0.2 优先级**：
  - 意外发现 **`check_dirty_meta_objects`（`2.495 ms`）+ `check_dirty_meta_units`（`0.883 ms`）+ `check_references_houses`（`0.770 ms`）+ `prepare_for_meta_checks`（`0.759 ms`）** 合计高达 **`4.91 ms`**（低冲突极佳靶子！）；
  - `actors` 内可安全切入大头是 **`u10_checkSmoothMovement`（`1.358 ms`）** 与 **`b3_findEnemyTarget`（`1.019 ms`）**，而 `b5_checkPathMovement` 仅 `0.243 ms`（已下调优先级）。完整数据见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#6-v01-实机热点实测基线0512约-75007979-人口)。
- **开源与远端**：MIT `LICENSE` 已落地，`main` 分支已通过 Windows 侧凭据同步推送至 GitHub。

## 阻塞与缺口

1. **单轮采样波动**：首轮 A/B/A 为单轮 8s 采样，尚未拆分对比 `adaptive_parallel`、`chunk_batches` 与 `region_path_cache` 各自独立收益。
2. **第三方旧 Mod 注意**：用户环境中原有旧版 `日式中文名` Mod 在启动日志中有自身编译报错，与 `SmoothWorldBox` 无关。

## 下一步

1. 定向反编译审计 **`check_dirty_meta_objects` / `check_dirty_meta_units` / `check_references_houses` / `prepare_for_meta_checks`**（以及 `u10_checkSmoothMovement`、`b3_findEnemyTarget`）的内部实现与并发安全边界。
2. 起草并实现 **SmoothWorldBox v0.2**（高兼容、可独立开关、全自动多轮 A/B/A 实测验证）。

## 证据入口

- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
