# 四境连图结项

2026-12-14 续作见[手机 Web 缓存与闲时下载计划](手机Web缓存计划.md)和[执行状态](缓存执行状态.md)。

2026-12-12 结项。地图合并、桌面 WebGL 启动优化、滚轮全图缩放和细节区块卸载已验收。地图规格、Splat、LOD 与重建入口见项目文档。 [四境连图技术文档](../../docs/project-overview/四境连图技术文档.md)

## 玩家城交付

[本机新版](http://127.0.0.1:18768/) · [运行与构建](../../docs/四地貌玩家城.md) · [缩放验证](无级缩放执行核对.md) · [归档清单](玩家城结项.md)

## 原地形版本的预览与实测

连接 Tailscale 后可按住画面拖动，滚轮在指针处缩放。地形版本为 `fast-v2`，保留 `four-v2` 作为回退。 [四境连图预览](http://100.102.125.4:18754/)

以下是合图版 `four-v2` 的接缝及短途移动基线。

- 检查了全图 142 条共边，最大高度差约 0.00000006 世界单位。18 条地域交界上的两张 Splat 边缘通道最大差值均为 0。
- 实测从交会处出发，经过溪谷侧、绿洲侧、雪地侧和稻乡侧，再返回交会处。路线记录 38 次区块加载、34 次卸载，常驻块数峰值 9，回到交会处后为 4。首屏下载 4 个区块及 1 个共享包。
- 由实测区块生命周期及每块纹理规格计算，路线 Splat 常驻原始 texel 数据峰值 **4.5 MiB**，返回后 **2 MiB**。这项统计覆盖两张权重纹理。共享笔触、网格、WASM 和 GPU 驱动分配另计。
- 桌面 Chrome WebGL 在 732×1301 路线采样中约 **59.1 FPS**，P95 为 16.8 ms，最长 83.3 ms。目标手机与微信小游戏性能待测。
- 四区交会处通过最远镜头的前景检查。融水潭清理了被新水面覆盖的树木，西侧河岸仍可见个别伸至水面的树冠。

[交会处全景](../../artifacts/tests/20261212-four-biomes-world/crossroads-overview.png) · [雪线接壤](../../artifacts/tests/20261212-four-biomes-world/snowmelt-boundary.png) · [西部河流衔接](../../artifacts/tests/20261212-four-biomes-world/waterways-boundary.png) · [接缝与 Splat 审核](evidence/seam-splat-audit.json) · [流式性能原始记录](evidence/streaming-performance.json) · [构建日志](../../artifacts/tests/20261212-four-biomes-world/web-release.log)

## 启动与全图档验收

桌面 Chrome Headless 使用竖屏窗口，每次通过新浏览器上下文禁用缓存，从加载 URL 起计时。首帧用画布像素变化识别，可拖动用真实鼠标输入及操作前后的画布差异确认。断开细节区块的响应时，首屏概览仍能拖动。

| 网络 | 首帧旧版 → 新版 | 首次确认能拖动旧版 → 新版 |
| --- | --- | --- |
| 本机经 Tailscale | 4.95 秒 → 2.39 秒 | 5.57 秒 → 3.32 秒 |
| 同入口模拟 20 Mbps、40 ms | 12.98 秒 → 9.72 秒 | 14.19 秒 → 10.95 秒 |

播放器压缩后由 19.48 MB 减至 18.06 MB，含随播放器启动的全图纹理。统计范围为 loader、framework、WASM 和 data，独立区块 Bundle 另计。

从默认镜头向外滚 8 格进入全图档。WebGL 提交的三角图元每帧为 3 个，包含地图概览的 2 个三角形。等待区块卸载完成后，常驻细节为 0，稳定全图档的检查窗口内新增 Bundle 请求为 0。向东北放大至半视高 16 恢复雪地细节与近景植被。以上为桌面 WebGL 验证，微信小游戏手机性能待测。

[全图截图](../../artifacts/tests/20261212-four-biomes-fast-start/full-world.png) · [缩放回近景](../../artifacts/tests/20261212-four-biomes-fast-start/snow-region-after-zoom.png) · [原版启动记录](evidence/boot-before.json) · [最新版启动记录](evidence/boot-after-final.json) · [缩放与资源记录](evidence/overview-check.json) · [构建日志](../../artifacts/tests/20261212-four-biomes-fast-start/web-color-final.log)

## 归档与清理

5 份关键 JSON 已归档到 `evidence/`，与原件逐份比对 SHA-256。正式预览 `20261212-four-biomes-fast-start-final` 和回退包 `20261212-four-biomes-world-final` 保留。结项时 Tailscale 入口仍提供 `fast-v2`，交付包含 81 个 Bundle。

原生 PowerShell 永久删除在执行前被工具审批策略拒绝。根据随后收到的回收站指令，六项已通过 Windows 的回收站接口移入回收站。检查确认原路径均已移除，回收站中可见对应条目。旧候选端口 18755 和 18756 无监听，正式版仍提供预览。

| 原绝对路径 | 回收内容 | 字节数 |
| --- | --- | ---: |
| `D:\unity\unityslg\artifacts\builds\web\20261212-four-biomes-world` | 已替换的 `four-v1` 构建 | 124,009,659 |
| `D:\unity\unityslg\artifacts\builds\web\20261212-four-biomes-fast-start` | 已停用的 `fast-v1` 构建 | 122,576,464 |
| `D:\unity\unityslg\.tmp\biome-world-bundles\FourBiomesWorld` | 已打包 Bundle 的临时副本 | 104,593,621 |
| `D:\unity\unityslg\artifacts\tests\20261212-four-biomes-fast-start\atlas-small.png` | 检查用缩略图 | 646,548 |
| `D:\unity\unityslg\artifacts\tests\20261212-four-biomes-fast-start\full-world-review.png` | 检查用缩略图 | 363,154 |
| `D:\unity\unityslg\artifacts\tests\20261212-four-biomes-fast-start\boot-after.json` | 已由正式版数据替代的候选启动记录 | 5,247 |

6 项共 352,194,693 字节，仍占回收站所在磁盘空间。核对时 D 盘剩余 47,773,827,072 字节。

## 复测入口

从仓库根目录运行。接缝检查使用 Python 标准库。浏览器检查依赖 Pillow、Playwright 和已安装的桌面 Chrome。将 URL 换成待验收的本地或 Tailscale 预览入口，各次运行输出到新的目录。

```powershell
$run = 'artifacts/tests/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-four-biomes'
$preview = 'http://100.102.125.4:18754'
python tools/four_biomes_world/check_combined_terrain.py "$run/seam-splat-audit.json"
python tools/four_biomes_world/measure_combined_boot.py $preview "$run/boot.json"
python tools/four_biomes_world/check_full_world_lod.py $preview "$run/lod" --expect-version fast-v2
```

gzip 预览包以 Unity WebGL 的未压缩输出为输入，对 `data`、`framework.js` 和 `wasm` 使用 gzip 等级 5。将 HTML 对这三个资源的路径加上 `.gz`，并为它们和 loader 加构建版本查询参数。使用已有预览服务器提供正确的 `Content-Encoding`。 [预览服务器](../../tools/web/serve_preview.py)
