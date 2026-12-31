# SmoothWorldBox

面向 Steam 最新 **WorldBox 0.51.x + NeoModLoader** 的开源多核与性能优化模组（仓库 `smooth-worldbox`）。

本项目旨在突破单纯“黑盒局部多线程”或“仅做单线程节流”的局限，在核验 WorldBox 0.51.x 原生并行骨架的前提下，探索**原生管线对齐 + 白箱多核诊断 + 冲突自动降级回退**的可演进方案。完整的竞品拆解、差异化与创新性评估见 [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md)。

## 当前状态

- **已完成（v0.3）**：
  - 在 v0.1/v0.2（自适应并行调度、区域寻路零分配缓存、元对象脏检查链并行化）基础上，坚持 **100% 严格模拟等价**（保留原版 `0.1s` 触发频率、不做有损节流），新增 4 条 1:1 独立开关与独立冲突降级的 `sim_zones` 空间索引子路径（`sim_zones_buildings`、`sim_zones_units`、`sim_zones_clear`、`sim_zones_islands`），并对 `cities` 做了白箱探针实证评估（确认不适合硬做并行，诚实记录数据）。
  - 新增完整使用说明 [docs/USER_GUIDE.md](docs/USER_GUIDE.md) 与随 Mod 打包的离线网页版 `guide.html`，在 NML 模组配置面板顶部及 F10 诊断窗口底部新增一键用浏览器打开使用说明页面的按钮。
  - 离线 `dotnet build -c Release` 零警告通过；在 6 号大人口存档（`~7,200–7,700` 人口，`x5`，只读 + SaveGuard）三轮叠加实测 `sim_zones` **`-72.5%`**、元对象链 **`-47.0%`**、整帧均值 **`-12.4%`（`-4.22 ms`）**、P95 降 **`6.2–12.7 ms`**；14 号小人口存档（`<500`）零负优化；4 条 v0.3 子路径合成冲突探针 **4/4** 精准单子路径降级通过（详见 [docs/context/NOW.md](docs/context/NOW.md)）。
- **使用说明与全部开关注释**：请直接阅读 [docs/USER_GUIDE.md](docs/USER_GUIDE.md)，或在游戏内打开 NeoModLoader 的 SmoothWorldBox 配置面板点击顶部 **「打开使用说明（浏览器）」** 按钮。
- **下一步**：评估 `b3_findEnemyTarget` 只读预热方案及开展真实多第三方玩法 Mod 组合的长时联调。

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
