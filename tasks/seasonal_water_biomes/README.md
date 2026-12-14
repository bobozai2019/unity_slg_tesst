# 秋水稻乡与赤岩绿洲

根据本轮两张参考图制作的原创竖屏 3D 地图。两张地图各有一个独立的 132×192 起点样板和一个 528×960、4×5 区块的扩展场景。制作、分块与验收遵循[竖屏 3D 地图制作规范](../../docs/rules/地图制作规范.md)。

| 地图 | 设计重点 | Unity 入口 |
| --- | --- | --- |
| 秋水稻乡 | 两条可连续延伸的水道、石拱桥和木桥、分畦稻田、柳树与秋色林、两间民居、关堡、码头与小船 | [起点样板](../../sanguo/Assets/Game/Scenes/AutumnRiceWaterways.unity) · [扩展地图](../../sanguo/Assets/Game/Scenes/AutumnRiceWaterwaysWorld.unity) |
| 赤岩绿洲 | 暖色沙地、风成起伏与分阶红岩、闭合绿洲水池、窄冠胡杨、芦苇与商旅帐篷、关堡 | [起点样板](../../sanguo/Assets/Game/Scenes/RedMesaOasis.unity) · [扩展地图](../../sanguo/Assets/Game/Scenes/RedMesaOasisWorld.unity) |

## 制作

两图沿用双线性 Splat 和共享笔触。起点主权重 384×512，装饰权重 512×768，外围两张权重各为 256×256。水道和绿洲以世界 XZ 坐标计算覆盖，地形生成与 Shader 共用水系参数。石簇、树林和芦苇根据预设区域与固定种子生成，树群避开主路、水面、崖缘和稻田。细碎石进入装饰 Splat，桥、岩块、农田畦埂和地标使用合并网格。

扩展地图复用三档植被 LOD、滚轮锚点缩放和区块预加载。两个扩展场景各有 20 个独立区块包及一个共享调色资源包。场景中的小队为静态比例参照。

## 重建入口

使用 Unity 6000.4.0f1。在 `Sanguo > Map Workshop > Create Rice Country and Red Oasis` 生成四个 Unity 场景。WebGL 使用 `-buildTarget WebGL`、执行方法 `Sanguo.Editor.AutumnFoothillsBuilder.BuildSeasonalWaterPreviews`，通过 `SANGUO_REFERENCE_BIOMES_WEB` 设置网页输出根目录。设置 `SANGUO_FOOTHILLS_CAPTURE_DETAILS` 可输出两张起点图的竖屏和全景。

[地域参数与构建入口](../../sanguo/Assets/Game/Editor/MapTools/AutumnFoothillsSeasonalWater.cs) · [桥、稻田、绿洲植被与地标](../../sanguo/Assets/Game/Editor/MapTools/AutumnFoothillsSeasonalScenery.cs)

## 预览与验收

| 地图 | Tailscale 预览 | 渲染对照 |
| --- | --- | --- |
| 秋水稻乡 | [100.102.125.4:18752](http://100.102.125.4:18752/) | [扩展地图全景](../../artifacts/tests/20261211-seasonal-water-biomes/AutumnRiceWaterways-expanded-overview.png) · [竖屏起点](../../artifacts/tests/20261211-seasonal-water-biomes/AutumnRiceWaterways-portrait.png) |
| 赤岩绿洲 | [100.102.125.4:18753](http://100.102.125.4:18753/) | [扩展地图全景](../../artifacts/tests/20261211-seasonal-water-biomes/RedMesaOasis-expanded-overview.png) · [竖屏起点](../../artifacts/tests/20261211-seasonal-water-biomes/RedMesaOasis-portrait.png) |

两图以同一套验收口径检查了各 31 条网格邻边，最大高度差小于 0.000001 世界单位。通过上面的实际入口检验了半视高 16～64 的缩放、三档 LOD、远景拖动和拉近后的卸载。秋水稻乡用鼠标、赤岩绿洲用模拟触摸完成东北远端回访，记录了起点卸载、起点重新加载与远端释放。

| 指标 | 秋水稻乡 | 赤岩绿洲 |
| --- | ---: | ---: |
| 20 块植被组近景 → 远景三角面 | 290,414 → 108,416（−62.7%） | 100,583 → 34,261（−65.9%） |
| 回访路线常驻区块峰值 → 返回后 | 8 → 3 | 6 → 6 |
| 首屏提交三角面 → 最大远景提交三角面 | 221,199 → 157,257 | 148,902 → 121,733 |

区块数扣除单独常驻的共享包。每帧提交量受镜头覆盖范围和预加载区块影响。

[接缝记录](../../artifacts/tests/20261211-seasonal-water-biomes/seams.json) · [流式加载记录](../../artifacts/tests/20261211-seasonal-water-biomes/streaming.json) · [滚轮和 LOD 记录](../../artifacts/tests/20261211-seasonal-water-biomes/zoom-lod.json) · [LOD 网格统计](../../artifacts/tests/20261211-seasonal-water-biomes/lod-geometry.json) · [WebGL 构建日志](../../artifacts/tests/20261211-seasonal-water-biomes/web-final.log)

浏览器注入两图的首次起点区块请求失败，均在第二次请求后加载成功。Intel UHD 630 上以 732×1301 运行桌面 Chrome WebGL，两图拖动短测均约 60 FPS，帧时间 P95 为 16.8 ms。微信小游戏真机帧耗待测。[失败重试记录](../../artifacts/tests/20261211-seasonal-water-biomes/retry.json) · [帧时间原始记录](../../artifacts/tests/20261211-seasonal-water-biomes/web-dpr2.json)

清理了未发布的初版网页包和临时 Bundle 副本，释放 217,214,075 字节。清理后 D 盘剩余 26,439,761,920 字节。
