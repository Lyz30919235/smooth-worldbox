# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：项目初始化、参考文件同步与调研建档）

## 当前目标

完成 WorldBox `0.51.x` + NeoModLoader 多核模组的竞品拆解、创新性定位、项目基础上下文建档与本地参考程序集就位，为下一阶段深度反编译 `Assembly-CSharp-Publicized.dll` 原版并行管线和编写技术设计做准备。

## 已核实进展

- **竞品调研与创新性评估已完成（文档化）**：整理了 WorldBox 生态内（`WBThreads`、`OptimizeClaw`、`Worldfall Performance Booster`、`Optime`、`NeoModLoader`、`worldbox-distillation`、`worldbox-suite`）及同类 Unity 模拟游戏（`RimThreaded`、`Fast Track`、`Performance Fish` + `Prepatcher`、`Oni Moono`）的核心思路、局限与差异化定位，详见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)。
- **本地参考环境已就位（符号级只读摸底 + 文件复制）**：确认 Unity `2022.3.60f1`、Steam BuildID `19962337`、NeoModLoader `1.2.0.1` 及原版内置并行骨架符号（`JobManagerBase`、`BatchActors`、`ParallelJobsUpdater`、`applyParallelResults` 等）；参考程序集已复制到受 `.gitignore` 隔离的 `game_refs/`，详见 [MAP.md](MAP.md)。
- **项目基础文档骨架已建档**：建立 `AGENTS.md`、`PROJECT_INDEX.md`、`README.md` 及 `docs/context/`、`docs/research/` 专题文档。
- **代码 / 测试 / 安装 / 验收 / 发布状态**：均**尚未开始**。

## 阻塞与缺口

1. **Git 远端与提交身份未配置**：本地无 `~/.gitconfig`，也未添加 `origin` 远端仓库，因此本次改动只能完成**本地提交**，**尚未推送至远端**（规则六要求见 [../../AGENTS.md](../../AGENTS.md#5-检查交付与-git-同步规则)）。
2. **编译与反编译工具链未安装**：当前环境仅确认有 `git` 与 `python3`，缺少 `.NET SDK`、`mono`、`monodis`、`ilspycmd` 与 `gh`，影响下一阶段方法体反编译和 Mod 编译。
3. **精确游戏小版本号待核实**：Steam 清单已确认 BuildID `19962337`，但尚未通过反编译或元数据确认精确小版本号（如 `0.51.2`）。

## 下一步

1. 用户提供 Git 远端仓库地址及提交身份（`user.name` / `user.email`），完成首次 `git push`。
2. 用户确认 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md) 的差异化方向与 [DECISIONS.md](DECISIONS.md) 中的待确认建议（模组名、Mod ID、技术路线）。
3. 获准配置 `.NET SDK` 与反编译工具（如 `ilspycmd`）后，精读 `game_refs/NML/Assembly-CSharp-Publicized.dll` 中的 `JobManagerBase`、`JobManagerActors`、`ParallelJobsUpdater`、`ParallelChunks`、`AStarFinder`、`lockRegionsForAStarSearch` 等具体实现。
4. 基于反编译证据输出 v0.1（白箱多核诊断 + 原版并行管线实测）代码实现计划。

## 证据入口

- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
