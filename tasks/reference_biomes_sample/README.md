# 溪谷林地与雪地山口

两座独立 Unity 地表样板，根据参考图的地貌、地标和配色制作。复用[秋野地表技术方案](../../docs/project-overview/秋野地表技术方案.md)的地表权重、手绘细节采样、低模地形、碎石烘焙和拖动相机。

| 场景 | 主要视觉线索 | Unity 入口 |
| --- | --- | --- |
| 溪谷林地 | 黄绿色谷地、弯溪、木桥、阔叶林、竹丛、层叠岩坡和木围关堡 | [BambooCreekValley](../../sanguo/Assets/Game/Scenes/BambooCreekValley.unity) |
| 雪地山口 | 雪地与浅土道路、积雪松林、冰溪、灰岩台地、山口岗楼和雪顶关堡 | [SnowboundMountainPass](../../sanguo/Assets/Game/Scenes/SnowboundMountainPass.unity) |

角色是静态编队，用来交代地貌和建筑的尺度。场景使用同一块 132×192 世界单位的范围，各自保存独立的模型、材质以及 384×512 主权重和 512×768 碎石权重。共用一张 512×512 手绘细节图。地形和溪水覆盖共用曲线参数，细碎石写入 Splat，大块岩石继续使用网格。

## 地表细化

- 主权重 R 通道按手摆区域、分尺度噪声和溪边湿区计算绿草或冷雪覆盖。林地保留偏黄的开阔地，雪地用低对比暖雪与冷雪过渡。Shader 共用原有笔触采样。
- G 通道保存连续道路权重，包含路幅、过渡和两道断续车辙。B 通道负责分阶岩台的露岩过渡。A 通道保留烘焙阴影。溪面按世界坐标和连续变化的宽度计算，溪边加湿色或断续冰缘。
- 岩脚、河岸和空地配有不同的石簇密度。溪谷用 15947、雪地用 28741 作为新增散布的固定种子，中心间距、簇内半径和石块尺度分开控制。候选中心和簇内单件都经过路面、水面、陡坡、关堡范围的排除。小石延续半径 0.20 的烘焙阈值。
- 两张 Splat 尺寸、材质纹理张数和纹理采样次数延续首版。岩台、石簇和冰片有几何调整，帧耗需以目标机型实测。

### 与参考图的对照

[色彩抽样脚本](../../tools/art/compare_ground_palette.py) 对参考图和 Unity 全景统一按 1350×900 取样。每种地表在参考图和 Unity 图中各固定三个区域，计算通道中位数，再以 RGB 欧氏距离除以参考 RGB 向量长度。新版与旧版 Unity 图共用坐标。20% 阈值在这里适用于所测材料色差。路网走向、台地轮廓、岩块分布和整体手绘观感通过全景并排查看。

溪谷四类样本的色差为 3.12%～5.58%，雪地三类为 1.72%～8.07%。并排查阅仍能看到岩台轮廓、河岸石簇层次和溪流走向的差异。

[溪谷三图对照](../../artifacts/tests/20261211-biome-ground-refinement/BambooCreekValley-comparison.jpg) · [雪地三图对照](../../artifacts/tests/20261211-biome-ground-refinement/SnowboundMountainPass-comparison.jpg) · [色彩抽样记录](../../artifacts/tests/20261211-biome-ground-refinement/palette-comparison.json)

## 顶点优化

地形先采样细网格，再按高度插值误差保留需要细分的格子。细格和相邻粗格共享边缘顶点；世界坐标 UV 继续用原有两张 Splat。树冠的截面共用顶点，移除被相邻层包住的顶盖，连续截面的平面光照由片元法线计算。其余装饰按位置和颜色完全一致合并顶点。

| 场景 | 顶点前后 | 三角面前后 | 竖屏平均 RGB 像素差 |
| --- | --- | --- | --- |
| 溪谷林地 | 569,501 → 216,499（−62.0%） | 369,471 → 237,835 | 0.42 / 255 |
| 雪地山口 | 213,179 → 95,046（−55.4%） | 188,559 → 100,790 | 0.77 / 255 |

像素差使用同机位 PNG 逐通道取绝对差并求平均。对照图左侧为优化前，右侧为优化后。雪缘和陡坡仍有局部轮廓差异。

[溪谷前后对照](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/BambooCreekValley-overview-comparison.jpg) · [雪地前后对照](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/SnowboundMountainPass-overview-comparison.jpg) · [读数](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/comparison.json)

## 重建

用 Unity 6000.4.0f1 打开工程。在 `Sanguo > Map Workshop` 内选择对应的 Create 菜单，重建各自的资源和场景。配置及批处理入口见 [AutumnFoothillsBiomes.cs](../../sanguo/Assets/Game/Editor/MapTools/AutumnFoothillsBiomes.cs)，林木、木桥、岗楼与队列模型见 [AutumnFoothillsBiomeScenery.cs](../../sanguo/Assets/Game/Editor/MapTools/AutumnFoothillsBiomeScenery.cs)。

批处理使用 `Sanguo.Editor.AutumnFoothillsBuilder.BuildReferenceBiomes`。设置 `SANGUO_FOOTHILLS_CAPTURE_DETAILS` 可同时输出 540×960 竖屏和 1350×900 全景。另需网页包时使用 `-buildTarget WebGL` 与 `Sanguo.Editor.AutumnFoothillsBuilder.BuildReferenceBiomePreviews`，通过 `SANGUO_REFERENCE_BIOMES_WEB` 指定输出根目录。该入口为两个场景生成各自的原始 WebGL 包。

## 20 倍面积与区块流式加载

每张地图从 132×192 扩至 **528×960** 世界单位，4 列 × 5 行，共 20 块。起点区块封装原样板的地形、Splat、布置和起始镜头。外围使用地图坐标接续原道路、溪流与地形边线，再按区块坐标和地貌分布生成独立台地、树林、草丛与石簇。外围每块的主权重和细碎石权重各为 256×256。接缝用同一组网格边点，旧区边线以实际顶点高度衔接。

每张 WebGL 地图包含 20 个独立区块 AssetBundle，以及一个共享地表 Shader 和笔触的 Bundle。启动场景只保存相机和 20 块清单。相机按竖屏视锥在 XZ 平面计算请求区域，提前预取视野外 29 世界单位的区块，同时进行的区块请求最多 2 个。快速拖动时会停在已有画面覆盖的范围内，区块到齐后可继续拖动。越过预取范围后保留最多 2 个区块，1.35 秒后销毁离屏实例并卸载 Bundle。

### 滚轮缩放和植被 LOD

指针停在地图内时，向上滚动拉近，向下滚动拉远。缩放围绕指针指向的地面位置，靠近地图边缘时受地图边界约束。正交相机的半视高范围为 16～64 世界单位，起始值仍由各自的场景机位决定。放大视野前，流式加载器先请求目标视野缺少的区块。缩回后，超出预取范围的区块按常规时限释放。

| 档位 | 半视高起点 | 渲染内容 |
| --- | ---: | --- |
| LOD 0 | 16 | 完整树冠、草丛与地表散布 |
| LOD 1 | 38 | 保留完整树冠和大石，收起低矮地被 |
| LOD 2 | 51 | 使用简化树冠和岩石网格 |

切回近档有 1.5 世界单位的缓冲区。地形和 Splat 三档共用。每块的近、远植被网格随同一个区块包下载，LOD 切换改变当前提交的几何。需调整缩放范围和档位阈值时，选中扩展场景的 Portrait Camera，在 Biome World Streaming 组件内修改对应参数。

在原 Tailscale 地址验证了两图的最大远景、远景拖动、拖动后拉近，以及区块的加载和卸载。默认首屏与加入缩放前逐像素一致。按各图 20 块的近景和远景植被组网格统计，溪谷由 1,074,247 面降至 324,202 面，雪地由 272,362 面降至 128,956 面。

[滚轮与 LOD 实测](../../artifacts/tests/20261211-biome-world-zoom-lod/zoom-lod.json) · [网格面数明细](../../artifacts/tests/20261211-biome-world-zoom-lod/lod-geometry.json) · [首屏对照](../../artifacts/tests/20261211-biome-world-zoom-lod/origin-comparison.json) · [WebGL 构建日志](../../artifacts/tests/20261211-biome-world-zoom-lod/web.log)

此轮清理临时 Bundle 副本及中间统计，释放 59,066,652 字节。清理后 D 盘剩余 26,700,943,360 字节。

Unity 中直接打开 [BambooCreekValleyWorld](../../sanguo/Assets/Game/Scenes/BambooCreekValleyWorld.unity) 或 [SnowboundMountainPassWorld](../../sanguo/Assets/Game/Scenes/SnowboundMountainPassWorld.unity)。`Sanguo > Map Workshop > Create Expanded Reference Biomes` 重建两张扩展图。在 Editor Play Mode 中从本地 Prefab 加载，WebGL 使用真实的下载和卸载链路。WebGL 批处理入口为 `Sanguo.Editor.AutumnFoothillsBuilder.BuildExpandedBiomePreviews`，参数为 `-buildTarget WebGL` 和环境变量 `SANGUO_REFERENCE_BIOMES_WEB`。

内网 WebGL 预览构建临时允许 HTTP 区块请求，构建收尾恢复工程原配置。正式的移动端平台与构建配置另行验证。

### 扩图验收

366×651 WebGL 首屏截图与扩图前逐像素一致。两张地图各抽查了全部 31 条网格邻边，最大高度差小于 0.000001 世界单位。通过原 Tailscale IP 地址分别以鼠标和模拟单指操作，从起点经过东区到东北远端再回访。两条路线均观察到起点卸载、起点重新加载和远端卸载。

| 场景 | 首屏下载区块 | 实测峰值 → 回访稳定常驻区块 | 本次区块加载 / 卸载 |
| --- | ---: | ---: | ---: |
| 溪谷林地 | 3 | 6 → 3 | 14 / 11 |
| 雪地山口 | 2 | 3 → 2 | 9 / 7 |

表中区块数均已扣除单独常驻的共享资产包。途中 Unity 分配内存的观测峰值与回访稳定值分别为溪谷 87.8 → 83.5 MiB、雪地 72.7 → 70.2 MiB。该读数来自区块生命周期采样，覆盖 Unity 分配内存。

[溪谷远端截图](../../artifacts/tests/20261211-expanded-biome-world/BambooCreekValley-far-north.png) · [雪地远端截图](../../artifacts/tests/20261211-expanded-biome-world/SnowboundMountainPass-far-north.png) · [起点对照](../../artifacts/tests/20261211-expanded-biome-world/origin-comparison.json) · [接缝验证](../../artifacts/tests/20261211-expanded-biome-world/seams.json) · [区块生命周期](../../artifacts/tests/20261211-expanded-biome-world/streaming.json) · [扩图构建日志](../../artifacts/tests/20261211-expanded-biome-world/web-final.log)

扩图阶段清理了临时 Bundle 副本和诊断截图，共释放 52,618,485 字节。清理后 D 盘剩余 26,843,131,904 字节。现用网页包与上一版回退服务保留。

## 预览与验收

| 溪谷林地 | 雪地山口 |
| --- | --- |
| [Tailscale 竖屏预览](http://100.102.125.4:18740/) | [Tailscale 竖屏预览](http://100.102.125.4:18741/) |
| [Unity 竖屏](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/BambooCreekValley-portrait.png) · [Unity 全景](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/BambooCreekValley-overview.png) | [Unity 竖屏](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/SnowboundMountainPass-portrait.png) · [Unity 全景](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/SnowboundMountainPass-overview.png) |

在画面内按住鼠标左键或单指拖动。两个预览包的 data、WASM 与 framework 采用 gzip 编码，由本机预览服务按 HTTP 内容编码发送。Tailscale 端口 18740 和 18741 分别转发到两份网页包的本机服务。

[构建日志](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/web.log) · [浏览器输入实测](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/browser-input.json)

单块顶点优化版本在 Intel UHD 630 上使用 Chrome WebGL 以 732×1301 渲染，两场景静止和拖动短测均约 60 FPS。首屏各为 8 次绘制调用，分别提交 237,836 和 100,791 三角面。[帧时间数据](../../artifacts/tests/20261211-reference-biomes-vertex-reduction/web-dpr2.json)

地表细化阶段清理了未发布的中间 WebGL 构建，释放 155,287,832 字节。清理后 D 盘剩余 40,302,661,632 字节。预览使用顶点优化后的构建，地表细化版保留用于回退和对照。
