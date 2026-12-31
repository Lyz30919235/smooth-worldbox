# RISKS.md — 风险登记册与验证缺口

> 说明：仅记录有证据依据的风险、验证缺口及对应保护措施。随验证推进直接修订当前状态。

| 编号 | 级别 | 风险 / 缺口 | 证据来源 | 当前状态与保护措施 |
| :--- | :--- | :--- | :--- | :--- |
| `RISK-001` | 高 | **Unity 主线程 API 线程红线**：在子线程调用 `UnityEngine.*`（Transform、Sprite、Canvas、Audio 等）会导致 native crash 或内存损坏。 | Unity 官方架构约束及同类 Mod（`RimThreaded`、`Fast Track`）实践经验 | **待代码期约束**：所有并行子模块必须严格采用“只读快照并行计算 + 主线程 `applyParallelResults` / Command Buffer 统一提交”。 |
| `RISK-002` | 高 | **与 WorldBox `0.51.x` 原生并行机制发生嵌套并行或锁争用**：盲目在原版已并行的路径上叠加 `Parallel.For` 会造成线程风暴或死锁。 | 本地 `Assembly-CSharp.dll` 已确认存在 `ParallelJobsUpdater`、`ParallelChunks`、`lockRegionsForAStarSearch`、`get__is_parallel_enabled` 等符号（见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)） | **待反编译核验**：动工写并行补丁前，先精读原版并行边界、锁粒度与 `MaxDegreeOfParallelism` 配置，优先沿原生骨架扩展。 |
| `RISK-003` | 高 | **第三方 Harmony Mod 冲突与存档状态发散**：多线程改写核心循环极易与其他深度补丁 Mod 冲突，导致异常、闪退或性能失效。 | Steam 创意工坊 `WBThreads` 明确警告不建议与其他优化 Mod 同开；`RimThreaded` 普遍存在兼容性崩盘问题 | **设计级保护（待实现验证）**：启动期扫描目标方法的第三方 Prefix/Transpiler，发现冲突即自动降级主线程；运行期对每个并行子模块设置异常熔断器并保留单开关回退。 |
| `RISK-004` | 中 | **版权二进制文件或本机私有路径误提交 Git**：`game_refs/` 约 79 MB 且包含商业游戏与加载器 DLL。 | 本地 `game_refs/` 实际体积核验与仓库初始化状态 | **已缓解（持续检查）**：`.gitignore` 已屏蔽 `game_refs/` 与 `*.dll`/`*.pdb`；文档使用 `<WORLDBOX_STEAM_DIR>` 等占位符；每次提交前执行 `git status` 与路径扫描。 |
| `RISK-005` | 中 | **工具链与远端仓库缺失（验证缺口）**：尚未安装 `.NET SDK` / 反编译工具，尚未配置 Git 远端仓库；尚未取得任何实机 Profiler 热点数据。 | `2026-12-31` 本地环境核验（见 [MAP.md](MAP.md#4-本地开发工具链状态)） | **未解决**：在补齐工具链并完成首轮热点采样前，不凭猜测编写多线程业务补丁；本地提交后须在报告中注明尚未 `git push`。 |
| `RISK-006` | 低 | **小规模人口下多线程同步反噬（负优化）**：当实体数较少时，线程池调度与屏障同步开销可能高于计算本身。 | 并行计算通用规律与 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md) 评估 | **设计级保护（待基准测定）**：规划按实体/任务规模自适应阈值，低于阈值自动走主线程串行路径，并通过 A/B/A 压测标定阈值。 |
