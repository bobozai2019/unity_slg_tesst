# 四境连图工程清理记录

2026-12-12 完成。按用户后续授权永久删除清单内的旧项目内容。1,778 项原路径均不存在，包含 39,073 个文件，逻辑大小 16,190,922,145 字节（15.08 GiB）。跳过 0 项，遗留 0 项。未改回收站设置，未清空回收站。

## 范围与执行

- 用户所说的“四镜”按工程内的四境连图 FourBiomesWorld 处理。工程目录、程序集、菜单仍沿用 sanguo 名称。玩家城、系统城、高地、整队行军、本地战斗、单境制作输入、画质实验场、四境历史验收和四个预览版本继续保留。没有改动工程外的玩家存档、编辑器设置和其他项目。
- 清理旧攻城、十城、旧世界地图和样板，连同无关代码、测试、配置、美术源稿、发布包、旧文档和中间产物。完整范围见[原路径及分类](回收清单.md)、[冻结的逐项清单](清单.json)、[操作前预检](预检.md)和[暂存路径与自建临时目录](执行范围.md)。
- 暂存后重新检查路径、进程、文件标识、大小与数量。整批递归删除命令受到系统限制，实际逐个移除了 16 个已失效的目录链接，再按核对清单逐文件删除，确认目录已空才移除。未跟随 C 盘链接。另清理本次隔离测试和文档修改产生的 5,846 个临时文件，未计入旧文件数。临时目录也已移除。
- D 盘在[清单文件删除时段](../../artifacts/tests/20261212-185130-four-biomes-cleanup/content-removed.json)可用空间增加 15.12 GiB。计入临时副本清理等同期变化，删除开始至结束增加 15.68 GiB。自首次操作前快照算起净增 11.48 GiB，结束核验时余 36.68 GiB。同期有其他构建、测试活动，磁盘整体变化和清单逻辑大小分开统计。详见[删除结果](../../artifacts/tests/20261212-185130-four-biomes-cleanup/removed.json)。
- [回收站复查](../../artifacts/tests/20261212-185130-four-biomes-cleanup/bin-audit.json)确认原 81 条记录名称的 SHA-256 与操作前相同。另新增 9 条四境测试记录，来自 19:01 和 19:07 两轮截图，均不属于本清单。本次永久删除未送入回收站。

## 保留工程与入口

- [业务文档](../../docs/project-overview/项目业务文档.md)已同步主地图、独立战斗、操作范围和本地存档。[技术文档](../../docs/project-overview/项目技术文档.md)已同步构建、资源依赖、工具和回归结果。工程为 [sanguo](../../sanguo/)，构建列表仅启用 [FourBiomesWorld](../../sanguo/Assets/Game/Scenes/FourBiomesWorld.unity)。可用[启动玩家城](../../启动玩家城.bat)打开本机预览。
- 移除旧地图命令、原生验证程序集及旧世界清单依赖。保留关卡共用的导航和四境自身区域连接。冻结清单中的 172 个 C# 文件均在，核对时保留全部 11 个四境场景和 2,218 个 Content 主文件。同期的界面和美术修改继续保留。
- 地貌和镜头检查迁至 [tools/four_biomes_world](../../tools/four_biomes_world/)，战斗导入、回归和采样迁至 [tools/four_biomes_local_battle](../../tools/four_biomes_local_battle/)，色板对照迁至 [tools/art](../../tools/art/)。预览使用 [tools/web](../../tools/web/)。[验证入口](../../docs/rules/测试与验证.md)已同步。

## 核验结果

| 复查 | 实测 |
| --- | --- |
| [Unity 编译](../../artifacts/tests/20261212-185130-four-biomes-cleanup/compile.json)与[删除后依赖](../../artifacts/tests/20261212-185130-four-biomes-cleanup/after-dependencies.json) | Unity 6000.4.0f1 编译成功。11 个场景加 160 个预制体，1,784 个工程内依赖均存在，删除前后相同 |
| [静态引用](../../artifacts/tests/20261212-185130-four-biomes-cleanup/references.json)与[美术台账](../../artifacts/tests/20261212-185130-four-biomes-cleanup/asset-check.txt) | 已移除的 3,111 个 GUID 未在保留资源和配置中检出。3 份台账、123 条记录、10 项哈希校验通过 |
| [地块](../../artifacts/tests/20261212-185130-four-biomes-cleanup/seams.json)与[预览包](../../artifacts/tests/20261212-185130-four-biomes-cleanup/web-check.txt) | 80 块地形，142 条接缝，18 条跨区域边界。预览版 20261212-163335 的 81 个包哈希通过。未重打包或在手机上复测 |
| [首轮完整测试](../../artifacts/tests/20261212-185130-four-biomes-cleanup/results.json) | 371 项通过 368 项。EditMode 336/338，PlayMode 32/33。唯一场景、主图、本地战斗、行军测试通过 |
| [高地草片裁切复测](../../artifacts/tests/20261212-185130-four-biomes-cleanup/art-retest.json) | 同期着色器与测试更新后对应单项通过。未将单项结果算成整套重跑 |
| [编队复测](../../artifacts/tests/20261212-185130-four-biomes-cleanup/formation-retest.json)与[清理前隔离对照](../../artifacts/tests/20261212-185130-four-biomes-cleanup/baseline.xml) | 复测 46/48。清理前运行时代码加原测试在独立工程运行 25/27。27 个同名用例结果逐一一致 |

仍失败的两项是 `FormationInterruptionTests.ReroutingAnIntrudingFootBackOutsideReleasesWithoutCentreTransition` 和 `FormationReplanTests.ReplacementDuringAlternateGateTransitUsesNewGoalImmediately`。前者在进入门洞的断言处期望 true，实际为 false。后者报告 Unity NavMesh 未采样到终点。清理前已能复现，两项断言和相关玩法均保留。

[后续复扫与回收站核对](二次清理.md)包含旧单兵用例替换及后续测试结果。
