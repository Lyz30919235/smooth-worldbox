# NOW.md — 当前状态与下一步

> 最后更新：`2027-01-01`（对象：完成 SmoothWorldBox v0.5 世界循环无损深挖、`diff=0` 严格等价验证、`buildings_components` 诚实淘汰、大/小人口多轮对照压测、4+1 冲突探针与 36 项配置 1:1 文档同步）

## 当前目标

完成 **SmoothWorldBox v0.5** 交付收口（文档同步、一致性/隐私/断链校验、Git 提交并推送至 GitHub `main`），并确保本地游戏已部署纯净可玩的 v0.5（同时完整保留第三方 `120FPS` Mod 共存）。

## 已核实进展

- **v0.5 世界循环无损加速（`WorldTick` 4 条留存核心子路径 + 默认关闭 `FramePacing`）已完成全流程实证闭环**：
  - 在全部 v0.4 默认模块开启态下运行白箱探针并完成定向反编译，落地 `actors_fill_visible`、`fav_switcher_scan`、`meta_history_collect`、`enemies_finder_fast` 4 条严格等价核心子路径与默认关闭的 `adaptive_fps_unlock`（详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#10-v05-世界循环无损深挖与诚实淘汰实证worldtick--framepacing)）；**诚实淘汰并彻底移除 `buildings_components`**（单路隔离两轮实测 `update_components +10.2% / +16.0%` 负优化）。
  - 严格坚持 **100% 模拟与字段等价** 与 1:1 子路径隔离（规避 `Actor.hasHouse()->checkHomeBuilding()` 副作用 `RISK-013`，对齐原版 `Alliance.countFamilies()` 求和口径），版本号升至 `0.5.0`。
  - 同步更新 [../USER_GUIDE.md](../USER_GUIDE.md) 与离线双语网页 `src/SmoothWorldBox/guide.html`（完整 1:1 注释全部 **36** 项配置）；离线 `dotnet build -c Release` 达成 **`0 Warning(s), 0 Error(s)`**。
- **冻结快照等价、大小人口多轮对照、4+1 冲突探针与 `120FPS` 共存验证**：
  - **严格等价探针（6 号存档冻结快照）**：`TEST_ACTORS_FILL_VISIBLE`（`parDelta=1, diff=0`）、`TEST_FAV_SWITCHER`（`itemParDelta=1, diff=0`）、`TEST_META_HISTORY`（`parDelta=1, rows=1424/1424, 81.841 -> 19.698ms [4.15x], diff=0`）、`TEST_ENEMIES_FINDER`（`tested=808, cacheHitOk=768, diff=0`）。
  - **单路隔离（6 号存档，各 2 轮，60 帧默认口径）**：`enemies_finder_fast`（`b3 -19.3% / -20.5%`）、`fav_switcher_scan`（`cac -38.4% / -39.8%`）、`actors_fill_visible`（`fv -13.5% / -19.8%`）、`meta_history_collect`（`hist -53.5% / -56.8%`，稳态单次 `6.168ms`）；`buildings_components`（`+10.2% / +16.0%`）已诚实淘汰。
  - **全默认 16 模块叠加（6 号存档，`7,091–7,642` 人口，`x5`，60 帧默认口径，3 轮）**：整帧 **`-28.3% / -21.2% / -22.8%`**（三轮均值 **`-24.1%` / `-7.94 ms`**，等效 **`30.4 → 40.1 FPS`，`+31.9%`**），P95 平均压降 **`14.5 ms`**；`MetaChain -47.7%`、`SimZones -72.3%`、`minimap -63.8%`、`layers -12.9%`、`qs -34.1%`、`fv -34.0%`、`cac -44.3%`、`b3 -19.9%`；全 16 默认模块 `Active`（23 处补丁）、`trips=0`、`Player.log` 零 SmoothWorldBox 异常/警告。
  - **小人口（`<500`，14 号存档，`11–43` 单位，`x5`，2 轮）**：稳定 `16.67 ms (60.0 FPS)` 零负优化，高阈值并行分支自动回退串行（`par=0`）。
  - **4+1 冲突探针与 `120FPS` 还原共存**：4 条核心新子路径合成冲突探针 **4/4** 精准单子路径降级为 `DegradedByConflict (patches=0)`；已完整还原第三方 `Mods/120FPS`，实机开启 `adaptive_fps_unlock` 时精准识别 `OneHundredTwentyFPS_NML` 并降级为 `DegradedByConflict (patches=0)`（含 `120FPS` 环境参考单轮：`32.09 / 25.66 / 31.28 ms`，`-19.0% / -6.03 ms`）。
- **前序基线完整保留**：v0.4（`RenderingPrep` 4 子路径）、v0.3（`sim_zones` 4 子路径 + 使用说明及浏览器跳转按钮）、v0.2（元对象脏检查链）与 v0.1（自适应并行调度与区域寻路缓存）全部叠加生效。

## 阻塞与缺口

1. **真实多第三方玩法 Mod 整合包待覆盖**：已完成全部核心子路径的合成冲突探针与 `120FPS` 共存验证，尚未在同时安装多个主流 `0.51.x` 玩法 Mod 的玩家整合包中做长时联调。
2. **超大规模（`>15,000` 人口）与高频跨国割地回放待补测**：已覆盖大人口（`~7,500`）与小人口（`<500`），超大规模存档仍待专项测试。
3. **浏览器唤起动作人工目视确认**：按钮创建与 `guide.html` 合法 `file://` URI 已核实，待玩家在游戏内配置面板亲自点击确认默认浏览器拉起体验。

## 下一步

1. 收集玩家真实多 Mod 整合包长时反馈与 `>15,000` 超大人口存档数据，按需评估后续调优方向。

## 证据入口

- 用户使用说明与全开关注释：[../USER_GUIDE.md](../USER_GUIDE.md)
- 原版并行管线与 v0.2/v0.3 实证审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
