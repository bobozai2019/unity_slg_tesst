# GM 调试系统

在 Unity 中打开 FourBiomesWorld 并进入 Play。左上角 GM 可在主图、内城和独立战斗中打开。切换战斗使用 Sanguo > Battle > Local Battle Test。隔离城建测试使用 Sanguo > GM > Play Isolated City。该入口从初始布局开始，退出 Play 丢弃所有城建写入。普通 Play 仍读写用户原有存档，GM 的升级命令在普通 Play 禁用。

## 新系统接入

1. 在 [GMConfig.json](../../sanguo/Assets/Game/Content/Definitions/GM/GMConfig.json) 的 modules 数组下加入模块。已有模块只追加 items。模块和调试项分别提供 id、name、sort，局部 id 不含点。全局键由二者以点连接。
2. 在对应模块的组件准备完成后向 GMManager 注册。已有模块在其注册方法增加回调，参考 [GMWorldModules](../../sanguo/Assets/Game/Runtime/Presentation/GMWorldModules.cs)。独立挂载的组件在 Start 或就绪事件取得注册器，在禁用或销毁时 Dispose，重新启用时重新注册。GM 代码使用 UNITY_EDITOR || SANGUO_GM 条件编译。配置不执行反射、脚本或任意命令。
3. 添加 EditMode 类型与边界测试、PlayMode 操作测试。配置随下一次 Play 或内测构建加载。重复键、缺少回调和类型不符会禁用对应项，配置文件无法解析会关闭 GM 并记录原因。

例如为新的测试模块增加一条计数命令，在 modules 中加入以下对象。

```json
{
  "id": "example", "name": "示例", "sort": 90,
  "items": [{
    "id": "add", "name": "增加计数", "group": "计数器", "kind": "Command",
    "type": "Number", "valueType": "Int", "defaultValue": "1",
    "min": "1", "max": "3", "step": "1", "scope": "Global",
    "applyMode": "Submit", "confirm": true, "enabled": true, "sort": 10
  }]
}
```

对应组件的局部注册示例使用会话内的计数变量。每次确认后累加一次。

```csharp
#if UNITY_EDITOR || SANGUO_GM
private Sanguo.Presentation.GMRegistry registration;
private int total;

private void Start()
{
    var gm = Sanguo.Presentation.GMManager.Instance;
    if (!gm) return;
    registration = gm.Register("example");
    registration.Command<int>("add", count => total += count);
}

private void OnDestroy() => registration?.Dispose();
#endif
```

## 字段与生效时机

| 字段 | 规则 |
|---|---|
| kind | Setting 读取并修改实际值。Command 只在提交时执行。ReadOnly 仅读取 |
| type | Toggle、Button、Number、Slider、Dropdown、Input、Vector2、Label |
| valueType | Bool、Int、Float、String、Vector2、None。无参按钮用 None 和 Command 的无参重载 |
| scope | Global、World、City、LocalBattle。业务检查函数返回 null 表示可用，否则显示原因。执行前再次检查 |
| applyMode | Immediate 即时，Submit 显式提交，Restart 暂存并批量重开，None 只读 |
| confirm | 普通操作显示二次确认，重开类统一确认一次 |
| defaultValue、min、max、step | 字符串，默认值只用于命令，数值使用英文小数点。指定 step 时，数值须从 min（缺省为 0）递增整数个步长。手输和滑条共用校验，步长 1 不接受 999.0005。Vector2 使用世界 X,Z |
| options | 下拉选项为 label、value 字符串对。自定义值可回显，重新选择只能使用表中合法值 |
| enabled、description | enabled 必须为 true 才显示。description 用于补充操作说明 |

重开类由 Staged 注册显示函数，并通过 Batch 注册模块提交回调。一次只暂存一个模块，回调字典使用局部 id，提交前合并最新实际配置。参考 [GMBattleModule](../../sanguo/Assets/Game/Runtime/Presentation/GMBattleModule.cs)。修改队数与分级的顺序不会使分级回退。切换战局时丢弃旧草稿。纯地图没有队伍，绘制模式无攻防，模拟模式无远景分级。锁兵力仅限可交战的模拟和对战模式。出错时可以重试或退出。

## 内部构建与验证

在已有 81 份匹配的地形包时，选择 Sanguo > GM > Build World Web 或 Build Battle Web。输出在 artifacts/builds/web 下，分别以 -world-landscape-gm 和 -local-battle-gm 结尾。通过 python -B tools/web/launch_battle.py --build 指定含 index.html 的目录，主图额外传入 --field。默认启动器只选普通包。GM 内测包使用临时城建档，不用于发行。正式构建不定义 SANGUO_GM，不绑定 GMConfig.json。独立战斗无界面采样使用 benchmark=1&hud=0。

在 sanguo 运行 unity command test run --mode all --filter Sanguo.Tests.GM --async-tests true，按返回编号查询 test status。核对入口、滑动、键盘、收起防穿透、待提交值和真实战局。对内测和普通 WebGL 分别核对入口与表引用，手机键盘和触屏需单独验证。
