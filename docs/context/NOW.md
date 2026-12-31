# NOW.md — 当前状态与下一步

> 最后更新：`2026-12-31`（对象：正式定名 `SmoothWorldBox` 开源、配置 `origin` 远端并起草 v0.1 技术方案）

## 当前目标

完成 `SmoothWorldBox v0.1` 技术方案评审、打通 GitHub 推送认证，并准备启动 **v0.1 白箱多核诊断 + 冲突自动降级 + 3 个低冲突调优试点** 的 C# 模组编码实现。

## 已核实进展

- **项目命名、开源与路线决策已确认**：正式定名 **SmoothWorldBox**（开源，仓库 `smooth-worldbox`，`DEC-006`）、确立**高 Mod 兼容性优先**路线（`DEC-004`）及用户态工具链授权（`DEC-005`），详见 [DECISIONS.md](DECISIONS.md)。
- **调研与反编译审计已完成**：见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md) 与 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
- **v0.1 技术实现方案草案已完成**：基于 NeoModLoader `BasicMod<T>` / `ModDeclare` 与原版 `Bench` 真实 API 编写，详见 [../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)。
- **开发工具链与本地 Git 配置已就绪**：用户态已安装 `.NET 8.0.428` 与 `ilspycmd 9.0.0.7889`（见 [MAP.md](MAP.md#4-本地开发工具链状态)）；仓库本地 `.git/config` 已配置提交身份与 `origin` 远端（SSH）。
- **代码 / 测试 / 安装 / 验收 / 发布状态**：均**尚未开始**。

## 阻塞与缺口

1. **WSL 缺少 GitHub SSH 公钥认证，暂未完成 `git push`**：`origin` 远端已配置且确认 GitHub 仓库存在，但当前 WSL 环境未配置 SSH 密钥（`Permission denied (publickey)`），因此既有提交**暂仅存本地，尚未推送至远端**（规则六要求见 [../../AGENTS.md](../../AGENTS.md#5-检查交付与-git-同步规则)）。
2. **待用户确认的小项**：开源许可证类型（推荐 `MIT`）、NML `GUID`（推荐 `smooth_worldbox`）与 [../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md) 方案审批。
3. **缺少实机运行时热点数据与精确 `Config.versionCodeText` 核验**：待 v0.1 编译部署后采集。

## 下一步

1. 完成 GitHub 认证（在 WSL 配置 SSH 密钥，或改为 HTTPS/Windows 侧 `git.exe` 推送）并执行 `git push -u origin main`。
2. 用户确认开源许可证、`GUID` 并批准 [../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)。
3. 创建 `src/SmoothWorldBox/` 工程并开始 v0.1 代码实现、构建与实机验证。

## 证据入口

- v0.1 技术实现方案：[../plans/V0_1_PLAN.md](../plans/V0_1_PLAN.md)
- 原版并行管线反编译审计：[../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)
- 调研与创新性评估：[../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md)
- 环境与版本映射：[MAP.md](MAP.md)
- 决策与待确认建议：[DECISIONS.md](DECISIONS.md)
- 风险与验证缺口：[RISKS.md](RISKS.md)
- 操作步骤与验证状态：[RUNBOOK.md](RUNBOOK.md)
