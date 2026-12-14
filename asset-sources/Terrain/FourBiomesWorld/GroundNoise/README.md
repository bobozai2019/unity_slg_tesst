# 四境地表灰度源图

选样时用 00 表示本目录的现用图。每类另有 [01–08 八张候选](Candidates/README.md)，仅用于对照。可打开[五类总览](../../../../tasks/art_director/地表纹理选样/all.png)或[同机位对比页](../../../../tasks/art_director/地表纹理选样/index.html)查看效果。

五张图由项目内[生成脚本](../../../../tools/art/generate_ground_noise.py)制作。源为数学函数和 PCG64 随机序列，种子 20261213。未使用外部图片。原始 PNG 和 SHA-256 见 [C8](C8.json)。本版选用圆钝积雪与断续沙脊，让两种材质在缩小和转灰后仍有不同的形状。

| 源图 | 图样 | 一轮平铺的世界长度 |
| --- | --- | ---: |
| [Macro](Macro.png) | 大块明暗，扰动雪线与纹理位置 | 256 |
| [Meadow](Meadow.png) | 土草斑块，补充雪线局部破色 | 97 |
| [Snow](Snow.png) | 亮雪堆与短背阴 | 148 |
| [Sand](Sand.png) | 两种方向的间断风纹 | 103 |
| [Rock](Rock.png) | 岩层与斜向断面 | 91 |

每张为 512 × 512、单通道 8 位灰度，无 Alpha。按线性标量读取，PNG 首行朝世界正 Z。函数在两个轴上都是周期的，像素取纹素中心。[编辑器采样](../../../../sanguo/Assets/Game/Editor/MapTools/FourBiomesGroundNoise.cs)按世界 XZ 双线性循环读取。正式地块共享边界点，采样跨越源图边缘时也取另一侧的相邻纹素。五张源图不导入运行包。

在仓库根目录执行。首版使用 NumPy 2.4.4 和 Pillow 12.1.1。第一条命令只校验，第二条重写五张源图及台账。改动算法、参数或选版时同步更新修订号。

```powershell
python -B tools/art/generate_ground_noise.py --check
python -B tools/art/generate_ground_noise.py
```

重烘结果写到 `sanguo/Assets/Game/Content/Biomes/FourBiomesWorld/tile-x-z`。保留原道路和水岸的输入及 `Land.a`。第二版沿用首版五张源图，把雪纹周期从 114 调到 148，使用正式 `Shade.b` 保存避开湿岸与普通路心的雪覆盖。画质样板保留第三层树影。回退时需同步恢复或重建地表、阴影与概览，并使用对应版本的着色器。
