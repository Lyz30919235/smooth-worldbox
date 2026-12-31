# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成（v0.4）**：
  - 在 v0.1/v0.2/v0.3 基础上，新增零玩法冲突的 **`RenderingPrep` 渲染准备层** 4 条 1:1 独立开关与独立冲突降级子路径：`map_edges_redraw`（跳过空 GPU 上传 + 边缘区块并行）、`map_unit_layer`（小地图单位层像素并行）、`qs_family_icons`（家族物种图标并行预筛）、`qs_favorite_items`（收藏物品图标零侵入并行预筛），全部实现 **100% 比特级像素/元素等价**。
  - 更新完整使用说明 [docs/USER_GUIDE.md](docs/USER_GUIDE.md) 与随 Mod 打包的离线网页版 `guide.html`（1:1 注释全部 **27** 项配置），在 NML 配置面板顶部及 F10 诊断窗口底部提供一键浏览器打开按钮。
  - 离线 `dotnet build -c Release` 零警告通过；在 6 号大人口存档（`~7,115–7,645` 人口，`x5`，只读 + SaveGuard）三轮叠加实测整帧均值 **`-17.8%`（`-6.20 ms`）**、P95 降 **`11.5 ms`**、`SimZones -74.2%`、`MetaChain -49.5%`、`minimap -65.0%`、`layers -10.5%`、`qs -27.6%`；14 号小人口存档（`<500`）零负优化；4 条 v0.4 子路径合成冲突探针 **4/4** 精准单子路径降级通过（详见 [docs/context/NOW.md](docs/context/NOW.md)）。
- **使用说明与全部开关注释**：请直接阅读 [docs/USER_GUIDE.md](docs/USER_GUIDE.md)，或在游戏内打开 NeoModLoader 的 SmoothWorldBox 配置面板点击顶部 **「打开使用说明（浏览器）」** 按钮。
- **下一步**：评估 `b3_findEnemyTarget` 只读预热方案及开展真实多第三方玩法 Mod 组合的长时联调与 `>15,000` 超大人口回归。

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
