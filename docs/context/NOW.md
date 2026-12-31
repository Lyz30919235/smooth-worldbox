# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：完成 SmoothWorldBox v0.3 空间索引无损深挖、全开关注释使用说明与配置面板浏览器按钮、多档位真机压测与 4/4 合成冲突探针闭环）

## 当前目标

完成 **SmoothWorldBox v0.3** 交付收口（文档同步、隐私与链接检查、Git 提交并推送至 GitHub `main`），并确保本地游戏已部署纯净可玩的 v0.3 版本。

## 已核实进展

- **v0.3 白箱探针与空间索引无损加速已完成全流程实证闭环**：
  - 白箱探针实证 `CityManager.update`（`1.17 ms/帧`）纯统计段占比低、`updateCityStatus` 每帧仅 `1.61` 个脏城市且含非线程安全随机遍历、近半耗时为高冲突 AI 逻辑，诚实决定不在 v0.3 硬做 `cities` 并行（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#8-v03-定向反编译审计白箱探针与多轮实测sim_zones-无损深挖与-cities-实证评估)）。
  - 坚持 **100% 严格模拟等价**（保留原版 `0.1s` 触发频率、不做任何有损节流），将 `sim_zones` 拆分为 4 条完全独立、1:1 配置开关、各自独立做 `HarmonyGuard` 目标+伴随方法扫描与熔断降级的子路径：`sim_zones_buildings`（脏区块建筑空间索引）、`sim_zones_units`（区块模分区无锁并行单位索引，避开 `Kingdom.isEnemy` 静态缓存竞态）、`sim_zones_clear`（格子与区块容器并行清理）、`sim_zones_islands`（岛屿单位并行预解析与有序提交）。版本号升至 `0.3.0`。
  - 新增项目使用说明 [../USER_GUIDE.md](../USER_GUIDE.md) 与随 Mod 打包的离线中英双语网页 `src/SmoothWorldBox/guide.html`（注释全部 19 个配置项、冲突状态与推荐预设），并在 NML 模组配置面板（`ModConfigureWindow`，通过 `ConfigGuideButton` 仅对 SmoothWorldBox 配置页顶部挂载）及 F10 诊断窗口底部添加一键调用系统浏览器打开使用说明页面的按钮。
  - 离线 `dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **6 号大人口存档（`Plemonora`，`7,194–7,692` 人口 / `22,521–24,262` 建筑，`x5`，只读 + SaveGuard）真机压测**：
  - **4 条子路径单路径隔离（各 2 轮）**：`sim_zones_buildings`（`checkBuildings -96.5% / -85.4%`）、`sim_zones_units`（`checkUnits -71.4% / -73.1%`，P95 降 `8.1–9.2 ms`）、`sim_zones_clear`（`clear_tiles -76.4% / -75.9%`、`clear_chunks` 稳态 `-74.1%`）、`sim_zones_islands`（`islands.recalcActors -51.9% / -53.6%`），全部稳定正向收益、全部留存。
  - **全默认模块叠加（3 轮）**：`sim_zones` 均摊耗时 **`-72.8% / -71.7% / -73.0%`**（均值 **`-72.5%` / `-1.645 ms/帧`**），`MetaChain` **`-43.3% / -48.3% / -49.3%`**（均值 **`-47.0%` / `-2.771 ms/帧`**），整帧均值 **`-20.4% / -7.2% / -9.6%`**（三轮均值 **`-12.4%` / `-4.22 ms`**），P95 尖刺下降 **`6.2–12.7 ms`（均值 `-9.1 ms`）**，全模组 12 处补丁 `trips=0`。
- **小人口（`<500`）防负优化回归（14 号存档，`x5`，2 轮，`9–46` 单位 / `1,859–2,287` 建筑）**：
  - 帧时间稳定 `16.67 ms (60.0 FPS)`（`0.0% / -0.1%`），全部并行阈值保护自动回退原版串行（`par=0`），`adaptive_parallel`（`actors -48.1% / -19.0%`）与 `sim_zones_buildings`（`-74.7% / -74.1%`）仍持续产生正收益。
- **实机合成冲突探针、逐元素等价性与配置面板按钮 UI 验证**：
  - 4/4 独立验证：`sim_zones_buildings` / `sim_zones_units` / `sim_zones_clear` / `sim_zones_islands` 任一路径遇外部补丁时，**仅该单条子路径**精准降级为 `DegradedByConflict (patches=0, trips=0)`，其余 7 个启用的模块保持 `Active`。
  - **逐元素等价与并发加固实证**：在冻结的 6 号存档（`7,979` 单位 / `24,149` 建筑 / `1,024` 区块）上完成原版 vs SmoothWorldBox v0.3 全量输出逐元素比对（并行全清路径与脏区块串行快路径均实现 `diff=0`）；修复 `SimZonesBuildingsPilot` 并行分支误在工作线程调用 `Docks.hasOceanTiles()` 的隐患并实机验证 13 次调用 `offMainThread=0`；修复 `SimZonesClearPilot` 在多树木低人口地图下误触发 `clearChunkObjects(false)` 并行的阈值判断；复审后 6 号存档纯净回归压测达成 `SimZones -75.1%`、整帧 `-17.0%`、`trips=0`。
  - **配置面板跨 Mod 切换实机验证**：完整验证 `打开 SmoothWorldBox 配置（active=True, sibling=0, tipShowOnClick=False, fontSynced=True）→ 关闭（active=False）→ 打开第三方配置（active=False）→ 关闭 → 再次打开 SmoothWorldBox 配置（active=True）`，`GuideLauncher.TryGetGuidePath` 成功定位随 Mod 打包的 `guide.html` 并具备 `Process.Start` 异常回退保护，`Player.log` 零 SmoothWorldBox 异常。

## 阻塞与缺口

1. **真实多第三方 Mod 组合待覆盖**：已完成 v0.2 + v0.3 全部核心子路径的合成冲突探针验证，尚未在同时安装多个主流 0.51.x 玩法 Mod 的真实玩家整合包中做长时联调。
2. **超大规模（`>15,000` 人口）与高频跨国割地回放待补测**：已覆盖大人口（`~7,500`）与小人口（`<500`），超大规模存档及大规模战争城池易主高频帧仍待专项测试。
3. **浏览器唤起动作人工目视确认**：已实机自动化验证按钮创建、可见性、标签文本与 `guide.html` 合法 `file://` URI 解析，但为避免无头测试弹出窗口未在自动化脚本中触发真实 `Application.OpenURL` 点击跳转（待玩家在游戏内配置面板亲自点一次确认默认浏览器拉起体验）。

## 下一步

1. 若演进 v0.4：重点评估主线程预热 + 线程局部只读索敌的 **`b3_findEnemyTarget`（`~1.2–1.4 ms`）**，并扩展真实多玩法 Mod 整合包联调。

## 证据入口

- 用户使用说明与全开关注释：[../USER_GUIDE.md](../USER_GUIDE.md)
- 原版并行管线与 v0.2/v0.3 实证审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
