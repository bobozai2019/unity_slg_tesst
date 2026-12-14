# 2026-12-13 手机 Web 首次加载核对

主图 190102 通过 [私网服务](../../tools/web/serve_mobile_stress.py) 的 --field 模式发布，电脑本地时间 19:17 启动，约次日 03:18 到期。仅绑定 Tailscale，允许本机和指定 iPhone。原压测服务保留。现场 18756 的首页、诊断页、加载器与清单均返回 200，清单哈希与主图一致。未验证 iPhone 端连接和性能。

[普通入口冷启和刷新](../../artifacts/tests/20261213-191748-tailnet-startup/browser.json)采用同一桌面 Chrome 上下文，390×844、DPR 2，无限速。使用实际私网 HTTP 地址。[首屏截图](../../artifacts/tests/20261213-191748-tailnet-startup/initial.png)只确认进图，未操作部队。页面只有进度条，未显示具体 MB。首帧约 2.31 秒，最后一份装饰响应结束约 2.83 秒。

| 阶段 | 冷启正文 | 刷新 |
| --- | ---: | --- |
| .data | 22,483,068 B | 重传 |
| .wasm | 11,520,545 B | 重传 |
| 两个 JS | 109,839 B | 重传 |
| 共享、4 地表、4 装饰 | 7,559,731 B | 零传输 |

首批四文件共 32.53 MiB，首屏全请求含页面、模板和浏览器计入的响应头共 39.77 MiB。刷新仍传 32.55 MiB。UnityCache 在该 HTTP 地址不可用。建议四个文件使用随内容更新的 URL，服务端校验版本后返回私有长缓存，HTML 保留重新验证。先验证同版刷新无正文重传，再切换发布版本验证资源更新。固定 URL 不宜直接设置长期缓存。

## 只读分析和优先级

1. [对象拆解](../../artifacts/tests/20261213-191748-tailnet-startup/art.txt)按 UnityFS 片段估算。19 张城内建筑图与 14 张阵营蒙版约 6.91 MiB，适合进城前预取，保留城外图标、玩法和字体。需验证直接进城、旧存档、连续放大、断网和建造。移出后四文件粗估 25.6 MiB，未构建验证。直接进城时仍需下载。
2. 十张 FilmGrain 估计 1.39 MiB，需在副本检查使用范围。其他三个系统城纹理约 1.30 MiB，可另评估按区加载。导航、概览及字体启动有使用，暂不建议直接去掉。
3. [同源文件离线压缩](../../artifacts/tests/20261213-191748-tailnet-startup/wire.json)按实际 Python gzip 3、6、9 及 Node Brotli 9 分别得到 34,113,452、32,949,998、32,887,572、29,929,676 字节，解压对比一致。不同压缩策略与资源拆分收益不可直接相加。Brotli 需验证 HTTPS 与客户端协商，保留 gzip 回退。
4. 项目 Web 构建选择 BuildTimes，已启用 IL2CPP OptimizeSize。独立 wasm-opt -Oz 全特性样本未通过 Node 校验，已排除。限制特性后的样本能解析且导入导出一致，gzip 3 为 11,293,825 字节，仅少 226,720 字节。未验证运行，未部署。

以上未改发布包、压缩策略或游戏逻辑。临时实验文件位于 D:/unity/unityslg/.tmp/tailnet-startup/size.wasm 和 size-browser.wasm。自动审批拒绝回收目录，返回 blocked by policy，保留两份原件共 64,981,235 字节。未释放空间，检查时 D 盘剩余 60,354,801,664 字节。运行中的服务日志与验收数据保留。

Unity 6000.4 参考 [Web Build folder](https://docs.unity3d.com/6000.4/Documentation/Manual/webgl-building.html)、[部署和压缩](https://docs.unity3d.com/6000.4/Documentation/Manual/webgl-deploying.html)、[代码裁剪](https://docs.unity3d.com/6000.4/Documentation/Manual/webgl-distributionsize-codestripping.html)。
