# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成**：原版 `0.51.2` 并行管线与元对象脏检查链反编译审计、MIT 开源协议落地、**SmoothWorldBox v0.2** 源码实现与离线 `dotnet build -c Release` 零警告通过，以及在本地约 7,000–8,000 人口大存档（`x5` 倍速，只读 + SaveGuard）上完成多轮单模块隔离与叠加 A/B/A 实机压测及合成冲突 Mod 降级实证（修订定稿稳态整帧 `-8.9% ~ -11.7%`、三轮均值 `-10.3%`、元对象链 `-46.4% ~ -54.0%`、零异常零熔断，详见 [docs/context/NOW.md](docs/context/NOW.md)）。
- **下一步**：补充小/超大人口档位及多第三方 Mod 共存联调，并评估 v0.3 候选热点（`sim_zones`、`cities`、`b3_findEnemyTarget`）。

## 目标运行环境

- 游戏：Steam 版 *WorldBox - God Simulator*（已核实 `0.51.2` / Build `19962337`，详见 [docs/context/MAP.md](docs/context/MAP.md)）
- 模组加载器：NeoModLoader（`1.2.0.1` / `0.51.+`）
- 引擎：Unity `2022.3.60f1`（Mono 运行时）

## 基本准备与操作

参考程序集同步、Git 提交流程及后续构建占位步骤均集中在 [docs/context/RUNBOOK.md](docs/context/RUNBOOK.md)。

> 注意：本仓库不分发任何游戏本体或加载器二进制文件；本地开发时需从你本机的 Steam 安装目录自行同步至 `game_refs/`。

## 文档入口

- 条件路由索引：[PROJECT_INDEX.md](PROJECT_INDEX.md)
- 长期协作与读写/Git 规则：[AGENTS.md](AGENTS.md)
- 当前进度与下一步：[docs/context/NOW.md](docs/context/NOW.md)
- 竞品拆解与创新性评估：[docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)
- 原版并行管线反编译审计：[docs/research/VANILLA_PARALLEL_AUDIT.md](docs/research/VANILLA_PARALLEL_AUDIT.md)
- v0.1 技术实现方案：[docs/plans/V0_1_PLAN.md](docs/plans/V0_1_PLAN.md)
- 开源许可证：[LICENSE](LICENSE)（MIT）
