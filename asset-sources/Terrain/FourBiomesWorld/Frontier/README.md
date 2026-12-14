# 四境系统城与双坡高地

## 三座地域城

[霜岭城](Regions/Snow.blend)、[赤砂城](Regions/Dune.blend)、[青篁城](Regions/Grove.blend) 各有独立的 Blender 工程、FBX 和 1024² 图集。霜岭城与青篁城 r2、赤砂城 r3 按[配置](../../../../sanguo/Assets/Game/Content/Definitions/SystemCity/Frontier.json)的不同外角点建造城墙、墙道和楼梯，重烘庭院、内墙与外缘投影。[俯视对照](../../../../artifacts/tests/20261213-054318-city-shapes/FourCities.png) · [首轮样件退回](../../../../tasks/art_director/地域系统城样件退回.md)。三份 FBX 仅含 `Citadel`、`Door`，`Terrace` 只保留在边关城。导入资产都在 [FourBiomesFrontier](../../../../sanguo/Assets/Game/Content/Shared/Frontier/Resources/FourBiomesFrontier/) 下。配置中 `regionalCities[].art` 对应表中键和文件名前缀。选择条件及复查画面见[美术指导](../../../../docs/项目美术指导.md#三座地域系统城)。

| 参数键 | 主要轮廓与颜色 | 城体三角数 | 门扇三角数 |
| --- | --- | ---: | ---: |
| Snow | 四角方城，深蓝陡顶、积雪压檐、暖窗、三层主阁 | 9,328 | 420 |
| Dune | 削角八边形城，八座圆垛塔、双平顶门楼、铜青穹顶、八角花砖 | 12,892 | 420 |
| Grove | 梯形山寨，木柱八角亭、长挑檐、双层攒尖主阁、环路草庭 | 11,947 | 420 |

**赤砂城 r3**　圆塔顶部的压顶环和内侧铺地共享边界。地形投影会逐顶点改变高度，避免浅色、深色两片盖面叠放后冒出异色三角。

**几何约定**　`outer` 的模板点从西南角开始逆时针排列，南门居中在第 0 边。每条边沿内法线平移 √3，取相邻直线交点构造内墙。`stairSide` 为东梯所在边，从该内边中点沿切向加 `stairShift` 得梯顶，沿内法线 5.6 得梯脚。西梯对称。城墙高度 4，门洞宽 2.4，梯宽 2。所有平面数值进入主图时乘 2。导出前查墙顶各角、双梯四端、门柱和门扇中线。导入后运行规格校验，按 [SystemCityGeometry](../../../../sanguo/Assets/Game/Runtime/Data/SystemCityGeometry.cs) 中的通行面逐点比对。改角点或梯道时同时更新 `Regions/C8.json` 的 `layouts`，重建受影响的 FBX 和贴图。

从仓库根运行下列命令，将末尾的 `Snow` 换成 `Dune` 或 `Grove` 可单独重建对应城。分别保存手改版本后再执行。模型[生成器](Regions/build_regions.py)使用 [build_frontier.py](build_frontier.py) 的分段筑墙、顶点色、投影和导出步骤。[paint_atlas.py](paint_atlas.py)提供通用材质笔触和图集槽，地域函数指定色板与庭院。随机种子分别为 8403 和 8306。原城分支和原运行文件独立保留。

```powershell
& 'D:/other_software/Blender5.1/blender.exe' --background --factory-startup --python-exit-code 1 --python asset-sources/Terrain/FourBiomesWorld/Frontier/Regions/build_regions.py -- Snow
```

如只预检几何，先将 `FRONTIER_TARGET` 设为独立输出目录，再于键后追加 `--geometry-only`。正式导出保留现有 `.meta` 与 GUID。Unity 导入执行 `Sanguo > Art > Prepare Regional Cities`，单件可用 `FrontierArtImport.PrepareRegion("Snow")`。使用 Default、sRGB、无 Alpha、三线性 mip、Clamp 和 CompressedHQ。网格开启读写，投影完的场景副本可释放 CPU 网格。每城一份图集，两组网格共用一个材质。透明投影来自顶点 Alpha。出包按目标平台复核实际格式和内存。

换版更新[地域台账](Regions/C8.json)中的版本、SHA-256、来源、三角数和证据。变更共享脚本时同步原城台账，复核原三网格。回退单城用上版打包的 Blender 与贴图恢复同名 FBX、PNG 及 `art` 键，重新导入后查 [规格校验](../../../../tools/art/check_four_biomes_specs.py)、城门开关与其他城是否独立。几何基座若有变化，还需同步导航数据与玩法测试。

## 原城及高地源稿

[Frontier.blend](Frontier.blend) 是 Blender 5.1.2 可编辑场景，包含打包的彩图、材质节点、UV 和可编辑网格。使用材质预览，俯视时画面下方是南门。城门关闭时显示 `Door`，打开时隐藏它。为方便并排编辑，`Terrace` 在源文件中沿 X 移了 −23 米，导出前将其归零。源稿每米对应一个模板单位。四境主场景由 FrontierView 按 Frontier.json 的 horizontalScale 将 Citadel 和 Door 的 XZ 坐标放大两倍后采样地形。高度和 Terrace 保持原值，重新生成时保留原始模板比例，避免重复放大。

## 重新生成

在仓库根目录运行下列命令。脚本会从空场景重建并覆盖同名源文件和两个运行文件。手工改过的版本请先另存，保留现有 Unity 的 .meta。

```powershell
$blender = 'D:/other_software/Blender5.1/blender.exe'
& $blender --background --factory-startup --python-exit-code 1 --python asset-sources/Terrain/FourBiomesWorld/Frontier/build_frontier.py
```

1. [建模脚本](build_frontier.py) 以 [Frontier.json](../../../../sanguo/Assets/Game/Content/Definitions/SystemCity/Frontier.json) 的半径、墙圈、门宽和梯道尺寸为基础。城在局部原点，南门沿 −Y，Z 向上。高地按 [TerracePlan](../../../../sanguo/Assets/Game/Runtime/Data/TerraceGeometry.cs) 默认形状绕 Z 旋转 30°。仅支持本版居中南门、两侧内梯、固定主殿和双坡形状。改布局需同步改模型和 `FrontierView` 的布局检查。
2. 先生成 `Citadel`、`Door`、`Terrace` 和 UV，再用网格做射线检测，计算顶点受光和落地投影。地面碎石画进贴图，立体岩块只用于崖体和坡脚轮廓。若只查几何，在命令末尾追加 `-- --geometry-only` 并将环境变量 `FRONTIER_TARGET` 指向单独的预览目录，避免覆盖正式 FBX。
3. [纹理脚本](paint_atlas.py) 使用 Blender 内置 NumPy 绘制 1024 × 1024 的 sRGB 图集。院落占 512 × 512，灰泥、木构、浅色压顶和金属各 128 × 128，其余各 256 × 256。每边预留 6 px 扩边。院内光影按建筑表面烘入，外侧阴影使用同一网格的顶点 Alpha。保留 `Atlas` UV 与线性 `Light` 顶点色。
4. [Unity 运行目录](../../../../sanguo/Assets/Game/Content/Shared/Frontier/Resources/FourBiomesFrontier/) 保留三个同名网格，FBX 无动画、材质和碰撞器。手工导出时，复制场景、将三物件位置归零并清除导出副本的材质。参照脚本末尾的 FBX 参数导出，保持 −Z 前向、Y 向上、应用空间变换、三角化、线性顶点色。首次导入或丢失导入设置时执行 `Sanguo > Art > Prepare Frontier`。FBX 开启读写，贴图关闭读写，使用三线性过滤和 Mipmap。
5. 在 Unity Test Runner 运行 PlayMode 的 `FrontierArtTests` 与 `HexFieldTests`。核对南门、双梯、东侧石柱和南北两条坡道。检查院内铺路没有遮住角色脚点，改变镜头远近后没有接缝和闪烁。检查 EditMode 的 `SystemCityVisibilityTests` 与 `HexHeightPresentationTests`。

本版为项目原创程序建模和绘制，参考项目四境概念图及已实施的游戏几何，无外部模型、字体或贴图依赖。见 [C8 记录](C8.json) 和[美术指导](../../../../docs/项目美术指导.md#城墙城门与高地)。
