# PROJECT_INDEX.md — 项目定位与条件路由

## 项目定位

**SmoothWorldBox**（开源，MIT，仓库 `smooth-worldbox`）：面向 Steam 最新 **WorldBox 0.51.2 + NeoModLoader**、以**高 Mod 兼容性优先**的多核与性能优化模组。当前已完成 **v0.9.0**（在 v0.1–v0.8.0 基础上完成 5 大底层零膨胀升级：无锁熔断槽位 + `u10` 去反射、`UnitLayer`/`MapLayers` GPU 零拷贝局部写、`MetaUnitsAndHouses` 8 桶全并行与死引用预筛、`SimZones` 三联动、`Batch<T>.prepare()` 去冗余同步；诚实淘汰 `cities_fast` 与 `panel_stats_fast`，维持 **23** 个默认模块 / **45** 项 1:1 配置，M1–M5 验收 `trips=0`、零异常：6 号大人口 **`-27.7%`**、`1536×1536` 超大地图 **`-32.1%` / `11.45–11.49 ms`**、三方大 Mod 同开 **`-17.6%`**）。

> **说明**：本索引是**条件路由，不是必读清单**。请仅按当前任务需要读取对应文件及具体章节。

## 任务 → 文件路由

| 当前任务 / 关注点 | 目标入口 | 读取说明 |
| :--- | :--- | :--- |
| 接手项目、确认读写规范、交付检查或 Git 规则 | [AGENTS.md](AGENTS.md) | 长期规则权威来源 |
| 了解项目用途、当前阶段与入门入口 | [README.md](README.md) | 概览与使用入口 |
| 查阅模组安装、全部开关/参数注释、冲突降级状态与推荐预设 | [docs/USER_GUIDE.md](docs/USER_GUIDE.md) | 玩家配置与微调时读（游戏内配置面板亦可一键打开离线 `guide.html`） |
| 查看当前目标、进展、阻塞与下一步 | [docs/context/NOW.md](docs/context/NOW.md) | 接续任务时读 |
| 定位目录结构、游戏/NML 版本、参考文件与部署映射 | [docs/context/MAP.md](docs/context/MAP.md) | 定位修改或运行对象时读 |
| 执行参考文件同步、Git 提交检查或（后续）编译测试 | [docs/context/RUNBOOK.md](docs/context/RUNBOOK.md) | 执行对应操作前读；注意区分已执行与未执行命令 |
| 查看已确认决策与待用户确认的建议 | [docs/context/DECISIONS.md](docs/context/DECISIONS.md) | 涉及技术路线或命名/范围选择时读 |
| 排查 Unity 线程红线、原版并行冲突、Mod 兼容性与验证缺口 | [docs/context/RISKS.md](docs/context/RISKS.md) | 涉及并行改造、补丁注入或发布时读 |
| 查阅竞品拆解、原版 `Assembly-CSharp.dll` 并行符号证据与创新性评估 | [docs/research/IDEA_AND_INNOVATION.md](docs/research/IDEA_AND_INNOVATION.md) | 讨论方案设计、差异化与验证指标时读 |
| 查阅 WorldBox `0.51.x` 原版并行管线反编译实证、寻路锁分析与高 Mod 兼容性边界 | [docs/research/VANILLA_PARALLEL_AUDIT.md](docs/research/VANILLA_PARALLEL_AUDIT.md) | 确定 v0.1/v0.2 切入点与补丁边界时读 |
| 查阅或评审 SmoothWorldBox v0.1 技术实现方案草案 | [docs/plans/V0_1_PLAN.md](docs/plans/V0_1_PLAN.md) | 准备进入代码实现或审阅模块设计时读 |
| 追溯已归档的历史过程或旧快照 | [docs/context/history/README.md](docs/context/history/README.md) | 需要追溯时先检索索引再按需读取 |
