# 四境本地战斗弓手

原创弓手使用短檐笠、皮箭囊和亮铜短弓，与深铠持盾的近战兵区分。几何、配色和步态均由项目脚本生成。预备、搭箭、张弓、松弦和复位按八帧制作，发射时机由项目原有模拟步驱动。

从仓库根执行 `python -B tools/art/generate_unit_sprites.py --role archer`。三个 [独立动作原稿](./) 各以八列放八帧、五行放 N、NW、W、SW、S，镜像交给运行时。源片以脚下基准点裁切，保留 64 px 每逻辑单位、左下归一化脚点和 93 px 图集格距。输出 `LocalArchers.png` 和 `LocalArchersFrames.json`，保持 Unity 资源名及导入规则。来源、裁框和哈希见 [C8](C8.json)。

[战斗工具](../../../../sanguo/Assets/Game/Editor/BattleTools/LocalBattleTools.cs) 在 Web 压测入口绑定该组图集和帧表。主图和普通近战沿用独立的 [近战兵图集](../README.md)。视觉验收检查侧向张弓、镜像、双方颜色和脚点；箭数、伤害与阵型由模拟层验证。
