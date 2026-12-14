# FourBiomesWorld 玩家城素材

## 起始城原创美术 r1

[九张透明母版与城标](Starter/r1/)对应市政厅 1、工人小屋 7、兵营 9、医院 14、仓库 15、公告牌 29 和绿植 51–53。建筑与景观由内置图像生成工具按文字逐件生成，采用暖石、灰瓦、木构和青色织物。[实际提示词](Starter/r1/prompts.json) · [C8 台账](Starter/r1/C8.json)。

从仓库根执行 `python -B tools/art/export_player_city_starters.py`。导出沿用九张运行图片尺寸，等比缩放并靠下居中，生成同框线性红通道队色遮罩。远景望楼由导出工具绘制，着色器采样独立的 256 × 192 透明画布。Unity 运行图仍在 [Shared/PlayerCity](../../sanguo/Assets/Game/Content/Shared/PlayerCity/)，沿用类型、Unity GUID 与场景槽位。起始建筑以新画稿台基中心对准逻辑格，贴图面片宽度和足迹分开设置。

玩家城墙、门楼和角楼由 [HomeWallMesh](../../sanguo/Assets/Game/Runtime/Presentation/HomeWallMesh.cs) 按城池布局生成，并使用 [City.shader](../../sanguo/Assets/Game/Content/Shared/PlayerCity/City.shader) 的程序砖石材质。初始布局配置是项目自写的数据。新开档使用其坐标，既有存档沿用保存的坐标和建筑 ID。

## 新建内城建筑 r1

[10 张透明原稿与 C8 台账](Construction/r1/) 对应类型 30～39，使用内置 `image_gen` 逐件按文字生成，无上传参考图。观察现有玩家城屋顶材质、墙面明暗和近景角度后，先选集市，再沿用其日光、青色布饰与薄地脚。六栋七格建筑以条纹棚、双层灯笼、书卷、风帆、麦田、晾布区分。四个单格建筑以亭、井、鼓、花丛区分。逐件提示词为 [C8.json](Construction/r1/C8.json) 的 `promptPrefix` 加对应 `-art` 记录的 `prompt`。外部分发前仍按项目流程核权。

原图均为 1254 × 1254 直通透明 PNG。用 ImageMagick 7.1.2-29 Q16-HDRI，在仓库根运行 `pwsh -NoProfile -File tools/art/Export-PlayerCityConstruction.ps1`，可附 `-Type 31` 只重建客栈。[导出工具](../../tools/art/Export-PlayerCityConstruction.ps1) 将选稿等比缩至 496 或 248，四边分别留 8 或 4 像素，输出 [Shared/PlayerCity](../../sanguo/Assets/Game/Content/Shared/PlayerCity/) 下的 `{type}.png` 与 `Team{type}.png`，保留 Unity 元数据。队色由青色信号生成，遮罩使用线性红通道。首轮客栈的灯笼暖光使窗帘信号过弱，针对该图补偿蓝通道后，R ≥ 133 的像素由 87 个增至 2,379 个。十组图中，达到此阈值又落在彩图 Alpha < 7 的像素为 0。

变更前保留原稿、脚本和配对哈希。换稿按版本另存，复核 [接入与验收](../../docs/项目美术指导.md#内城建造图与缩略图) 再更新台账。回退 r1 时从本目录对应母版和脚本重建两张运行图，执行 `python -B tools/art/asset_lookup.py --check` 复核 SHA-256、GUID，并使用 [规格检查](../../tools/art/check_four_biomes_specs.py) 验证主场景和导入状态。

## 字体

NotoSansSC-Medium.ttf 随工程导入，许可见 [OFL.txt](OFL.txt)。
