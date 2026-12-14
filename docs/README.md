# 当前项目文档

[手机 Web 无级缩放与闲时下载验收](../tasks/four_biomes_world/缩放刷新验收.md) · 2026-12-14 用户验收通过。

**玩家城和兵种原创资产**　[逐项替换清单](../tasks/replace_competitor_assets/竞品资产替换清单.md) · [美术实装和截图](../tasks/replace_competitor_assets/验收/美术实现与验收.md)

**四境地表 1.10**　[坡路与树冠实拍](../artifacts/tests/20261214-044252-ground-rework/review.html) · [返工验收](../tasks/art_director/四境地表质感整改/验收/2026-12-14返工验收.md) · [全量对照](../artifacts/tests/20261214-044252-ground-rework/index.html) · [上轮问题](../tasks/art_director/四境地表质感整改/验收/2026-12-14复验.md)

**GM 调试中心**　[入口和常用操作](project-overview/项目业务文档.md#gm-调试中心) · [系统接入和构建](project-overview/项目技术文档.md#gm-调试系统) · [配置表与扩展样例](rules/GM调试系统.md)

**四境地表正式版**　[手机私网试玩记录（已下线）](../tasks/hex_city/验收/手机试玩发布.md) ·　[14 机位前后对照](../artifacts/tests/20261213-084941-landscape/index.html) · [植被密度](../artifacts/tests/20261213-084941-landscape/density.svg) · [二、三期验收](../tasks/art_director/四境地表质感整改/验收/验收记录.md#二期) · [回退清单](../artifacts/tests/20261213-080033-g23-audit/Rollback.md)

**地表纹理选样**　[现用五图与 40 张新稿](../tasks/art_director/地表纹理选样/all.png) · [离线拖动对比](../tasks/art_director/地表纹理选样/index.html) · [取景和对照结论](../tasks/art_director/地表纹理选样/README.md) · [三期质感整改计划](../tasks/art_director/四境地表质感整改/总纲.md) · [一期八机位实拍](../artifacts/tests/20261213-072644-g1-audit/index.html)

**四境地表材质**　[五张灰度源图](../asset-sources/Terrain/FourBiomesWorld/GroundNoise/README.md) · [雪沙交界验收](项目美术指导.md#雪沙交界与纹理辨识) · [分块与概览重烘](project-overview/四境连图技术文档.md#重建入口) · [两版对照记录](../tasks/art_director/四境地表材质两版验收.md)

**四境美术规格 1.6**　[三轮实拍对照](../tasks/art_director/四境三轮对照.html) · [南坡入口](项目美术指导.md#南坡入口树冠) · [溪谷远树](项目美术指导.md#溪谷远树与林带密度) · [指令层级](项目美术指导.md#路径和落点的显示顺序) · [专项验收](../tasks/art_director/美术规格三轮迭代.md)

**规格 1.2 与 1.3**　[高地与底栏改前改后对照](../tasks/art_director/四境双轮对照.html) · [底栏布局与触控](项目美术指导.md#底栏布局与触控) · [两轮实装验收](../tasks/art_director/美术规格双轮迭代.md)

**四境美术盘点**　[打开可筛选的资产总表](art/four-biomes.html) · [清点结果、来源限制与改进顺序](art/四境资产盘点.md)。可按地块查看木本、地被、包体及文件引用，按筛选结果导出 CSV。

**四境系统城与高地**　[四种轮廓与行军验收](../tasks/hex_city/验收/四城轮廓与行军.md) · [系统城扩容与内城建造](../tasks/hex_city/验收/系统城扩容与内城建造.md) · [同机位拖动对比](../tasks/frontier_look/index.html) · [建模、贴图和导出](../asset-sources/Terrain/FourBiomesWorld/Frontier/README.md) · [场景尺寸与验收](项目美术指导.md#城墙城门与高地)

**美术与 TA 负责人**　[美术总监工作规范](rules/美术总监.md)说明怎样提需求、查找原稿和运行版本、制作样件、优化及验收。[资产查询](rules/美术总监.md#如何查找和核验)

**美术制作入口**　[四境连图美术指导](项目美术指导.md)汇总色板、地表、模型、城池、部队、界面和交付要求。[市政厅替换样件](项目美术指导.md#市政厅替换样件) · [高地草簇切边复查](项目美术指导.md#高地草簇切边复查) · [按改动选检查项](项目美术指导.md#按改动选检查项) · [可复制的制作单](项目美术指导.md#可复制的制作单)

主场景为 [FourBiomesWorld.unity](../sanguo/Assets/Game/Scenes/FourBiomesWorld.unity)，是全局构建列表中唯一的场景。进入 Play 即可拖动两支蓝队行军与接敌，也可[用固定端口试玩地图](../启动玩家城.bat)或[临时预览主场景](../开始主场景.cmd)。独立压测使用 **Sanguo > Battle > Local Battle Test**。

- [任务结项规范](rules/任务结项.md) — 正式游戏资产归入 `sanguo/`，逐轮回收废弃输出，结项复查 `artifacts/` 并核对保留理由。

- [开发规范](rules/README.md) — 部队、战斗、地图扩充与资源制作的现行规则和扩展步骤。
- [项目业务文档](project-overview/项目业务文档.md)：当前玩法、产品范围和已知边界。
- [项目技术文档](project-overview/项目技术文档.md)：当前实现、架构和运行方式。
- [秋野地表技术方案](project-overview/秋野地表技术方案.md) — 独立地表样板的地形生成、Splat、碎石烘焙和尺寸验证。
- [四境双城与自然山坡](project-overview/项目业务文档.md#四境连图玩家城) — 在 Unity 主场景验证[山顶行军](../tasks/hex_city/验收/山顶可达性.md)。[本地 BAT](../启动玩家城.bat) 已包含山顶修复。手机 190055 版早于本次山顶修复。[手机试玩与复测](../tasks/hex_city/验收/手机试玩发布.md) · [玩家城操作](四地貌玩家城.md) · [导航与高程](project-overview/四境连图技术文档.md#双城导航和跨区) · [结项记录](../tasks/hex_city/执行状态.md#双城与自然坡道结项)
- [四境连图](project-overview/四境连图技术文档.md) — 正式地图的均衡画质、低多边形林木、贴地碎石、地貌接壤、分块加载及全图 LOD。
- [地图画质对照](project-overview/项目业务文档.md#地图画质对照) — [启动独立样板](../启动地图画质对照.cmd)，切换地貌和画质，调节 3D 低多边形林木、贴地碎石等细节，同机位测量开销。[重建方法](project-overview/项目技术文档.md#地图画质样板)
- [四境本地战斗](project-overview/四境本地战斗.md) — [启动独立战斗预览](../开始本地战斗.cmd)、整队移动、部队齐射和 [2 至 14800 人压测与布局验证](project-overview/四境本地战斗.md#桌面与手机预览)。
- [Unity 导航](rules/Unity导航.md)：四境单格代理、跨区连接、城门权限和高地路径。
- [测试与验证](rules/测试与验证.md)：优先脚本回归，按改动范围选择快速、完整或性能验证。


计划、未来目标、历史方案、执行记录和验证证据统一保存在 [tasks](../tasks/README.md)。历史材料以对应日期的状态为准；如与当前实现或根目录 AGENTS.md 冲突，以当前实现和现行规则为准。
