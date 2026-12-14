# 四境地表纹理选样 · 2026-12-13

[当前五图](00-current.png) · [45 张总览](all.png) · [离线选样页](index.html) · [竖屏组合实拍](scene.png) · [候选台账及生成方法](../../../asset-sources/Terrain/FourBiomesWorld/GroundNoise/Candidates/README.md)

00 对应五张现用灰度源图。01–08 各为同类的独立设计。选择只用于预览，未改正式地块、场景或运行包。可点击表中类别查看对应九宫格，每格左边为源图，右边为同机位地表。

| 类型 | 世界坐标 X, Z | 相机正交半高 | 建议 | 观察依据 |
| --- | --- | ---: | --- | --- |
| [A 地表大斑](A-Macro.png) | 660, 480 | 33 | 04 阔笔错落 | 雪线沿着宽笔块起伏，路口过渡更自然。 |
| [B 土草斑块](B-Meadow.png) | -16, -18 | 21 | 04 草甸露土 | 裸土与连片草地互相穿插，溪岸轮廓仍清楚。 |
| [C 风吹沙脊](C-Sand.png) | 653, 382 | 22 | 05 拖尾沙堆 | 平沙隔开短沙尾，现用图成排等距的纹路减少。04 的长弧更醒目。 |
| [D 积雪团块](D-Snow.png) | 662, 598 | 22 | 01 绵雪成丘 | 雪团有圆钝浅阴影，路边还能看到层次。08 更平缓。 |
| [E 岩层断面](E-Rock.png) | 493, 9 | 10 | 05 斜劈板岩 | 斜裂缝形状打破等距横片。只在裸露陡坡上容易看出差异，独立岩体不受影响。 |

竖屏镜头位于 (660, 480)，正交半高 43。左为现用，中为 A04 B04 C05 D01 E05，右为 A02 B01 C04 D08 E02。此处可观察雪沙交界、路口和植被，西侧草土与岩坡用各自的单项图判断。两套组合同时更换五张，单张作用以九宫格为准。树石和地表在 Unity 编辑器内渲染，动态坡路关闭，未测真机表现。

## 重做单项对照

在仓库根目录校验源图，再从 sanguo 调用官方 CLI。确认实例为本工程，处于编辑模式且无编译和构建。脚本在预览场景对地表材质副本烘焙，隐藏树石和树影，保留各图原采样周期，每次只换一张。返回的 outRoot 目录中每类有 00–08 九张 480 × 480 图。回到仓库根用实际路径替换下例中的变量。

```powershell
python -B tools/art/generate_ground_noise.py --check
python -B tools/art/generate_ground_candidates.py --check
Push-Location sanguo
unity status
unity command editor status
unity command script eval --file ../tools/art/capture_ground_candidates.cs --timeout 300
Pop-Location
$captures = '<outRoot>'
python -B tools/art/package_ground_review.py "$captures" "$captures/review"
```

打包产物是离线页和原图 ZIP。单项脚本不重做这次记录里的静态排版和三张组合截图。

## 核验与留存

- 两份 GroundNoise 台账复算通过。5 张正式原图 SHA-256 与制作前相同，40 张候选均为 512 × 512 单通道灰度，45 张互不重复。压缩包逐张与磁盘文件比对一致。40 张候选实拍与各自 00 均存在像素差异。
- GROUND-01 在 390 × 844 和 1280 × 870 上核对逐组切换、原图、实拍、2×2 平铺、拖动、恢复推荐与下载，未发现横向溢出或页面脚本错误。每端 45 个下载链接均匹配，另各抽取 10 个实际下载验证。
- 全库交叉检查时 Frontier 资产与台账曾短暂不同步。本次未修改该系列。最后两次 `python -B tools/art/asset_lookup.py --check` 均无报错，末次核对了 2,450 个唯一 GUID 与 95 份文件哈希。
- 本次证据目录为 `artifacts/tests/20261213-051909-ground-comparison/`。保留五组实拍、三张组合、原图校验快照、像素差异、页面测试和原图包，未生成玩家构建。无废弃副本，回收和释放空间均为 0，核查时 D 盘约余 60.7 GiB。
