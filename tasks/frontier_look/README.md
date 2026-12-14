# 四境系统城与高地美术验收

2026-12-12　[四机位拖动对照](index.html) · [源文件与生产说明](../../asset-sources/Terrain/FourBiomesWorld/Frontier/README.md) · [美术指导](../../docs/项目美术指导.md#城墙城门与高地)

| 游戏相机 | 原版 | 第二版 | 画面核对 |
| --- | --- | --- | --- |
| 全城 | [原图](../../artifacts/tests/20261212-172703-frontier-before/20261212-172820-3262740-hex-city-frontier/city.png) | [新图](../../artifacts/tests/20261212-173613-frontier-play/20261212-173712-8755850-hex-city-frontier/city.png) | 六座青灰角楼、朱瓦主殿与门楼、内梯、墙道和院内投影 |
| 高地 | [原图](../../artifacts/tests/20261212-172703-frontier-before/20261212-172820-3262740-hex-city-frontier/ridge.png) | [新图](../../artifacts/tests/20261212-173613-frontier-play/20261212-173712-8755850-hex-city-frontier/ridge.png) | 南北坡口与草顶衔接，东侧岩柱可辨，草丛集中在崖缘 |
| 南门开启 | [原图](../../artifacts/tests/20261212-172703-frontier-before/20261212-172820-3262740-hex-city-frontier/open.png) | [新图](../../artifacts/tests/20261212-173613-frontier-play/20261212-173712-8755850-hex-city-frontier/open.png) | 保持门洞净宽，两侧柱脚与院内道路相接 |
| 南门关闭 | [原图](../../artifacts/tests/20261212-172703-frontier-before/20261212-172820-3262740-hex-city-frontier/closed.png) | [新图](../../artifacts/tests/20261212-173613-frontier-play/20261212-173712-8755850-hex-city-frontier/closed.png) | 门板单独显隐，镶钉木门填满通路 |

## 选版与范围

第一版的院落铺地放大后模糊，墙脚落地感弱。采用第二版。将院落槽位从 256 扩到 512，合并低频材质占用的空间，整张图集保持 1024。用 Blender 的几何射线检测烘入庭院光影和外围地影。城体 10,852、高地 3,451、门板 420 个三角形，关闭时三者共 14,723。共享一个材质，不增加游戏对象数量。只修改四境战术地图显示及相关测试、导入工具、源文件与文档。玩家经营区保持原状。

## 验证

- Blender 5.1.2 先建网格和 UV，再生成纹理、打包 .blend 并导出 FBX。重新打开源文件，确认三个网格可编辑且内嵌图集，源纹理路径指向主工程。
- Unity 6000.4.0f1 使用隔离工程副本打开同一份 FourBiomesWorld 场景，最终运行前同步当时主工程运行脚本。批处理无法取得桌面后缓冲，改用 CameraEvidenceCapture 在 PlayMode 直接从游戏相机渲染。四机位 720 × 1280，不含屏幕叠加界面，不能用于证明 HUD、原生窗口呈现或手机帧率。原 [HexFieldTests](../../sanguo/Assets/Game/Tests/PlayMode/HexFieldTests.cs) 的非批处理分支仍截取 Game View。
- [改动前基线](../../artifacts/tests/20261212-172703-frontier-before/results.xml) 2/2。第一轮南门朝向检查受投影改变包围盒中心影响，改为核对逻辑门洞两侧的 X 边界及门扇中心 Z 所在区间。
- [最终 PlayMode](../../artifacts/tests/20261212-173613-frontier-play/results.xml) 3/3。覆盖主场景取景、材质共享、开关门、门内等待、登墙、双坡与单坡禁用、迁城失败和回访。
- [最终 EditMode](../../artifacts/tests/20261212-173730-frontier-edit/results.xml) 9/9。覆盖高程与窄面队形、布局、可见性回访、不同半径和双坡连接。
- 主工程核对 15 个接入文件逐字节一致，8 个新 GUID 无冲突。主编辑器刷新后确认已编译新入口，三个可读网格分别为 18,713、4,843、840 个 Unity 顶点，1024 图集加载正常，着色器受支持且没有编译错误。未重新构建 WebGL 或进行手机性能测试。
- 对照页在 1280 × 880 与 390 × 844 两种窗口检查，8 张原图和 4 个机位正常切换，三个比例按钮、方向键和拖动生效。对照页使用本地相对路径，需与对应验收图片一起保留。
- Unity CLI 与 Pipeline 操作参照 `common-workflows.md`、`playmode-verification-loop.md`、`build-run-test.md`、`scripts.md`、`build-and-compilation.md`、`runtime.md`、`connectivity.md` 和 `capture.md`。

- `python -B tools/art/asset_lookup.py FourBiomesFrontier --check` 通过，查询返回本版模型与纹理两条记录。项目扫描 5,405 个唯一文件 GUID，校验 361 个文件哈希，错误数为 0。

## 回退与整理

[接入前备份](../../artifacts/tests/20261212-172703-frontier-before/previous-scripts.zip) 含原 FrontierView.cs 与 HexFieldTests.cs。回退画面时，先比对是否有后续改动，仅恢复 Runtime/Presentation/FrontierView.cs 中的原显示逻辑，保留 .meta。同步调整本次新增的 FrontierArtTests 断言。无需更改导航烘焙、场景或存档。

本轮回收已逐项核对目录边界、链接、进程、原路径及系统回收站。以下五个目录各有一条回收记录，原路径均不存在。合计移入回收站 2,872,811,667 字节，实际释放按 0 字节记录，复核时 D 盘剩余 27,060,162,560 字节。没有跳过或失败项。

- `D:\unity\unityslg\.tmp\frontier-look`
- `D:\unity\unityslg\artifacts\tests\20261212-171807-frontier-baseline`
- `D:\unity\unityslg\artifacts\tests\20261212-173013-frontier-first`
- `D:\unity\unityslg\artifacts\tests\20261212-173436-frontier-second`
- `D:\unity\unityslg\artifacts\tests\20261212-172840-frontier-import`
