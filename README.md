# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成（v0.6.0）**：
  - 开展 P0 三大核心热点零失真白箱根因剖析并全部无损落地（`diff=0` 严格等价 + 3/3 合成冲突探针通过）：`actor_tile_action_fast`（火焰计数无损快筛）、`status_update_fast`（两级融合/无锁并行预筛，兼容自定义 `StatusAsset`）、`buildings_components_fast`（零线程池**按批稀疏活跃缓存**，查明并消除 `1536×1536` 100% 满果子灌木冷缓存 `HashSet<string>.Contains("has_resources")` 空转）。
  - 更新完整使用说明 [docs/USER_GUIDE.md](docs/USER_GUIDE.md) 与随 Mod 打包的离线网页版 `guide.html`（1:1 注释全部 **40** 项配置），继续保留 NML 配置面板与 F10 诊断窗口一键浏览器打开按钮。
  - 离线 `dotnet build -c Release --no-incremental` **`0 Warning(s), 0 Error(s)`** 通过；**全矩阵实机验收全部 `trips=0`、零 SmoothWorldBox 异常**：
    - 全默认 19 模块（6 号大人口 3 轮，`120FPS` 共存）：整帧均值 **`-19.2%`（`-5.51 ms`，`35.1 → 43.5 FPS`，P95 `-9.85 ms`）**；
    - **`1536×1536` 超大地图（`~112k–133k` 建筑，2 轮）**：整帧均值 **`-34.1%`（`-7.22 ms`）**，`update_components` **`-96.8%`（`-4.40 ms/f`）**；
    - **三方大 Mod 同开（`SWB + TidesAndCities + DiplomacyOverhaul Perf=ON + 120FPS`）**：6 号大人口均值 **`-11.9%`（`-2.81 ms`）**（新增 3 模块与 DO 零重叠，`12/8/0` 协同生效），14 号小人口稳定 `120.0 FPS` 零负优化（详见 [docs/context/NOW.md](docs/context/NOW.md)）。
- **使用说明与全部开关注释**：请直接阅读 [docs/USER_GUIDE.md](docs/USER_GUIDE.md)，或在游戏内打开 NeoModLoader 的 SmoothWorldBox 配置面板点击顶部 **「打开使用说明（浏览器）」** 按钮。
- **下一步**：收集三方大 Mod 组合长时游玩反馈并补测 `>15,000` 超大人口存档回归。

## 目标运行环境

- 游戏：Steam 版 *WorldBox - God Simulator*（已核实 `0.51.2` / Build `19962337`，详见 [docs/context/MAP.md](docs/context/MAP.md)）
- 模组加载器：NeoModLoader（`1.2.0.1` / `0.51.+`）
- 引擎：Unity `2022.3.60f1`（Mono 运行时）

## 基本准备与操作

参考程序集同步、Git 提交流程及后续构建占位步骤均集中在 [docs/context/RUNBOOK.md](docs/context/RUNBOOK.md)。

> 注意：本仓库不分发任何游戏本体或加载器二进制文件；本地开发时需从你本机的 Steam 安装目录自行同步至 `game_refs/`。

## 文档入口

- 使用说明与全部开关注释：[docs/USER_GUIDE.md](docs/USER_GUIDE.md)
- 条件路由索引：[PROJECT_INDEX.md](PROJECT_INDEX.md)
- 长期协作与读写/Git 规则：[AGENTS.md](AGENTS.md)
- 当前进度与下一步：[docs/context/NOW.md](docs/context/NOW.md)
- 竞品拆解与创新性评估：[docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)
- 原版并行管线反编译审计：[docs/research/VANILLA_PARALLEL_AUDIT.md](docs/research/VANILLA_PARALLEL_AUDIT.md)
- v0.1 技术实现方案：[docs/plans/V0_1_PLAN.md](docs/plans/V0_1_PLAN.md)
- 开源许可证：[LICENSE](LICENSE)（MIT）
