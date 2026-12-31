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

- **状态**：**本地校验与提交已执行（`2026-12-31`）；`git push` 未执行（远端仓库尚未配置）**。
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

- **工具安装与定向反编译状态**：**已执行并验证（`2026-12-31`）** — 用户态安装 `.NET 8.0.428` 与 `ilspycmd 9.0.0.7889`（适配 .NET 8），已将 `Config`、`ParallelHelper`、`JobManagerBase`2、`BatchActors`、`BatchBuildings`、`DebugConfig`、`MapChunkManager`、`RegionPathFinder`、`AStarFinder`、`PathfinderTools`、`ActorManager`、`BuildingManager`、`MapBox` 等定向反编译至 `<SCRATCH_DIR>`（仓库外临时目录），审计结论见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
- **模组编译与部署状态**：**未执行（源码目录 `src/` 尚未建立）**。

```bash
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$DOTNET_ROOT/tools:$PATH"
# 按需定向反编译单个类型至仓库外临时目录（避免污染仓库）
ilspycmd -r game_refs/Managed -r game_refs/NML -r game_refs/NML/Assemblies \
  -t ParallelHelper game_refs/NML/Assembly-CSharp-Publicized.dll > "<SCRATCH_DIR>/ParallelHelper.cs"
```

- **后续编译与部署步骤（占位，待 `src/` 建立后补充）**：在 `src/` 建立引用 `game_refs/` 的类库项目并编译生成 Mod 程序集，再部署至 NeoModLoader 规范目录做实机加载测试。

## 流程 4：A/B/A 基准测试与稳定性浸泡测试（占位）

- **状态**：**未执行（需待 v0.1 白箱诊断模块落地）**。
- **验证指标设计**：详见 [../research/IDEA_AND_INNOVATION.md](../research/IDEA_AND_INNOVATION.md#4-价值验证方案)。
