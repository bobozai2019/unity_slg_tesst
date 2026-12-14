# 四境地表纹理候选

每类有 8 张原创候选，编号从 `01.png` 到 `08.png`，对应 [candidates.json](candidates.json) 中同类条目的顺序。[C8.json](C8.json) 记录每张图的种子、源路径、名称、设计特征和 SHA-256。所有条目均为候选，正式烘焙仍读取[上一级的五张源图](../README.md)。

| 类别 | 设计方向 | 对照时观察 |
| --- | --- | --- |
| Macro | 大范围晕染、笔块和地貌转折 | 远景有无假道路，雪线是否自然 |
| Meadow | 叶簇、草皮和土斑的疏密 | 缩远后能否看出成片草甸，草土交界是否僵硬 |
| Sand | 风纹、沙梁及其背阴 | 沙脊与雪团能否区分，远景是否出现密集条带 |
| Snow | 雪堆、积雪、冰裂和霜晶 | 是否仍能读清暖色道路与部队 |
| Rock | 岩层、断口、卵石和碎砾 | 选裸露坡面比较，避开遮住地表的独立岩体 |

每张图是 512 × 512 的 8 位单通道线性标量，PNG 首行对应世界正 Z。生成器按图样组合周期噪声、变形、碎裂分区、笔触与明暗差分。跨边的笔触从对边继续，像素位于纹素中心。检查平铺时应关注跨边纹理是否延续，首尾像素属于相邻采样点，灰度可以不同。

## 复现

在仓库根目录执行[生成脚本](../../../../../tools/art/generate_ground_candidates.py)。首版环境使用 Python 3.13.12、NumPy 2.4.4 和 Pillow 12.1.1。脚本不使用外部图像或 Unity。

```powershell
# 只读复算 40 张图，核对像素、唯一性和台账
python -B tools/art/generate_ground_candidates.py --check

# 单独生成沙地候选，保留其余类别及已有台账
python -B tools/art/generate_ground_candidates.py --kind Sand

# 生成全部候选并同步台账
python -B tools/art/generate_ground_candidates.py
```

PCG64 种子为 `613240 + 类别序号 × 100 + 图片编号`，类别序号按上表从 1 起算。单类试制完成后，执行一次全量生成再校验，以同步台账。
