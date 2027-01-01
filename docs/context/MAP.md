# MAP.md — 目录、版本与部署位置映射

> 核验日期：`2026-12-31`；核验对象：本项目根目录、本地 Steam WorldBox 安装目录及 `game_refs/`。
> 说明：本文档不记录任何个人设备私有路径或 Steam 账号 ID，统一使用占位符 `<WORLDBOX_STEAM_DIR>` 与 `<STEAM_WORKSHOP_DIR>`。

## 1. 仓库目录结构

| 路径 | 职责 | Git 跟踪 | 状态 |
| :--- | :--- | :--- | :--- |
| `AGENTS.md` | 长期规则、读写规范、验证与 Git 同步规则 | 是 | 已建立 |
| `PROJECT_INDEX.md` | 项目定位与条件路由索引 | 是 | 已建立 |
| `README.md` | 项目用途、状态与入门入口 | 是 | 已建立 |
| `.gitignore` | 隔离 `game_refs/`、构建产物、二进制与日志 | 是 | 已建立 |
| `docs/context/` | 当前状态、映射、操作手册、决策、风险与历史索引 | 是 | 已建立 |
| `docs/research/` | 竞品拆解、原版并行机制证据与创新性评估 | 是 | 已建立 |
| `docs/plans/` | 分阶段技术实现方案草案（如 v0.1 方案） | 是 | 已建立 |
| `docs/USER_GUIDE.md` | 面向玩家的完整使用说明、全部 36 项开关/参数注释与推荐预设 | 是 | 已建立（v0.5） |
| `game_refs/` | 从本地 Steam 复制的只读参考程序集（版权文件，严禁上传） | **否（已忽略）** | 已同步 |
| `src/` | C# 模组源码目录（`src/SmoothWorldBox/`，含 `Code/`、`Locales/`、`guide.html`、`mod.json`、`default_config.json` 与 `.csproj`） | 是 | 已建立（v0.5） |
| `scripts/` | 辅助脚本（如 `package_mod.sh` 生成含 `guide.html` 的 NML 源码加载布局） | 是 | 已建立 |

## 2. 目标环境与版本映射（已核实项 / 待核实项）

| 对象 | 核验值 | 来源与范围 | 状态 |
| :--- | :--- | :--- | :--- |
| 游戏名称 / Steam AppID | `WorldBox - God Simulator` / `1206560` | 本地 `appmanifest_1206560.acf` | 已核实（`2026-12-31`） |
| Steam BuildID | `19962337` | 本地 `appmanifest_1206560.acf` | 已核实（`2026-12-31`） |
| 游戏精确小版本号 | **`0.51.2`**（已从实机 `Player.log` `Ver 0.51.2 0.51.2` 核实） | 本地 `Player.log` 与 `globalgamemanagers` | 已核实（`2026-12-31`） |
| Unity 引擎版本 | `2022.3.60f1`（Mono 运行时） | `worldbox_Data/globalgamemanagers` | 已核实（`2026-12-31`） |
| NeoModLoader 版本 | `1.2.0.1`（`0.51.+`）；实机运行时 commit `2162ee77045826e73e2f8fc4967043a0e390159f`（静态旧缓存 `NML/commit` 为 `02266fe8185d940c4065185de0a117c18975cf09`） | 本地模组目录与 `Player.log`（启动时自动重新解压新依赖） | 已核实（`2026-12-31`） |
| 关键游戏 Managed DLL | `Assembly-CSharp.dll`（含 `.pdb`）、`Assembly-CSharp-firstpass.dll`（含 `.pdb`）、`UnityEngine.CoreModule.dll`、`Unity.Mathematics.dll` | `game_refs/Managed/`（共 164 个文件） | 已核实（`2026-12-31`） |
| Unity Burst / Jobs / Collections 包 | **未发现独立 DLL** | 本地 `Managed/` 文件列表筛选 | 已核实（`2026-12-31`） |
| 关键 NML 文件与依赖 | `NeoModLoader.dll`（含 `.pdb`）、`Assembly-CSharp-Publicized.dll`、`NeoModLoader.xml`、`commit`；`Assemblies/`（23 个 DLL，含 `0Harmony.dll`、`Mono.Cecil.dll`、`Mono.Cecil.Pdb.dll`、`MonoMod.RuntimeDetour.dll`、`MonoMod.Utils.dll`、`Microsoft.CodeAnalysis.CSharp.dll`、`System.Buffers.dll`、`System.Collections.Immutable.dll`、`System.Memory.dll`、`System.Numerics.Vectors.dll`、`System.Runtime.CompilerServices.Unsafe.dll`、`System.Threading.Tasks.Extensions.dll`、`YamlDotNet.dll`） | `game_refs/NML/` | 已核实（`2026-12-31`） |

## 3. 本地参考与部署映射

| 来源（占位符路径） | 目标位置 | 用途 |
| :--- | :--- | :--- |
| `<WORLDBOX_STEAM_DIR>/worldbox_Data/Managed/*.dll` 及主 `.pdb` | `game_refs/Managed/` | 编译引用与基线符号分析 |
| `<WORLDBOX_STEAM_DIR>/worldbox_Data/StreamingAssets/mods/NeoModLoader.{dll,pdb}` | `game_refs/NML/` | 加载器 API 引用 |
| `<WORLDBOX_STEAM_DIR>/worldbox_Data/StreamingAssets/mods/NML/Assembly-CSharp-Publicized.dll` 及 `commit` | `game_refs/NML/` | 公开化反编译与补丁开发引用 |
| `<WORLDBOX_STEAM_DIR>/worldbox_Data/StreamingAssets/mods/NML/Assemblies/*.dll` | `game_refs/NML/Assemblies/` | Harmony、Mono.Cecil、System.Buffers 等编译依赖 |
| `<STEAM_WORKSHOP_DIR>/1206560/3080294469/NeoModLoader.xml` | `game_refs/NML/NeoModLoader.xml` | NeoModLoader XML 文档注释 |
| 部署目标（实机已核实） | `<WORLDBOX_STEAM_DIR>/Mods/SmoothWorldBox/`（编译缓存 `NML/CompiledMods/SMOOTH_WORLDBOX.dll`） | `NeoModLoader.constants.Paths.ModsPath` 及实机 `Player.log` | 已核实（`2026-12-31`） |

## 4. 本地开发工具链状态

| 工具 | 当前状态（`2026-12-31`） |
| :--- | :--- |
| `git` | 已安装 |
| `python3` | 已安装 |
| `dotnet` SDK | **已安装**（`8.0.428`，位于 `$HOME/.dotnet`） |
| `ilspycmd` | **已安装**（`9.0.0.7889`，位于 `$HOME/.dotnet/tools`，运行需 `DOTNET_ROOT="$HOME/.dotnet"`） |
| `mono` / `monodis` / `gh` | **未安装** |
| Git 提交身份与远端 | 仓库本地 `.git/config` 已配置提交身份与 `origin` 远端（项目 `smooth-worldbox`）；已通过 Windows 侧 HTTPS 凭据推送 `main`（详见 [NOW.md](NOW.md)） |

## 5. 原版并行相关符号索引

原版并行管线（`JobManagerBase`、`BatchActors`、`BatchBuildings`、`MapChunkManager`、`AStarFinder`、`RegionPathFinder` 等）的完整反编译实证与高 Mod 兼容性分级，权威来源见 [../research/VANILLA_PARALLEL_AUDIT.md](../research/VANILLA_PARALLEL_AUDIT.md)。
