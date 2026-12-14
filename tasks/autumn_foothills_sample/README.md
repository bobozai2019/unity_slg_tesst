# 秋野地表样板

用 Unity 6000.4.0f1 打开 `sanguo/`，在 9:16 Game 视图查看 [AutumnFoothills](../../sanguo/Assets/Game/Scenes/AutumnFoothills.unity)。扩建版覆盖 132×192 Unity 世界单位，保留草原、土路和浅溪，加入岩壁台地、秋林和关堡。

- 在 [地表材质](../../sanguo/Assets/Game/Content/Biomes/AutumnFoothills/Foothills.mat) 调黄草、绿草、浅土、岩面和溪水颜色。
- [样板生成器](../../sanguo/Assets/Game/Editor/MapTools/AutumnFoothillsBuilder.cs) 的 `Weights` 决定分布。控制图为线性 RGBA，其中 R 控制绿草，G 控制道路和裸土岸线，B 控制岩面，A 存景物投影。溪水边界由 Shader 和地形共用的曲线参数决定。
- 改好生成参数后，从 `Sanguo > Map Workshop > Create Autumn Foothills Sample` 重建。重建会覆盖本样板的生成内容，材质手动调色也会重置。
- 用同一竖屏镜头检查黄绿过渡、土路两侧、山脚到崖壁以及溪边。进到近处检查草簇接地、路面残草和色带边缘。

本场景用于美术验证。溪水由地表 Shader 按曲线覆盖表现，行军、导航和真机性能待后续验证。当前实现见[秋野地表技术方案](../../docs/project-overview/秋野地表技术方案.md)。

## 首版验证

Unity 6000.4.0f1、D3D11。批处理构建成功，关闭编辑器后重新打开保存的场景，得到 [540×960 竖屏截图](../../artifacts/tests/20261210-154537-autumn-foothills-final/portrait.png)。画面边缘由地形填满，土路可以从画面下缘连续读到远端，山顶与平原共用草土色，岩面和溪床可区分。再次运行生成器成功，地形、草簇网格和控制图的文件哈希一致，场景继续引用原网格 GUID。

[重建日志](../../artifacts/tests/20261210-154537-autumn-foothills-final/rebuild.log) · [重新打开后的截图日志](../../artifacts/tests/20261210-154537-autumn-foothills-final/capture-reopen.log)

## 浏览器预览

用鼠标左键或单指按住地表拖动，松开后镜头停在当前位置。镜头在样板范围内移动。

当前 [Tailnet 地址](http://100.102.125.4:18736/) 转发到 [本机 18739 端口](http://127.0.0.1:18739/)。服务停止后，可以从仓库根目录重启。更新 `autumn-active-build.txt` 中的构建目录名即可切换预览版本。

```powershell
python tools/web/serve_preview.py artifacts/builds/web/20261210-205832-autumn-splat-sizing --port 18739 --active-build-file artifacts/builds/web/autumn-active-build.txt
```

扩建版验收留档包括 [出生视野](../../artifacts/tests/20261210-180738-autumn-foothills-expanded/large-map-spawn.png)、[连续拖动后的视野](../../artifacts/tests/20261210-180738-autumn-foothills-expanded/large-map-drag-3.png) 和 [浏览器输入验证结果](../../artifacts/tests/20261210-180738-autumn-foothills-expanded/input-verification.json)。

## 地表细节迭代

用手摆草斑引导黄绿过渡，给路面加断续压痕，将草簇、花和碎砾集中到路肩、草斑及坡脚。主丘改用有转折的轮廓和较陡的岩面切换。可对照 [同机位 Unity 渲染](../../artifacts/tests/20261210-182307-autumn-ground-detail/ground-v3.png) 与 [浏览器验证](../../artifacts/tests/20261210-182307-autumn-ground-detail/input-verification.json)。参考图仍有更细的硬岩断面、短草明暗和树脚投影，留在下一轮画面校准。

岩壁版在坡面补了相连的硬面岩块，并从树冠、关堡和岩体实际网格烘焙地表投影。查看 [同机位复拍](../../artifacts/tests/20261210-182956-autumn-ground-rock/refined-portrait.png) 和 [浏览器实测](../../artifacts/tests/20261210-182956-autumn-ground-rock/input-verification.json)。

手绘材质版新增 512×512 可平铺细节图。竖屏常用机位保留大片低对比度地表，提高草斑和路肩的细节可读性。Shader 保留原黄绿和道路权重，以两组世界坐标混合笔触，路心使用较弱的细节强度。原始素材、生成提示词、处理脚本和两个版本的哈希见[素材记录](../../asset-sources/Terrain/AutumnFoothills/MeadowSurfaceInk-record.json)。查看 [Unity 实景](../../artifacts/tests/20261210-183549-autumn-painted-surface/painted-terrain.png) 与 [Tailnet 浏览器实测](../../artifacts/tests/20261210-183549-autumn-painted-surface/input-verification.json)。

## 地表细节验收

| 示例图中的地表线索 | 独立场景的对照结果 |
| --- | --- |
| 大块暖黄空地，橄榄色聚在林缘和草簇周围 | [默认竖屏](../../artifacts/tests/20261210-184042-autumn-litter-scree/final-portrait.png)可辨黄绿分区，显眼的植物集中在局部，空地保留低对比度手绘笔触 |
| 浅色土路与草地之间有断续路肩、碎屑和残草 | [林缘近景](../../artifacts/tests/20261210-184042-autumn-litter-scree/woodland-close.png)能顺着浅土路辨认方向，碎屑集中在边沿，路心有留白 |
| 崖顶有硬边，岩块到山脚逐渐变为小碎石并和草土混合 | [坡脚近景](../../artifacts/tests/20261210-184042-autumn-litter-scree/scree-close.png)可见岩面、块石、碎石、短草四级过渡 |
| 树影有方向，林下地面有深浅和低矮植物 | [林缘近景](../../artifacts/tests/20261210-184042-autumn-litter-scree/woodland-close.png)可见与树冠对应的投影、局部落叶和林下叶丛 |

扩建地图仍按 132×192 Unity 世界单位展示。近景验证图在编辑器中临时缩小正交范围，独立场景和网页继续使用原竖屏视距。地表效果使用原创纹理与几何。建筑模型和树冠造型沿用样板，微信真机性能另测。

[WebGL 构建日志](../../artifacts/tests/20261210-184042-autumn-litter-scree/final-web.log) · [Tailscale 浏览器验证](../../artifacts/tests/20261210-184042-autumn-litter-scree/input-verification.json)

## 细碎石 Splat 对照

路肩、坡脚和地表散摆小石按半径 0.20 Unity 单位划分。更大的石块继续用低模。细石的亮面与接地暗部写入现有 `GroundDressing` 的 B/A 通道，R/G 仍负责碎石覆盖与落叶。纹理由 768² 增为 1024²，RGBA32 原始像素数据增加 1.75 MiB，Shader 继续采样同一张图。

Unity 生成日志记录 800 颗小石烘焙。含碎石的 `AutumnLowCover` 和 `MeadowDetails` 网格合计从 66,366 降至 54,081 三角面，保留草、落叶和大块石网格。该差值属于两张资产的几何统计。微信真机帧耗另测。

同机位对照 [原坡脚](../../artifacts/tests/20261210-184042-autumn-litter-scree/scree-close.png) 和 [烘焙后坡脚](../../artifacts/tests/20261210-191928-autumn-splat-pebbles/scree-close.png)。补充 [烘焙后林缘与路肩](../../artifacts/tests/20261210-191928-autumn-splat-pebbles/woodland-close.png) 与 [浏览器验证](../../artifacts/tests/20261210-191928-autumn-splat-pebbles/input-verification.json)。

## Splat 尺寸对照

以两张 1024×1024 RGBA32 权重图为基准，逐张测试 256×384、384×512、512×512、512×768、768×768，保留同机位[单张对照数据](../../artifacts/tests/20261210-205832-autumn-splat-sizing/sweep-metrics.json)。`GroundWeights` 采用 384×512，避免 256×384 下的明显阴影软化。`GroundDressing` 采用 512×768，减少更小尺寸带来的碎石亮边弱化。两张贴图的无 Mipmap 原始数据合计从 8 MiB 降到 2.25 MiB，节省 71.875%。手绘细节图仍为 512×512。

溪岸使用与地形一致的连续曲线，避免低分辨率权重产生更明显的岸线台阶。查看 [默认视野](../../artifacts/tests/20261210-205832-autumn-splat-sizing/final-portrait.png)、[溪岸](../../artifacts/tests/20261210-205832-autumn-splat-sizing/creek-close.png)、[两张图同时缩小后的截图差异](../../artifacts/tests/20261210-205832-autumn-splat-sizing/combined-metrics.json)和 [Tailnet 浏览器实测](../../artifacts/tests/20261210-205832-autumn-splat-sizing/input-verification.json)。
