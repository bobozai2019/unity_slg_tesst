# Repository Guidelines

## Product Target & Current Development Scope

The game targets a portrait-oriented WeChat Mini Game. For now, develop it as a mobile game: prioritize portrait layouts, touch controls, mobile screen adaptation, and gameplay in Unity. WeChat packaging, publishing, and platform SDK integration are deferred; they are not prerequisites for current gameplay development or validation.

## Project Structure & Module Organization

- `sanguo/` is the Unity project root; open this folder in Unity Hub.
- `sanguo/Assets/Game/Scenes/FourBiomesWorld.unity` is the only build scene, at index 0. The regional sources and `Benchmarks/BiomeQualityLab.unity` support terrain generation and comparison. Keep them outside the global build list. `Assets/Settings/` contains the URP configuration and template.
- `sanguo/Packages/` defines dependencies; `ProjectSettings/` contains shared Unity configuration.
- [四境连图](docs/project-overview/四境连图技术文档.md) covers the 80 terrain tiles, navigation and preview builds. See [四境本地战斗](docs/project-overview/四境本地战斗.md) for field orders and local battle testing.
- Runtime modules, editor tools, content, scenes and tests live under `sanguo/Assets/Game/`. Follow the artifact paths below.

## 美术与技术美术负责人

本项目所有美术和 TA 任务统一交给 [美术总监 art_director](.codex/agents/art_director.toml)。包括资产查找、位置与来源管理、视觉方案、生成制作、UI、动画、特效、模型、材质、渲染、烘焙、资源性能与迭代验收。无须用户点名。

- 主线程遇到上述工作时，委派一名 `art_director` 子代理负责该部分，传递原始要求、目标场景、参考、改动范围与验收目标。已有总监时沿用，等待结果并核对证据后统一答复。总监自身不重复委派。用户只问方案或查询时保持只读。
- 混合任务由主线程协调玩法与接口，总监负责其中的美术和 TA。约定文件归属，避免并发写同一资产或同时操作 Unity。纯玩法任务照常处理。
- 客户端无法选择自定义角色或无法委派时，由当前执行者直接读取同一角色说明，按[美术总监工作规范](docs/rules/美术总监.md)履职，并如实说明执行方式。

## 开发规范文档索引

按改动范围查阅 [开发规范总览](docs/rules/README.md)。新增内容沿用对应的代码入口、资源目录和验收方法。

- [部队与兵种](docs/rules/部队与兵种.md) — 部署、阵型、整队移动、新兵种接入和 HUD 槽位。
- [战斗与关卡](docs/rules/战斗与关卡.md) — 主图下令、接敌、战局切换与本地战斗测试。
- [地图制作与扩充](docs/rules/地图制作与扩充.md) — 地块坐标、地图源、编译、场景绑定、跨块验收和大图性能预算。
- [Unity 导航](docs/rules/Unity导航.md) — 全项目 NavMesh、原生烘焙缓存、跨层连接与一格代理绕行。
- [测试与验证](docs/rules/测试与验证.md) — 日常优先脚本回归，按改动范围选择快速、完整或性能采样。
- [美术与资源](docs/rules/美术与资源.md) — 源文件和运行资源落点、C8 记录、单位动作、物件足迹、图集与流式加载。

## Artifact Paths

All paths below are relative to the repository root. Use these destinations for new work; create folders as needed. Preserve existing references and examples in place unless a migration is explicitly required.

| Artifact | Required destination |
| --- | --- |
| Runtime C# code | `sanguo/Assets/Game/Runtime/<Module>/` (`Data`, `Simulation`, `Navigation`, `Presentation`, `Streaming`, `Platform`) |
| Editor C# code | `sanguo/Assets/Game/Editor/<Tool>/` |
| Game assets | `sanguo/Assets/Game/Content/Shared/` for reusable assets, `Content/Biomes/<Biome>/` for regional assets, and `Content/Definitions/` for configuration assets, all under `Assets/Game/` |
| Asset source files | `asset-sources/<Category>/` for editable originals and production inputs that Unity should not import; include provenance/license records alongside third-party sources |
| Game scenes | `sanguo/Assets/Game/Scenes/`; use `Scenes/Benchmarks/` for performance scenes |
| Documentation | `docs/` for current implemented design, business and technical documentation; `tasks/<feature-or-milestone>/` for plans, goals, execution records and retained verification evidence |
| Test code and fixtures | `sanguo/Assets/Game/Tests/EditMode/` and `Tests/PlayMode/`, with test-only scenes and fixtures under `Tests/Fixtures/` |
| Test outputs | `artifacts/tests/<yyyyMMdd-HHmmss>-<task>/` for result XML, logs, screenshots, recordings, and performance reports |
| Optional player builds | `artifacts/builds/<platform>/`; packaging remains deferred |
| Temporary artifacts | `.tmp/<task>/` for scratch scripts, intermediate exports, and disposable downloads |

Keep runtime code out of test/editor folders. Store production game assets in `sanguo/Assets/Game/`. Keep generated builds and per-run test outputs outside Unity's `Assets/` tree and exclude `artifacts/` and `.tmp/` from version control. Store durable findings in `docs/` and essential verification records in `tasks/`. Use a separate output directory per test run. Apply the cleanup rules below to current outputs and superseded runs of the same workflow.

## 任务完结与清理

每次任务完结时，按[任务结项规范](docs/rules/任务结项.md)主动整理整段对话涉及的内容，无需用户另行提醒。

1. 回顾本次对话的需求、变更、最终决定、验证结果和所有相关产物，包括中途生成、下载、修改以及沿用的文件。按正式内容、历史记录、待回收项分类。
2. 从 `artifacts/`、`task/`、`tasks/` 和 `.tmp/` 迁出正式内容。游戏正式资产归入 `sanguo/Assets/Game/`，按上表区分资源、场景和测试夹具。项目级可复用脚本放 `tools/<模块>/`。同步更新引用并验证 Unity 工程可在没有历史输出的情况下运行和重建。任务目录只保留计划、历史和验收记录。
3. 所有删除操作统一移入系统回收站，包含日常清理、结项清理和迁移后的冗余副本。禁止永久删除或清空回收站。无法安全回收时保留原件，记录路径和原因。
4. 迁移和清理后，逐项对照实际落地的功能、文件位置和验证结果，补全[项目业务文档](docs/project-overview/项目业务文档.md)和[项目技术文档](docs/project-overview/项目技术文档.md)正文。同步修正过时内容、索引和验收记录。仅更新任务记录、专题页或链接不能替代两份主文档的核对与补全。

- 每轮构建、验证或发布结束即处理本轮废弃输出。结项时逐一复查仓库根 `artifacts/tests/`、`artifacts/builds/` 和其他子项，覆盖同用途历史版本。按[结项规范](docs/rules/任务结项.md)先归档关键证据并验证链接，再回收已确认无用的产物，最后复扫并报告各目录的回收数、剩余项及保留原因。只检查 `.tmp/` 不算完成。
- 用户限定只改流程、只读盘点或禁止删除时，按限定范围执行，不移动或回收现有产物，不委派其他工具代删。
- 同一用途默认只保留最新验证版本及一个确有需要的回退版本；保留当前交付的 `release`、正在运行或仍被实际使用的文件。源码、美术源文件、许可证、场景备份和关键验收记录不属于可随意删除的中间产物。
- 验证证据优先保留结果摘要、XML、必要日志、哈希和少量关键截图；避免持续生成全量逐帧截图和重复轨迹。确需留存的大型原始证据应压缩归档，复核后清理重复副本。
- 删除前列出已确认的绝对路径，核对目录边界、运行进程和目录链接；不得因删除链接而误删另一磁盘的目标。清理范围已获用户授权时，不重复询问相同范围。
- 移入回收站遇到普通文件访问或 CLI 交互权限问题时，委派本机 Claude Code CLI 按同一份 Markdown 清单执行回收，并独立核对结果。委派同样禁止永久删除、扩大范围或绕过明确的安全拒绝。被占用的文件保留并登记，不强退用户游戏或编辑器。
- 核对原路径及回收站记录，登记实际回收项、跳过或失败项、实际释放空间和剩余空间。移入回收站的文件大小不得计为已释放空间。

## 部队级移动与寻路（2026-11-12 新规则）

- 正式寻路统一经 `SurfaceNavigator` 使用 Unity NavMesh，覆盖四境连图、系统城与本地战斗。
- 每支部队只使用一个直径为一逻辑格的导航与碰撞代理；当前一格为1，代理半径0.5。地图障碍、关闭城门、导航层及其他部队代理约束该代理。
- 存活成员只按同一部队锚点、朝向和阵型偏移同步更新位置；成员模型允许重叠或超出代理范围穿模，不参与移动碰撞和寻路。
- 正式移动链路禁止逐兵放行、单列收拢、回入口重组、逐兵清场或个人路径；部队经过门洞、楼梯和跨层连接时仍整体同步移动。
- 停止和改目标作用于整队；门内停止保留一格占位，关闭城门须等待该部队代理离开。阵亡成员保留死亡位置和原有生命周期。
- 路径预览、提交和出生合法性统一按部队代理判断；保持同格预览复用、目标格变化重算、无效目标红色反馈。
- 旧逐成员不穿模/排队/清场验收被本规则替代，必须逐项更新相关测试和诊断，不能以旧测试总数证明新规则正确。

## Unity 工具优先级

- 操作 Unity 编辑器、检查场景与资源、执行 C#、编译、测试和构建时，优先使用官方 Unity CLI（`unity`）。从 `sanguo/` 目录调用或显式指定项目，操作前确认目标实例。第三方 `unity-mcp` 命令属于 MCP 备用路径。
- 仅当 CLI 不可用、缺少所需能力或现有脚本依赖 MCP 且没有等效 CLI 入口时，才对该步骤使用 Unity MCP，并简述原因。编译错误和测试失败按原结果处理。若提交后断连，先核实原任务状态，避免重复提交。

## Build, Test, and Development Commands

Use Unity **6000.4.0f1** as recorded in `sanguo/ProjectSettings/ProjectVersion.txt`. Open `sanguo/` in Unity Hub. Open `Assets/Game/Scenes/FourBiomesWorld.unity` and enter Play Mode. **Sanguo > Battle > Local Battle Test** starts the local battle in the same scene.

With the project open, run the following from the repository root.

```powershell
unity status --project-path "$PWD/sanguo"
unity command console status --project-path "$PWD/sanguo"
unity command test run --mode editor --filter Sanguo.Tests.MainSceneTests --project-path "$PWD/sanguo"
python -B tools/art/asset_lookup.py --check
```

See [测试与验证](docs/rules/测试与验证.md) for complete test runs and [四境连图](docs/project-overview/四境连图技术文档.md) for streamed content and preview builds.

## Coding Style & Naming Conventions

For new C# code, use four-space indentation, braces on separate lines, PascalCase types and methods, and camelCase parameters and local variables. Match component filenames to class names. Keep simulation, navigation, presentation, and platform code in their respective proposed modules. Place UnityEditor-dependent code in editor-only folders or assemblies. No repository formatter or lint configuration is present.

## Testing Guidelines

测试优先使用官方 Unity CLI。在 `sanguo/` 下核对实例和编译状态。导航与地图改动运行四境 EditMode 和 PlayMode 测试，包含单格代理、系统城、坡道和跨区移动。编辑器已关闭时可在仓库根使用 `tools/four_biomes_local_battle/regression.ps1`。性能与资源调度改动单独采样，前台性能需实际聚焦。

Unity Test Framework 1.6.0 is installed and the project suite is in the designated EditMode/PlayMode directories; no coverage threshold is configured. Add NUnit tests there with appropriate test assembly definitions. Name files `<Feature>Tests.cs` and methods by scenario and expected result. Cover data contracts and deterministic logic in EditMode, scene behavior in PlayMode. For visual changes, record manual checks and screenshots in the designated test output directory; distinguish editor checks from WeChat device measurements.

## Commit & Pull Request Guidelines

No Git metadata is available to verify historical conventions. Use imperative subjects, such as `Add navigation surface validation`. Keep changes focused. PR descriptions should explain behavior, link tasks, list validation, and include screenshots for visual changes.

## Asset & Configuration Hygiene

Preserve asset `.meta` files and GUIDs; move assets through Unity. Exclude generated `Library/`, `Temp/`, `Logs/`, `UserSettings/`, and IDE files from commits. Commit intentional package and project-setting changes together. Treat concept images and example JSON as production references requiring implementation and validation.

<!-- myaitool-hub-start -->
## Shared myaitool hub

Shared skills, knowledge, MCP, and Godot addon management docs:
`D:/AIprogram/myaitool/docs/hub-management.md`

MCP server layout, distribution, security, and verification docs:
`D:/AIprogram/myaitool/docs/mcp-management.md`
<!-- myaitool-hub-end -->
