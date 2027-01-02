# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成（v0.8.0）**：
  - 在 v0.7.0 基线上完成 P0 四大核心热点双阶段零失真 Phase 0 白箱剖析与实证取舍，**新增 1 条独立模块并升级 2 条核心模块**（总计 **23** 个默认模块、**45** 项 1:1 配置，全部通过 `diff=0` / GPU 回读 `diff=0` 与合成冲突探针精准隔离）：新增 `minimap_dirty_upload`（`WorldLayer` 稀疏/子矩形脏像素局部上传，与 `DiplomacyOverhaul` 零冲突），升级 `map_edges_redraw`（3×N 增量脏格直算 + 局部 GPU 上传）与 `meta_dirty_buildings`（严格等价增量脏城市局部重建 + Wild 连续大块并行与预扩容）；**诚实淘汰 `actor_post_jobs_fast`（`+19.6% / +20.7%` 负优化）与 `world_beh_fast`（`+12.4% / +23.0%` 负优化且 `MapBox.clearWorld` 被 NML 占用）**。
  - 更新完整使用说明 [docs/USER_GUIDE.md](docs/USER_GUIDE.md) 与随 Mod 打包的离线网页版 `guide.html`（1:1 注释全部 **45** 项配置），保留 NML 配置面板与 F10 诊断窗口一键浏览器打开按钮。
  - 离线 `dotnet build -c Release --no-incremental` **`0 Warning(s), 0 Error(s)`** 通过；**全矩阵实机验收全部 `trips=0`、零 SmoothWorldBox 异常**：
    - 全默认 23 模块（6 号大人口 3 轮，`120FPS` 共存）：整帧均值 **`-26.4%`（`-8.96 ms`，P95 `-12.40 ms`）**，`redraw_mini_map` **`-93.8% ~ -94.4%`**，`check_dirty_meta_objects` **`-61.1% ~ -77.5%`**；
    - **`1536×1536` 超大地图（`74k–89k` 建筑，2 轮）**：整帧均值 **`-45.7%`（`-9.77 ms`，`21.41 → 11.64 ms`，P95 `-13.95 ms`）**，`redraw_mini_map` **`-75.0% ~ -75.3%`**、`update_components` **`-97.8% ~ -98.0%`**、`map_layers_draw` **`-26.2% ~ -32.7%`**；
    - **三方大 Mod 同开（`SWB + TidesAndCities + DiplomacyOverhaul Perf=ON + 120FPS`）**：6 号大人口均值 **`-19.5%`（`-5.05 ms`，P95 `-9.76 ms`）**（`minimap_dirty_upload` 保持 `Active` 且 `minimap -40.1% ~ -41.0%`），14 号小人口稳定 `120.0 FPS` 零负优化（详见 [docs/context/NOW.md](docs/context/NOW.md)）。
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
