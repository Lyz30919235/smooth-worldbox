# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：`.NET 8` + `ilspycmd` 工具链就绪、原版 `0.51.x` 并行管线反编译审计与 `DEC-004`/`DEC-005` 确认）

## 当前目标

基于已完成的 WorldBox `0.51.x` 原版并行管线反编译实证与「高 Mod 兼容性优先」决策，准备进入 **v0.1 白箱多核诊断与低风险调优试点** 的详细代码设计阶段。

## 已核实进展

- **竞品调研与创新性评估已完成**：详见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)。
- **核心决策已确认**：确立**高 Mod 兼容性优先**路线（`DEC-004`）及用户态安装 `.NET 8 SDK` + `ilspycmd` 授权（`DEC-005`），详见 [DECISIONS.md](DECISIONS.md)。
- **开发工具链已就绪**：用户态已安装 `.NET 8.0.428` 与 `ilspycmd 9.0.0.7889`（见 [MAP.md](MAP.md#4-本地开发工具链状态)）。
- **原版并行管线反编译审计已完成**：核实资源最高版本 `0.51.2`；查明原版已默认开启 `ParallelJobsUpdater` 与 `ParallelChunks`，但 `BatchActors` 的 25 个核心模拟 Job（AI、寻路、移动等）仍全部串行，且寻路三件套依赖全局静态可变状态不可直接并行，完整证据见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
- **仓库本地 Git 提交身份已配置**（仅本地 `.git/config`）。
- **代码 / 测试 / 安装 / 验收 / 发布状态**：均**尚未开始**。

## 阻塞与缺口

1. **Git 远端仓库未配置**：本地提交已完成，但尚未添加 `origin` 远端 URL，因此**远端未配置，尚未推送**（规则六要求见 [../../AGENTS.md](../../AGENTS.md#5-检查交付与-git-同步规则)）。
2. **缺少实机运行时热点数据**：静态反编译已定位并行边界与锁陷阱，但仍需通过 v0.1 诊断取得真实大人口存档的 Top 3 耗时热点分布，才能确定 v0.2 并行试点对象。
3. **运行时精确小版本号与部署优先目录待实机核实**：资源最高版本为 `0.51.2`，`Config.versionCodeText` 运行时值及 NML 优先加载目录待首次实机验证。

## 下一步

1. 用户提供 Git 远端仓库 URL（如 GitHub 仓库地址）以配置 `origin` 并完成推送。
2. 用户确认正式模组名、Mod ID（及开源协议，见 [DECISIONS.md](DECISIONS.md)）并审阅 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
3. 编写并执行 **v0.1 白箱多核诊断与低风险调优试点** 实现计划（复用原版 `Bench`、补齐 `jobs_parallel` 分项统计、对照测试 `ChunkBatches` 与最小批次阈值、消除 `RegionPathFinder` 字符串缓存键分配）。

## 证据入口

- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
