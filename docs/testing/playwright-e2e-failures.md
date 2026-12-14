# Playwright 验证异常

## 2026-12-14 · MS02 桌面窗口底栏被裁切

已修复当前包和 LocalBattleWeb 模板。`python -B tools/four_biomes_local_battle/check_battle_layout.py --url http://127.0.0.1:59031/` [运行通过](../../artifacts/tests/20261214-044621-battle-layout/report.json)。1582×924 下点击底部压测参数打开面板，320×720 和 390×844 下画布完整居中。复测时使用本机当前预览端口。

用户截图中 1582×924 的桌面视口只显示到战场下半部。Unity 默认的 `#unity-container.unity-desktop` 优先级高于压测页的 ID 选择器，导致容器保留 50% 偏移及反向位移。验证时检查画布四边、切换窗口尺寸及底部压测参数入口。

## 2026-12-13 · CITY-03 四种城廓切换

- 062617 初包执行 `python -B tools/web/check_regional_cities.py http://127.0.0.1:18818/ artifacts/tests/20261213-052532-regional-cities/web --build 20261213-062617-world-landscape`。响应头正确，HTTP 请求无失败。[日志](../../artifacts/tests/20261213-052532-regional-cities/web/regional-smoke.json)显示 PlayerCity.PrepareWorld 报 STALE_NAV，画面显示[地图资源异常](../../artifacts/tests/20261213-052532-regional-cities/web/regional-failure.png)，首屏未出现城池按钮，未触碰正式存档。
- 编辑器载入相同导航资产时签名匹配。把城池烘焙键从世界坐标投影结果的五位小数串改为有版本的几何输入值，对地形、山路和版本继续严格校验，重新烘焙。
- [064856 复测](../../artifacts/tests/20261213-052532-regional-cities/web-final/regional-smoke.json)已关闭启动故障。首次复测对目录底色的判断只适用于编辑器，[网页实拍](../../artifacts/tests/20261213-052532-regional-cities/web-final/regional-failure.png)已经打开目录。修正底色判别后保持原墙体轮廓阈值，霜岭、赤砂、青篁及边关依次通过。STALE_NAV、MeshCollider 缺失、请求失败和页面错误均为零。仍有 6 次 INVALID_ENUM 和 1 条 FSR 不支持提示。

## 2026-12-13 · CITY-02 内城建造

- 在独立触屏上下文执行 `python -B tools/web/check_city_construction.py http://127.0.0.1:18798/ artifacts/tests/20261213-042902-city-expansion/web --build 20261213-041449-world-landscape`。回城后点「建造」、集市、空地和「确认建造」，再打开建造目录。初包[操作报告](../../artifacts/tests/20261213-042902-city-expansion/web/city-smoke.json)显示位置已改变，目录出现「集市·已建」。功能通过，控制台无错检查失败。
- 041449 首包在创建显示对象时报告 27 次缺少 MeshCollider，并出现 FSR 和 INVALID_ENUM 兼容性提示。HTTP 与 JavaScript 页面异常为零。检查对象是桌面预览页的模拟触屏环境。后续包需复核裁剪保留与图形兼容性。
- 045933 [最终包复测](../../artifacts/tests/20261213-042902-city-expansion/web-final/city-smoke.json)使用相同脚本和独立上下文，端口 18808。集市预览横坐标从 189 移至 219，确认后重开目录显示已建。MeshCollider、STALE_NAV、页面异常和请求失败均为 0。仍有 6 条 INVALID_ENUM、1 条 FSR 不支持导致后处理停用和 1 条手动文件系统同步弃用提示。功能通过，控制台仍有警告，未测手机真机。

## 2026-12-13 · MOBILE-01 雪沙地表预览

- 首次运行误用玩家城桌面预览，390 × 844 的页面显示 366 × 650.66 画布和 12 px 边距，在全宽断言停止。[首次记录](../../artifacts/tests/20261213-041449-splat-materials/mobile/mobile-smoke.json)收到 14 项正确版本的响应。后续改用专用 `serve_preview.py --mobile`，保留原断言。
- 首包控制台还记录了 26 条缺少 MeshCollider 的日志，以及 CoreCopy、HDRDebugView 和 FSR 的兼容性提示。未见 LabGround 编译错误。
- [移动入口复测](../../artifacts/tests/20261213-041449-splat-materials/mobile-first/mobile-smoke.json)通过画布和拖动，仍报裁剪错误。为 [PlayerCity.Shape](../../sanguo/Assets/Game/Runtime/Presentation/PlayerCityVisuals.cs) 的间接引用增加 [MeshCollider 保留配置](../../sanguo/Assets/Game/Runtime/Platform/link.xml)，保留同一组 81 个流式包并重打播放器。
- [043903 版最终结果](../../artifacts/tests/20261213-041449-splat-materials/mobile-final/mobile-smoke.json)在无头 Chrome 390 × 844 视口内得到 390 × 693.33 的画布。14 项响应均为 200，平移 93 CSS px，MeshCollider 报错为零。仍有 CoreCopy、HDRDebugView 和 FSR Upscaling 不受支持以及 6 次 INVALID_ENUM 警告。地表、植被、城池和部队可见，未出现地表着色器或导航签名错误。第 98 行原始无错断言仍失败。未修改脚本或屏蔽日志。

## 2026-12-12 · MOBILE-01 四境手机试玩

- [复测命令和截图](../../tasks/hex_city/验收/手机试玩发布.md)。390×844 无头 Chrome 进图后单指横拖，地图平移 93 CSS 像素。14 项请求均为 200。
- 无错断言失败。WebGL 报 Hidden/CoreSRP/CoreCopy、Hidden/Universal/HDRDebugView 和 FSR 升采样着色器不受支持，后处理通道跳过，并有 INVALID_ENUM 警告。未见 MeshCollider 或 STALE_NAV。暂未区分模拟 GPU 与真机表现，保留失败判定。

## 2026-12-12 · ART-REVIEW-01 四境两轮验收对照页

- 范围为[高地和底栏对照](../../tasks/art_director/四境双轮对照.html)。通过 PowerShell UTF-8 Here-string 管道 `python -B -` 启动 Playwright Chromium，切换全景和局部，再将安全区宽度由 370 调至 390。
- 首次失败来自测试预期的单位错误。断言写成间隔 8.00 px，实测为 8.67 px。8 个逻辑单位在 390 px 全宽下应乘以 390/360。
- 按现行公式校正断言，产品页面未改。1280 × 996、390 × 844 两个视口均通过三张图片加载、缩放、宽度调节、恢复示例与无横向溢出检查。

## 2026-12-12 · TL02 地图同机位采样

- 命令 `python -B tools/web/measure_terrain_look.py http://127.0.0.1:18776/`。首轮采集四个地貌后因控制台出现 `WebGL: CONTEXT_LOST_WEBGL: loseContext: context lost` 报警，结束断言失败。[保留首轮报告](../../artifacts/tests/20261212-055921-terrain-sample/report.json)
- 初版探针未区分 WebGL 能力探测画布和地图画布。应从导航前记录发生事件的画布，并检查绘制上下文的存活状态。主地图丢失上下文时，采样必须失败。
- [复测通过](../../artifacts/tests/20261212-060323-terrain-sample/report.json)。新探针在导航前监听所有 WebGL 画布，并保留控制台警告。第一个未挂载的匿名画布在 1,072 ms 出现丢失事件，地图画布在 1,581 ms 才创建，四次采样前后均未丢失上下文。没有证据表明是哪个调用触发了该匿名画布的丢失。原版统一层数的首轮结果不用于调档后性能对照。

四境本地战斗已完成 [LB01 界面复测](../../tasks/four_biomes_local_battle/验收/交付证据/smoke.json)、[LB02 前台复核](../../tasks/four_biomes_local_battle/验收/前台容量报告.md)和 [LB03 动作复测](../../tasks/four_biomes_local_battle/验收/交付证据/actions.json)。以下为历史复现条件。前两版构建已送入回收站，当前运行方式见[项目文档](../project-overview/四境本地战斗.md)。

## 2026-12-12 · LB01 四境本地战斗启动

- 命令 `python tools/four_biomes_local_battle/check_web.py artifacts/builds/web/20261212-023354-local-battle`
- [需返工] 应用解析错误。URL 编码的 JSON 含加号表示的空格，WebGL 启动抛出 `ArgumentException: JSON parse error: Invalid value`，未进入 StartRun，面板显示地图和 0 人。此轮 60 秒采样无效。
- 证据 [report.json](../../artifacts/tests/20261212-023938-battle-web-smoke/report.json)。修复输入解析和未开局采样保护，紧凑 JSON 路径另测。
- 紧凑 JSON 复测 [通过](../../artifacts/tests/20261212-024115-battle-web-smoke/report.json)。已补加号还原与异常保护，带加号输入需用新包复测。
- 同次画面核查发现树冠遮挡 1 对 1 接战点，见 [原截图](../../artifacts/tests/20261212-024115-battle-web-smoke/expanded.png)。已调整默认小队中心，等待复验。

## 2026-12-12 · LB02 旧构建路线标识

- 命令 `'[{"warmup":4,"duration":4}]' | python -B tools/four_biomes_local_battle/measure_capacity.py --build artifacts/builds/web/20261212-023354-local-battle --cases - --headless`
- [已完成] 测试数据兼容性。首个版本将未赋值的路线序列化为空串。脚本只对缺少 stateHash 且路线为空的旧包按 Contact 解析。旧样本重放通过，不能作为行军或跨区证据。
- [旧样本](../../artifacts/tests/20261212-024356-battle-capacity/summary.jsonl) 保留原错误状态，未纳入前台性能。

## 2026-12-12 · LB01 复核与 LB02 前台环境

- [已完成] 第二版 [常规复测](../../artifacts/tests/20261212-025007-battle-web-smoke/report.json) 和 [默认 urlencode 加号编码复测](../../artifacts/tests/20261212-025515-battle-web-smoke/report.json) 均通过。接战点已移至空地。
- [已解除] 历史环境问题。在项目根运行 python -B tools/four_biomes_local_battle/measure_capacity.py --build artifacts/builds/web/20261212-024548-local-battle --cases tools/four_biomes_local_battle/tiers.json。16 轮 Windows 前台均为 LockApp，浏览器和 Unity 焦点不足以证明前台。保留 [记录](../../artifacts/tests/20261212-025019-battle-capacity/summary.jsonl)，解锁后重测。

## 2026-12-12 · LB03 胜利后的待机

- 命令 `python -B tools/four_biomes_local_battle/check_actions.py artifacts/builds/web/20261212-024548-local-battle`
- [需返工] 游戏逻辑与表现共用已停的 Tick。红方第 380 步获胜，26 秒仍报 3 队攻击、3 名死亡残影，53 人存活却提交 56 个实例，410 ms 前后中心像素差异为 0。[证据](../../artifacts/tests/20261212-025838-battle-actions/report.json)
- 处理为结算时停队、清目标及攻击态，表现层单独推进结束后的时钟，2 对 1 也使用空地。逻辑时钟保持结算步，暂停时两种时钟均冻结。
- [已完成] 第三版 [验证结果](../../artifacts/tests/20261212-030414-battle-actions/report.json) 显示第 380 步红方获胜，存活和实画均 53。攻击、移动、残影计数均归零，410 ms 后画面差异为 0.66，表现时钟继续推进。

## 2026-12-12 · R-BATTLE、R-WORLD、R-LAB 四境预览复验

每项使用 `python -B -` 内联运行 Python Playwright。Chrome 无头独立上下文，等待 Unity 实际绘制。场景交互通过，严格控制台检查失败。两轮均出现 Hidden/CoreSRP/CoreCopy 和 Hidden/Universal/HDRDebugView 不支持当前 GPU 的日志。主图和画质样板还报告 FSR 升采样与后处理跳过。环境兼容性待确认，未验证手机或硬件渲染。无未捕获的页面异常。

- R-BATTLE 打开 205216 本地战斗，观察红蓝两队交战至平局结算。首轮上缘尚未流送完，复测截图地形完整，顶部亮度标准差 12.535 未达额外的 13 阈值，画面阈值需复核。[两轮记录](../../artifacts/tests/20261212-201900-residue/browser-battle/result.json)
- R-WORLD 打开 18768，确认 210210 响应头、玩家城和地块请求。首轮文件后缀匹配受查询串影响，按 URL 路径判断后复测通过。[网络与日志](../../artifacts/tests/20261212-201900-residue/browser-world/summary.json)
- R-LAB 打开 18776，切换均衡、精细和四个地貌。四个程序资源请求均成功，独立的 favicon.ico 请求返回 404。两次复测均有着色器日志。[对照记录](../../artifacts/tests/20261212-201900-residue/browser-lab/summary.json)

## 2026-12-13 · MS01 纯近战回归特效识别

运行 `python -B tools/four_biomes_local_battle/check_mobile_stress.py --build artifacts/builds/web/20261213-074002-mobile-stress`。[首轮记录](../../artifacts/tests/20261213-074545-mobile-stress/report.json)中弓队、累计齐射均为 0，但纯近战采样期间出现一次 120 索引的绘制脉冲，触发 Volley rendering still active in melee mode。单看索引数无法确认其材质，需区分 UI 与特效绘制后复验。

已解决。[同包复测](../../artifacts/tests/20261213-074916-mobile-stress/report.json)逐项匹配箭尾三角形、箭杆四边形和箭尖三角形的索引。纯近战期间 542 次同索引数量的调用均不匹配箭体结构，真实箭束脉冲为 0，弓兵对照组成功捕获飞行中网格。保留首轮判据失败与两轮独立报告。

## 2026-12-13 · CITY-03 四城回访资源版本

首轮失败，归类为测试对缓存响应的判断有误。执行 `python -B tools/web/check_regional_cities.py http://127.0.0.1:50479/ artifacts/tests/20261213-082034-g3-web-baseline --build 20261213-064856-world-landscape --verify-bundles artifacts/builds/web/20261213-064856-world-landscape/FourBiomesWorld`。打开目录，先到霜岭，再到赤砂。[首轮网络记录](../../artifacts/tests/20261213-082034-g3-web-baseline/regional-smoke.json)显示 tile-5-5.bundle 首次响应为 200，重访返回 304，检查器因未收到第二份完整正文报 Expected full bundle。应在首次正文哈希与构建一致且同 URL、同版本时接受缓存复用，缺少先前验证记录须继续报错。修正判据后复测同版。

第二轮复现时序问题。执行 `python -B tools/web/check_regional_cities.py http://127.0.0.1:50891/ artifacts/tests/20261213-082140-g3-web-baseline --build 20261213-064856-world-landscape --verify-bundles artifacts/builds/web/20261213-064856-world-landscape/FourBiomesWorld`。304 复核通过。转到青篁城时墙体先于细节块可见，[采样记录](../../artifacts/tests/20261213-082140-g3-web-baseline/regional-smoke.json)显示检查时尚未收到城心 tile-2-2.bundle。预期同时确认城心区块和稳定画面，补上就绪条件并保留原轮廓阈值。

第三轮为本地服务环境故障。执行 `python -B tools/web/check_regional_cities.py http://127.0.0.1:51217/ artifacts/tests/20261213-082234-g3-web-baseline --build 20261213-064856-world-landscape --verify-bundles artifacts/builds/web/20261213-064856-world-landscape/FourBiomesWorld`，青篁城应加载 tile-2-2 并显示城墙，[实际超时](../../artifacts/tests/20261213-082234-g3-web-baseline/regional-smoke.json)。将未消费的服务 stderr 管道改为写入 server.log，[同版复跑](../../artifacts/tests/20261213-082342-g3-web-baseline/regional-smoke.json)通过。

三项已解决。保留原有四城轮廓门槛，增加城心就绪检查、同一 URL 的首次 200 哈希与后续 304 复用核对。[最终旧版复测](../../artifacts/tests/20261213-082423-g3-web-baseline/regional-smoke.json)验证 21 份正文和 5 次缓存复用，页面及请求错误为 0。Chrome 软件渲染的 INVALID_ENUM 和 FSR 警告仍在。

## 2026-12-13 MOBILE-01 · 四境 084941 私网版

[整包首测](../../artifacts/tests/20261213-155350-mobile-tailnet/mobile-smoke.json)在同机 Tailscale HTTP 18828 上能进图并平移 93 CSS 像素，但 Cache API 不可用，原服务曾发生连接重置。复现命令为 `python -B tools/web/check_mobile_preview.py http://100.102.125.4:18829/ <输出目录> --build 20261213-084941-world-landscape`，原版改端口为 18828。

分块版 [冷开](../../artifacts/tests/20261213-155538-mobile-tailnet-resume/cold/mobile-smoke.json)、[新标签](../../artifacts/tests/20261213-155538-mobile-tailnet-resume/warm/mobile-smoke.json)及[模拟中断](../../artifacts/tests/20261213-155538-mobile-tailnet-resume/disconnect/mobile-smoke.json)均显示地图并平移 93 CSS 像素。中断注入留下预期网络错误，客户端自动补传该块。HTTP 下不再请求不可用的 Unity Cache API。首两轮各传输 129 块，未证明新标签复用。Chrome 软件渲染仍报告 CoreCopy、HDRDebugView、FSR 不受支持，无错断言失败。未复现真实 iPhone 中继路径。

[独立持久配置](../../artifacts/tests/20261213-155538-mobile-tailnet-resume/persistent.json)刷新命中 129/129 块，分块传输量降至 0 字节。[临时上下文刷新](../../artifacts/tests/20261213-155538-mobile-tailnet-resume/reload.json)只命中 3 块。短暂断线优先留在当前页面自动补传。
