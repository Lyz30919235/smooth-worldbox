# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成**：竞品与同类 Unity 项目调研、创新性评估、原版 `0.51.x` 并行管线定向反编译审计、本地 Steam 参考程序集同步（`game_refs/`，已被 `.gitignore` 隔离）、用户态 `.NET 8 SDK` + `ilspycmd` 安装、基础上下文文档建档及 v0.1 技术方案草案。
- **尚未开始**：C# 模组源码编写、编译构建、游戏内安装验证与性能基准实测。
- **待补全条件**：WSL 侧 GitHub SSH 公钥认证（用于完成首次 `git push`）、开源许可证确认及 v0.1 方案审批（详见 [docs/context/NOW.md](docs/context/NOW.md)）。

## 目标运行环境（规划）

- 游戏：Steam 版 *WorldBox - God Simulator*（`0.51.x`，具体小版本号待核实，详见 [docs/context/MAP.md](docs/context/MAP.md)）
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
- v0.1 技术实现方案（草案）：[docs/plans/V0_1_PLAN.md](docs/plans/V0_1_PLAN.md)
