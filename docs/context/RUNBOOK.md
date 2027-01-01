# RUNBOOK.md — 操作步骤与验证手册

> 说明：文档中的命令**不构成自动执行授权**。每项流程均明确标注当前是否已执行及验证范围。

## 前置条件

- 已安装 Steam 版 WorldBox `0.51.x` 与 NeoModLoader `1.2.0.1`。
- 已安装 `git`、`python3`、`.NET 8 SDK`（`$HOME/.dotnet`）与 `ilspycmd 9.0.0.7889`（`$HOME/.dotnet/tools`，需设置 `DOTNET_ROOT="$HOME/.dotnet"`，见 [MAP.md](MAP.md#4-本地开发工具链状态)）。

## 流程 1：从本地 Steam 同步参考程序集到 `game_refs/`

- **状态**：**已执行并验证（`2026-12-31`）** — 同步后 `game_refs/Managed/` 164 个文件、`game_refs/NML/` 根目录 5 个文件、`game_refs/NML/Assemblies/` 23 个文件，合计约 79 MB；`git status` 确认未跟踪 `game_refs/`。
- **操作步骤**：

```bash
export WORLDBOX_STEAM_DIR="<替换为本机 Steam WorldBox 目录>"
export NML_WS_DIR="<替换为本机 Steam Workshop 1206560/3080294469 目录>"

mkdir -p game_refs/Managed game_refs/NML/Assemblies

cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/Managed/"*.dll game_refs/Managed/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/Managed/Assembly-CSharp.pdb" game_refs/Managed/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/Managed/Assembly-CSharp-firstpass.pdb" game_refs/Managed/

cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/StreamingAssets/mods/NeoModLoader.dll" game_refs/NML/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/StreamingAssets/mods/NeoModLoader.pdb" game_refs/NML/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/StreamingAssets/mods/NML/Assembly-CSharp-Publicized.dll" game_refs/NML/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/StreamingAssets/mods/NML/commit" game_refs/NML/
cp -u "$WORLDBOX_STEAM_DIR/worldbox_Data/StreamingAssets/mods/NML/Assemblies/"*.dll game_refs/NML/Assemblies/
[ -f "$NML_WS_DIR/NeoModLoader.xml" ] && cp -u "$NML_WS_DIR/NeoModLoader.xml" game_refs/NML/
```

- **验证方式**：检查 `git status --short` 不出现 `game_refs/` 或任何 `*.dll` / `*.pdb`。

## 流程 2：文档检查、Git 提交与远端推送

- **状态**：**已执行并推送（`2026-12-31`）** — WSL 侧无 SSH 密钥，通过 Windows 侧已授权 `git.exe` 非交互 HTTPS 推送至 `smooth-worldbox` `main` 分支成功（WSL `git push` 仍需按需配 SSH 密钥）。
- **提交前必查**：
  1. 确认未暂存 `game_refs/` 或二进制文件：`git status --short`。
  2. 确认新增/修改文档中无个人设备私有路径（用户名路径、本地挂载盘符路径、Steam userdata ID）及秘密信息。
  3. 确认改动文档中的项目内相对链接均可解析。
- **提交与推送命令**：

```bash
git add <本次变更的受控文件>
git commit -m "<简洁清晰的中文或英文提交说明>"
git push origin main   # 仅在已配置 origin 远端后执行
```

## 流程 3：定向反编译原版并行管线与编译模组

- **工具安装与定向反编译状态**：**已执行并验证（`2026-12-31`）** — 用户态安装 `.NET 8.0.428` 与 `ilspycmd 9.0.0.7889`（适配 .NET 8），已将原版并行管线与元对象脏检查链（`MapBox`、`CityManager`、`WildKingdomsManager`、`KingdomManager`、`ActorManager`、`BuildingManager`、`City`、`Kingdom`、`Building`、`TileZone`、`Actor`、`EnemiesFinder` 等）定向反编译至 `<SCRATCH_DIR>`（仓库外临时目录），审计结论见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
- **模组离线编译与打包状态**：**已执行并验证（`2027-01-01`，v0.5）** — `dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release` **0 Warning(s), 0 Error(s)**；`scripts/package_mod.sh` 打包结构（含离线说明页 `guide.html`）核验通过。
- **实机部署与游戏内加载状态**：**已执行 v0.5 实机加载、`diff=0` 等价核验、大小人口多轮压测、4+1 冲突探针与 `120FPS` 共存验证（`2027-01-01`）** — 已部署至 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox`，全部 16 个默认启用模块（共 23 处补丁）均正常挂载，`Player.log` 零 SmoothWorldBox 异常、零熔断；4+1 组 v0.5 冲突探针实测验证单子路径精准降级为 `DegradedByConflict (patches=0)`。

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$DOTNET_ROOT/tools:$PATH"
# 1) 按需定向反编译单个类型至仓库外临时目录（避免污染仓库）
ilspycmd -r game_refs/Managed -r game_refs/NML -r game_refs/NML/Assemblies \
  -t ParallelHelper game_refs/NML/Assembly-CSharp-Publicized.dll > "<SCRATCH_DIR>/ParallelHelper.cs"

# 2) 离线构建 Release（直接引用 game_refs/ 的 Unity Mono BCL）
dotnet build src/SmoothWorldBox/SmoothWorldBox.csproj -c Release

# 3) 打包为 NeoModLoader 源码加载目录（可传目标路径部署至游戏 Mods 目录）
bash scripts/package_mod.sh "<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox"
```

## 流程 4：只读自动 A/B/A 基准测试（`autorun_benchmark.json`）

- **状态**：**已执行并验证（`2027-01-01`，v0.5 全量压测 + 4+1 冲突探针）** — 在 6 号大人口存档（`Plemonora`，`7,091–7,684` 人口，`x5`）完成 5 条候选子路径单路隔离（各 2 轮，诚实淘汰 `buildings_components`）与全默认 16 模块叠加（3 轮，60 帧默认口径）及 1 轮含 `120FPS` 共存验证，并在 14 号小人口存档（`<500` 人口，`x5`）完成 2 轮防负优化回归，全程禁用自动存档（SaveGuard），未修改原存档。
- **触发方式**：在 `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox/` 投放一次性 `autorun_benchmark.json` 后启动游戏（模组启动时自动将其重命名为 `autorun_benchmark.last.json` 解除武装，不影响后续正常游玩；支持 `rounds` 及全部 18 个模块的独立布尔覆盖开关）：

```json
{"label":"v05_combined","slot":6,"speed":5,"rounds":3,"warmupSeconds":1.5,"measureSeconds":8.0,"enableAdaptiveParallel":true,"enableChunkBatches":false,"enableRegionPathCache":true,"enableMetaDirtyBuildings":true,"enableMetaUnitsAndHouses":true,"enableSimZonesBuildings":true,"enableSimZonesUnits":true,"enableSimZonesClear":true,"enableSimZonesIslands":true,"enableMapEdgesRedraw":true,"enableMapUnitLayer":true,"enableQsFamilyIcons":true,"enableQsFavoriteItems":true,"enableActorsFillVisible":true,"enableFavSwitcherScan":true,"enableMetaHistory":true,"enableEnemiesFinderFast":true,"enableAdaptiveFps":false,"quitAfter":true,"outputFileName":"last_benchmark_report.txt"}
```

- **验证指标与实测基线**：详见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md#10-v05-世界循环无损深挖与诚实淘汰实证worldtick--framepacing) 与 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md#4-价值验证方案)。
