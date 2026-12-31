# WorldBox 多核模组：竞品拆解、思路拓展与创新性评估

> 核验与撰写日期：`2026-12-31`
> 证据范围：公开网页检索（Steam 创意工坊、GitHub、社区资料）+ 本地 Steam `Assembly-CSharp.dll`（BuildID `19962337`）符号级只读扫描。**注意**：尚未反编译方法体，也未进行实机 Profiler 采样。

---

## 1. 最接近现有工作的深度拆解

### 1.1 WorldBox 生态内相关项目

| 项目 / 平台 | 核心思路与具体做法 | 适用场景 | 已知局限与不足 |
| :--- | :--- | :--- | :--- |
| **WBThreads - performance optimizing**<br>（Steam 创意工坊，作者：哈次捏米库，目标 `v0.51.2`，依赖 NeoModLoader） | 先消除原版每帧重复的冗余计算，再将可安全并行的子任务分发至多核 CPU，实现**局部多线程并行**；不修改游戏本体文件与存档。 | 原版为主、大地图高人口下的 FPS/TPS 与加载提速。 | 仍为 **Beta** 且仅重点测过原版；**闭源黑盒**，无公开性能剖析/加速比面板；作者明确提示**不建议与其他优化 Mod 混用**，也缺乏逐模块冲突自动降级或异常熔断说明。 |
| **OptimizeClaw · 性能钳**<br>（GitHub: `2678369588/OptimizeClaw`，Steam 创意工坊，NML + Harmony） | **单线程减负 + 工程化观测**：对屏幕外空闲 AI 错峰节流（保护战斗/交互/国王/收藏单位）、动态调整 `random_tick_skips`、限频名牌/小地图（10Hz）/FMOD 音频轮询；内置 19 子系统 Stopwatch Profiler、A/B/A 自动化基准（含 1.5s 预热剔除）与 SaveGuard（拦截压测写盘）。 | 需要低风险提速（报告约 `15%–17.9%` `ms/tick` 降幅）且想排查卡顿来源的整合包/原版玩家。 | 明确**不是多线程模组**，受限于主线程天花板；当 B 阶段世界发生大规模死亡时，A2 阶段世界变轻会带来基准偏差；Profiler 主要面向单线程耗时，缺少多核并行度/屏障等待指标。 |
| **Worldfall Performance Booster**<br>（Steam 创意工坊，NML） | 针对 3D 模组 Worldfall 的特定瓶颈：地形纹理分块上传、地图未变时跳过道路重建、收紧 `FrameBudget`/`SlicedStep`、Mono 增量 GC 切片平滑卡顿、战斗 LOD 与浮空文字限流。 | 运行 Worldfall 等重渲染/重 UI 模组的场景。 | 优化目标偏渲染上传与 GC 切片，不解决原版核心模拟 CPU 单核上限问题。 |
| **Optime**<br>（Steam 创意工坊 / GameBanana，作者：Apex） | 轻量实验性 QoL 与性能小工具合集（帧率调整、FPS 计数、投射物相关微调）。 | 轻量调试与体验调整。 | 无系统化多核调度或严谨基准验证框架。 |
| **worldbox-suite**<br>（GitHub: `Naftaliro/worldbox-suite`） | 配套桌面工具与大型模组集，包含超大地图自适应节流与防卡死降速保护思路。 | 超大地图与扩展玩法场景。 | 属于综合性大套装，非专注底层并行调度与白箱诊断。 |
| **NeoModLoader / worldbox-distillation**<br>（GitHub: `WorldBoxOpenMods/ModLoader`、`peigu666/worldbox-distillation`） | 前者为 `0.51.+` 事实标准加载器（内置 Harmony、Mono.Cecil、Roslyn 等）；后者为 `0.51.2` 本地 API/逆向知识库工具。 | 所有现代 WorldBox Mod 开发基础设施。 | 非优化模组本身，但为本项目提供关键底座。 |

### 1.2 原版 `0.51.x` 内置并行骨架（一手符号证据）

对本地 `Assembly-CSharp.dll` 进行符号级只读扫描后，发现原版**并非完全没有多线程骨架**，已存在两阶段批处理与并行更新相关类及成员：

- **批处理与作业管理**：`JobManagerBase`、`JobManagerActors`、`JobManagerBuildings`、`Batch`、`BatchActors`、`BatchBuildings`、`BaseSystemManager`、`SimSystemManager`、`AddJobManagerSkips`、`debugJobManager`、`getJobManager`。
- **并行更新与结果提交**：`ParallelJobsUpdater`、`ParallelHelper`、`ParallelChunks`、`ParallelOptions`、`ParallelLoopResult`、`get__is_parallel_enabled`、`jobs_parallel`、`parallel_jobs_updater`、`parallel_chunk_manager`、`parallel_options`、`set_MaxDegreeOfParallelism`、`updateBaseJobsParallel`、`updateJobsParallel`、`updateParallelChecks`、`precalculateRenderDataParallel`、`l_parallel_update_sprites`、`canParallelSetColoredSprite`、`applyParallelResults`、`clearParallelResults`、`clearParallelSprites`、`parallelDirtyUnitsCheck`。
- **寻路与锁**：`AStarFinder`、`AStarParam`、`PathFinder`、`PathFinderResult`、`RegionPathFinder`、`lockRegionsForAStarSearch`。
- **关键缺失**：`Managed/` 中**不存在** `Unity.Burst`、`Unity.Jobs`、`Unity.Collections` 包，说明原版使用的是托管层 .NET 并行原语（如 `Parallel.For` / `ParallelOptions`），而非 Unity Burst/ECS 体系。

> **审计更新（`2026-12-31`）**：已完成上述核心类的定向反编译审计，查明了原版已并行与仍串行的精确清单、寻路静态状态陷阱及高 Mod 兼容性分级，详见 [VANILLA_PARALLEL_AUDIT.md](VANILLA_PARALLEL_AUDIT.md)（实机运行时 Profiler 采样仍待 v0.1 开展）。

### 1.3 同类 Unity C# 模拟游戏的经典开源架构参考

| 项目（游戏） | 仓库 | 核心架构路线 | 可借鉴点 / 反面教材 |
| :--- | :--- | :--- | :--- |
| **RimThreaded**（环世界） | `https://github.com/cseelhoff/RimThreaded` | **激进全量多线程**：用 Harmony 接管核心 Tick 循环，自建线程池并发跑实体更新与寻路，并补大量锁与线程安全集合。 | 理论多核上限最高；但竞态、死锁极难根治，与第三方 Mod 兼容性几乎崩盘——说明“无保护全量接管主循环”工程风险极高。 |
| **Fast Track**（缺氧） | `https://github.com/peterhaneve/ONIMods` | **渐进式混合架构**：先做热点剖析，把纯计算/可隔离的子系统（如寻路预处理、网格快照）异步多线程化，辅以零分配与缓存优化。 | **最值得借鉴**：可逐模块开关回退，稳定性与生态兼容性兼顾。 |
| **Performance Fish + Prepatcher**（环世界） | `https://github.com/bbradson/Performance-Fish`<br>`https://github.com/Zetrith/Prepatcher` | **极致单核微优化 + 加载前 IL 重写**：通过 `Mono.Cecil` 在加载前改造类结构（塞缓存字段等），绕开 Harmony 热路径 Hook 开销。 | NML 自带 `Mono.Cecil.dll`，后续若遇到热路径注入开销过高或需要线程局部缓冲字段时可借鉴。 |
| **Oni Moono**（缺氧） | `https://github.com/tigin-backwards/oni-moono` | **运行时替换**：迁移离开老旧 Unity Mono 到 .NET CoreCLR。 | 收益潜力大但工程与维护门槛极高，仅作远期视野，不作为首期 Mod 目标。 |

---

## 2. 创新性评估与重合度诚实分析

### 2.1 诚实判重：哪些地方与现有工作高度重合？

1. **与 `WBThreads` 的重合点**：在**顶层目标**（面向 WorldBox `0.51.x` + NeoModLoader，不改存档与游戏本体，利用多核提升大人口 FPS/TPS）上高度重合。如果只是再做一个“闭源、黑盒、不兼容其他优化 Mod 的局部多线程补丁”，那确实没有实质性创新价值。
2. **与 `OptimizeClaw` 的重合点**：在**工程方法论**（用内置 Profiler 找瓶颈、用 A/B/A 自动化基准测试和 SaveGuard 护航验证收益）上部分重合。如果只做单线程 AI/UI 节流，也没有必要重造 `OptimizeClaw`。

### 2.2 真正的差异、新增价值与推进方向

结合上述竞品局限与本地 `Assembly-CSharp.dll` 一手发现，本项目可以通过以下**四个彼此扣合的差异点**重新组织问题，形成清晰且可验证的新增价值：

1. **顺应原版并行管线（Native-Aligned Parallelism），而非外挂黑盒线程池**
   - 原版 `0.51.x` 已经搭建了 `JobManagerBase` / `BatchActors` / `ParallelJobsUpdater` + `applyParallelResults` 的两阶段架构。我们推进的方式是：**先审计原版已并行边界、默认阈值与锁瓶颈（如 `lockRegionsForAStarSearch`、`ParallelOptions.MaxDegreeOfParallelism`）**，然后把仍滞留在主线程的纯计算热点接入原生两阶段模式，而不是盲目套娃 `Parallel.For` 导致线程争用。
2. **白箱多核可观测性 + 逐模块异常熔断（White-Box + Fault-Isolated）**
   - 弥补 `WBThreads` 闭源黑盒、出问题只能整包卸掉的痛点，也补足 `OptimizeClaw` 偏单线程视角的盲区：把每个子系统的 **主线程耗时 / Worker 并行耗时 / 屏障等待 / 有效加速比** 直观暴露出来；任何并行子模块一旦抛出线程异常或越界，立即**自动熔断回退到主线程原版路径**并记录归因，保住存档与游玩连续性。
3. **生态兼容性优先：Harmony 冲突自动探测与动态降级**
   - 正面攻克 `WBThreads` 与 `RimThreaded` 的最大软肋：在启动/加载期检查目标原版方法是否被其他 Mod 注册了高侵入性 Prefix/Transpiler；一旦命中冲突，**仅对该子系统自动降级为主线程执行**，并在 UI 中明确提示冲突 Mod ID 与方法名，让多核优化有机会与大型玩法 Mod 共存，甚至与单线程节流类 Mod 形成互补。
4. **负载自适应调度 + 零分配并行缓冲**
   - 小人口时不强开多线程（规避调度/同步开销反超计算收益），依据实体规模和帧时间动态调整并行度；利用 NML 已自带的 `System.Buffers` / `System.Numerics.Vectors` 复用并行缓冲数组，压低 Mono GC 尖峰。

**一句话总结新增价值**：我们不是在和 `WBThreads` 比谁“再塞进几个 `Parallel.For`”，也不是在复制 `OptimizeClaw` 的单线程节流，而是构建一套**与 WorldBox `0.51.x` 原生并行管线对齐、多核白箱可诊断、能自动探测 Mod 冲突并逐模块熔断回退**的多核优化框架，把“实验性黑盒加速”推进到“可量化、可归因、可共存的工程级多核底座”。

### 2.3 若后续反编译发现重合或收益不足，如何调整？

如果在下一阶段反编译后发现某些预设子系统**原版已充分并行**或**受锁串行化导致并行收益微弱**，绝不强行为了“多核”制造负优化，而是按证据转向：
- **解除原版并行锁瓶颈**：拆分/细化全局锁（如排查 `lockRegionsForAStarSearch`）或用只读空间快照替代锁读；
- **异步长任务队列化**：将寻路/视野/领地评估等非每帧强一致任务改为“后台 Worker 异步算 + 下一帧主线程 FIFO 回写”；
- **前置数据布局优化 + 批量并行查询**：减少对象引用跳转后再做分块 SIMD/并行计算。

---

## 3. 创意演进路线（分阶段）

1. **Phase 0（当前 → 下一轮）**：基础文档建档、本地参考程序集就位、配置 `.NET SDK` 与反编译工具，精读原版 `JobManagerBase`、`JobManagerActors`、`BatchActors`、`ParallelJobsUpdater`、`ParallelChunks`、`AStarFinder` 实现。
2. **Phase 1（v0.1 白箱诊断版）**：只读多核 Profiler（主线程/Worker/屏障耗时 + 关键模拟指标）+ 原版原生并行参数观测/对照 + 固定人口条件下的 A/B/A 基准器（修复世界人口大幅变化导致的基准偏差），定位吃掉最多帧时间的 Top 3 热点。
3. **Phase 2（v0.2 首个安全并行子系统试点）**：仅选 Top 3 中**最纯计算、最少 Unity API 依赖、最高预期收益**的 1 个子系统，完整打通“快照并行 → 主线程提交 → 异常熔断 → Harmony 冲突自检”闭环并完成实测验证。
4. **Phase 3（v0.3 扩展与生态兼容矩阵）**：按实测收益逐个接入其余热点、引入人口规模自适应并行度与零分配缓冲，并开展常见 Mod 联合加载兼容性测试。

---

## 4. 价值验证方案

为避免主观体感误判，每个差异化宣称都对应可执行的验证办法：

| 待验证价值 | 具体验证方法 | 达标/淘汰判据 |
| :--- | :--- | :--- |
| **原生管线对齐的真实性能收益** | 固定大人口/大规模会战测试存档，关闭自动存档与随机灾难，执行 A1（原版）→ B（开启本模块）→ A2（恢复原版）测试（剔除过渡帧，**同时记录并校正人口/实体数变化**）。 | 对比 `ms/tick`、P95/P99 帧时间、多核 CPU 利用率与有效加速比；若某子系统在多次复测中无稳定正向收益（或仅高核数才略好），默认关闭或淘汰。 |
| **白箱诊断准确性** | 对比关闭/开启本模组 Profiler 时的开销，核验分项耗时之和与总帧时间的吻合度。 | Profiler 自身开销可控（不显著扭曲基线），且能准确识别并定位人为注入的慢热点。 |
| **异常熔断与模拟稳定性** | ① 30 分钟以上高倍速挂机浸泡测试；② 在测试构建中人为向并行 Worker 注入异常；③ 对比同种子/同存档开与关并行后的核心统计指标（人口、城市数、战争状态等）趋势。 | 正常挂机 `Player.log` 零新增错误；注入异常后仅该子模块自动回退主线程、游戏不崩溃且面板给出明确归因；模拟指标无明显异常发散。 |
| **Harmony 冲突自动降级与生态共存** | 构造测试补丁 Mod（及联合加载 `OptimizeClaw`、典型玩法 Mod）对目标原版方法施加 Prefix/Transpiler 后启动游戏。 | 探测器能准确识别冲突方法与来源 Mod ID 并自动降级主线程，不引发崩溃或静音失效；无冲突子模块仍正常并行。 |
| **小规模人口无负优化** | 在低/中/高不同人口档位存档上分别测开启自适应阈值前后的帧时间。 | 低人口档位自动走主线程，帧时间不劣于原版。 |
