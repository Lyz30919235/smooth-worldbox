# RISKS.md — 风险登记册与验证缺口

> 说明：仅记录有证据依据的风险、验证缺口及对应保护措施。随验证推进直接修订当前状态。

| 编号 | 级别 | 风险 / 缺口 | 证据来源 | 当前状态与保护措施 |
| :--- | :--- | :--- | :--- | :--- |
| `RISK-001` | 高 | **Unity 主线程 API 线程红线**：在子线程调用 `UnityEngine.*`（Transform、Sprite、Canvas、Audio 等）会导致 native crash 或内存损坏。 | Unity 官方架构约束及同类 Mod（`RimThreaded`、`Fast Track`）实践经验 | **待代码期约束**：所有并行子模块必须严格采用“只读快照并行计算 + 主线程 `applyParallelResults` / Command Buffer 统一提交”。 |
| `RISK-002` | 高 | **与 WorldBox `0.51.x` 原生并行机制发生嵌套并行或调度反噬**：原版已默认开启 `ParallelJobsUpdater` 与 `ParallelChunks`，但 `updateBaseJobsParallel()` 无最小批次阈值、`ChunkBatches` 默认 `false`、`parallel_options` 未设 `MaxDegreeOfParallelism`。 | 已完成静态反编译审计（见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)） | **已摸清静态边界（待实测）**：顺着原版 `JobManagerBase` 与 `MapChunkManager` 扩展，严禁在已并行路径上嵌套 `Parallel.For`。 |
| `RISK-007` | 高 | **寻路与射线工具全局静态可变状态并发爆炸**：`AStarFinder` 复用静态 `_open_list` 并原地写 `StaticGrid.m_nodes` / `MapRegion`；`RegionPathFinder` 复用实例临时波前列表并对 `MapRegion` 原地染色；`PathfinderTools` 复用静态 `_raycast_result`。 | `AStarFinder`、`RegionPathFinder`、`PathfinderTools` 反编译源码（见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#3-寻路与全局静态状态审计关键并发陷阱)） | **待架构隔离**：严禁直接把原版 `b5_checkPathMovement` 塞进并行循环；若并行化寻路，必须使用 Thread-Local 无共享缓冲与只读地形快照。 |
| `RISK-003` | 高 | **第三方 Harmony Mod 冲突与存档状态发散**：多线程改写核心循环极易与其他深度补丁 Mod 冲突，导致异常、闪退或性能失效。 | Steam 创意工坊 `WBThreads` 明确警告不建议与其他优化 Mod 同开；`RimThreaded` 普遍存在兼容性崩盘问题 | **设计级保护（待实现验证）**：启动期扫描目标方法的第三方 Prefix/Transpiler，发现冲突即自动降级主线程；运行期对每个并行子模块设置异常熔断器并保留单开关回退。 |
| `RISK-004` | 中 | **版权二进制文件或本机私有路径误提交 Git**：`game_refs/` 约 79 MB 且包含商业游戏与加载器 DLL。 | 本地 `game_refs/` 实际体积核验与仓库初始化状态 | **已缓解（持续检查）**：`.gitignore` 已屏蔽 `game_refs/` 与 `*.dll`/`*.pdb`；文档使用 `<WORLDBOX_STEAM_DIR>` 等占位符；每次提交前执行 `git status` 与路径扫描。 |
| `RISK-005` | 中 | **远端推送认证与实机热点数据缺口**：`origin` 远端已配置，但 WSL 尚未配置 GitHub SSH 公钥认证（暂无法推送）；且尚未取得真实大人口存档的运行时 Profiler 热点分布。 | `2026-12-31` SSH 连通探测返回 `Permission denied (publickey)`；`.NET 8 SDK` 与 `ilspycmd` 已安装（见 [MAP.md](MAP.md#4-本地开发工具链状态)） | **部分缓解（待认证与实机采样）**：写并行业务补丁前先用 v0.1 诊断取得 Top 3 热点；推送前须补齐 SSH 公钥或切换 HTTPS 认证。 |
| `RISK-006` | 低 | **小规模人口下多线程同步反噬（负优化）**：当实体数较少时，线程池调度与屏障同步开销可能高于计算本身。 | 并行计算通用规律与 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md) 评估 | **设计级保护（待基准测定）**：规划按实体/任务规模自适应阈值，低于阈值自动走主线程串行路径，并通过 A/B/A 压测标定阈值。 |
