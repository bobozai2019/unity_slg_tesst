using UnityEngine;
using UnityEngine.InputSystem;
using Config = Sanguo.Data.LocalBattleConfig;
using Load = Sanguo.Data.LocalBattleConfig.Load;

namespace Sanguo.Presentation
{
    public sealed partial class LocalBattleBootstrap
    {
        private readonly int[] tiers = { 1, 5, 10, 15, 25, 40, 50 };
        private readonly string[] modes = { "地图", "绘制", "模拟", "对战" };
        private readonly string[] results = { "交战中", "红方胜", "蓝方胜", "平局", "僵局", "超时" };
        private int fps;
        private int Tier => config.redSquads == config.blueSquads ? System.Array.IndexOf(tiers, config.redSquads) : -1;
        internal string SquadDisplay => Tier < 0 ? $"自定义 红{config.redSquads} 蓝{config.blueSquads}" : config.redSquads.ToString();

        internal void SelectTier(Sanguo.Data.LocalBattleConfig target, int count)
        {
            if (System.Array.IndexOf(tiers, count) < 0) throw new System.ArgumentException("无效队数");
            target.redSquads = target.blueSquads = count;
            target.size = TierSize(count);
        }

        private static float TierSize(int count) => count == 1 ? 18 : Mathf.Min(90, 20 + Mathf.Sqrt(count) * 9);

        internal void SetLod(bool value)
        {
            if (config.lod == value) return;
            config.lod = value;
            ResetSampleWindow();
        }
        private float elapsed;
        private int measured;
        private GUIStyle label;
        private bool expanded;
        private float Scale => Mathf.Min(Screen.width / 360f, Screen.height / 520f);
        private float Bottom => Screen.height - Screen.safeArea.yMin - 50 * Scale;

        private Rect Slot(int index)
        {
            return new Rect(Screen.width * .5f + (index % 4 * 87 - 172) * Scale,
                Bottom - index / 4 * 46 * Scale, 83 * Scale, 40 * Scale);
        }

        public bool Consume(Vector2 screen)
        {
            if (hidePanel) return false;
            if (mobileStress)
            {
                repeatAt = Time.unscaledTime + .38f;
                return StressPanel(screen);
            }
            if (expanded)
            {
                var p = new Vector2(screen.x, Screen.height - screen.y);
                for (int i = 0; i < 8; i++)
                {
                    if (!Slot(i).Contains(p)) continue;
                    switch (i)
                    {
                        case 0: TogglePause(); break;
                        case 1: StartRun(); break;
                        case 2: expanded = false; break;
                        case 3: Destroy(this); break;
                        case 4:
                            SelectTier(config, tiers[(Tier + 1) % tiers.Length]);
                            StartRun();
                            break;
                        case 5:
                            config.load = (Load)(((uint)config.load + 1) % 4);
                            StartRun();
                            break;
                        case 6: SetLod(!config.lod); break;
                        case 7: config.holdStrength = !config.holdStrength; StartRun(); break;
                    }
                    return true;
                }
                return false;
            }
            if (screen.y > Screen.safeArea.yMin + Scale * 56) return false;
            expanded = true;
            return true;
        }

        private void Update()
        {
            if (hidePanel) return;
            if (mobileStress && repeating && Time.unscaledTime >= repeatAt)
            {
                var touch = Touchscreen.current?.primaryTouch;
                var mouse = Mouse.current;
                if (touch != null && touch.press.isPressed) StressPanel(touch.position.ReadValue(), true);
                else if (mouse != null && mouse.leftButton.isPressed) StressPanel(mouse.position.ReadValue(), true);
                else repeating = false;
                repeatAt = Time.unscaledTime + .068f;
            }
            elapsed += Time.unscaledDeltaTime;
            measured++;
            if (elapsed < .4f) return;
            fps = Mathf.RoundToInt(measured / elapsed);
            elapsed = measured = 0;
            if (mobileStress) RefreshStressReadout();
        }

        private void Box(Rect rect, string text, bool active = false)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0,
                active ? new Color(.04f,.37f,.34f,.96f) : new Color(.055f,.11f,.15f,.92f), 0, 8 * Scale);
            GUI.Label(rect, text, label);
        }

        private void OnGUI()
        {
            if (hidePanel || !world || Event.current.type != EventType.Repaint) return;
            label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = city ? city.font : null };
            if (mobileStress)
            {
                StressPanel(null);
                return;
            }
            label.fontSize = Mathf.Max(10, Mathf.RoundToInt(14 * Scale));
            label.normal.textColor = Color.white;
            string state = Paused ? "暂停" : Session == null ? "地图" : results[(int)Session.Result];
            float top = Screen.height - Screen.safeArea.yMax + 8 * Scale;
            Box(new Rect(Screen.width * .5f - 172 * Scale, top, 344 * Scale, 54 * Scale),
                Error ?? $"{fps} FPS     红 {red} 队    {state}    蓝 {blue} 队\n存活 {alive}    在屏 {Troops?.Visible ?? 0}    实画 {Troops?.Drawn ?? 0}    旗 {Troops?.Flags ?? 0}");
            if (!expanded)
            {
                Box(new Rect(Screen.width * .5f - 70 * Scale, Bottom, 140 * Scale, 40 * Scale), "战斗测试", true);
                return;
            }
            Box(Slot(0), Paused ? "继续" : "暂停", true);
            Box(Slot(1), "重开");
            Box(Slot(2), "收起");
            Box(Slot(3), "退出");
            Box(Slot(4), Tier < 0 ? "自定→各1" : $"{(config.redSquads + config.blueSquads) * 36} 人", true);
            Box(Slot(5), (uint)config.load < modes.Length ? modes[(int)config.load] : "未知模式");
            Box(Slot(6), config.lod ? "分级" : "全员");
            Box(Slot(7), config.holdStrength ? "锁兵力" : "减员");
        }

        private static readonly (int squads, int members, float size, float spacing)[] Populations =
        {
            (1, 1, 8, .64f), (1, 36, TierSize(1), .64f), (5, 36, TierSize(5), .64f), (10, 36, TierSize(10), .64f),
            (25, 36, TierSize(25), .64f), (50, 36, TierSize(50), .64f), (100, 36, 84, .45f), (200, 37, 88, .35f)
        };
        private static readonly string[] Categories = { "兵力", "战斗", "渲染", "采样", "远程", "箭效" };
        private static readonly string[] Routes = { "就地接敌", "行军接敌", "镜头巡游" };
        private static readonly string[] Loads = { "仅地图", "仅绘制", "仅模拟", "完整对战" };
        private static readonly Color Ink = new(.045f, .11f, .15f, .96f);
        private static readonly Color Tile = new(.14f, .27f, .29f);
        private static readonly Color Accent = new(.09f, .36f, .32f);
        private static readonly Color Gold = new(1f, .84f, .51f);
        private Config draft;
        private int category;
        private bool draftMesh, repeating;
        private float repeatAt;
        private Rect repeatBounds;
        private string liveText, sampleText;

        private void RefreshStressReadout()
        {
            string state = Paused ? "已暂停" : Session == null ? "地图" : results[(int)Session.Result];
            string renderer = Troops == null ? "无绘制" : Troops.Instanced ? "实例化" : "网格";
            liveText = $"{fps} FPS     存活 {alive}     实画 {Troops?.Drawn ?? 0}\n" +
                $"红 {red} 队    {state}    蓝 {blue} 队    {renderer}";
            double seconds = Time.realtimeSinceStartupAsDouble - readyAt;
            if (Error != null) sampleText = Error;
            else if (LastSample != null)
            {
                var s = LastSample;
                sampleText = $"均帧 {s.fps:F1}    P95 {s.p95:F1} ms    P99 {s.p99:F1} ms\n" +
                    $"托管堆峰值 {s.peakHeapMiB:F1} MB    GC {s.collections}    超50ms {s.over50}";
            }
            else if (Paused) sampleText = "已暂停，继续后重新预热采样";
            else
            {
                string stage = seconds < 0 ? $"预热剩余 {Mathf.CeilToInt((float)-seconds)} 秒"
                    : $"采样 {Mathf.Min(config.duration, (float)seconds):0} / {config.duration:0} 秒";
                sampleText = $"弓队 {Session?.ArcherSquads ?? 0}    齐射 {Session?.Volleys ?? 0} 次    本轮 {Session?.LastVolleyArrows ?? 0} 箭\n" +
                    $"{stage}    在屏 {Troops?.Visible ?? 0}    批次 {Troops?.Batches ?? 0}";
            }
        }

        // Consume supplies a bottom-left pointer. Repaint uses exactly the same safe-area rectangles.
        private bool StressPanel(Vector2? screen, bool repeat = false)
        {
            Rect area = Screen.safeArea;
            float scale = Mathf.Min(WorldHudLayout.Current.Scale, area.height / 555f);
            if (scale <= 0) return false;
            float left = area.center.x - 180 * scale;
            float bottom = Screen.height - area.yMin - 14 * scale;
            bool draw = !screen.HasValue;
            Vector2 p = screen.GetValueOrDefault();
            p.y = Screen.height - p.y;
            if (!draw)
            {
                repeating = false;
                if (repeat && !repeatBounds.Contains(p)) return true;
            }
            Rect Cell(float x, float y, float w, float h = 44) =>
                new(left + x * scale, bottom + y * scale, w * scale, h * scale);

            void Fill(Rect rect, Color color)
            {
                if (draw) GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill,
                    true, 0, color, 0, 8 * scale);
            }

            void Text(Rect rect, string value, int size = 15, bool accent = false)
            {
                if (!draw) return;
                label.fontSize = Mathf.Max(9, Mathf.RoundToInt(size * scale));
                label.normal.textColor = accent ? Gold : Color.white;
                GUI.Label(rect, value, label);
            }

            bool Button(Rect rect, string value, bool selected = false, bool step = false, int size = 15)
            {
                Fill(rect, selected ? Accent : Tile);
                Text(rect, value, size, selected);
                if (draw || !rect.Contains(p) || (repeat && !step)) return false;
                if (step)
                {
                    repeating = true;
                    repeatBounds = rect;
                }
                return true;
            }

            Rect header = new(left + 8 * scale, Screen.height - area.yMax + 8 * scale, 344 * scale, 94 * scale);
            if (draw)
            {
                if (liveText == null) RefreshStressReadout();
                Fill(header, Ink);
                Text(new Rect(header.x, header.y + 3 * scale, header.width, 46 * scale), liveText);
                Text(new Rect(header.x, header.y + 48 * scale, header.width, 43 * scale), sampleText, 13, true);
            }

            if (draft == null)
            {
                if (Button(Cell(8, -46, 86, 46), Paused ? "继续" : "暂停"))
                    TogglePause();
                else if (Button(Cell(99, -46, 86, 46), "重开"))
                    StartRun();
                else if (Button(Cell(190, -46, 162, 46), "压测参数", true))
                {
                    draft = JsonUtility.FromJson<Config>(JsonUtility.ToJson(config));
                    draftMesh = forceMesh;
                    category = 0;
                }
                else return header.Contains(p) || Cell(8, -46, 344, 46).Contains(p);
                RefreshStressReadout();
                return true;
            }

            Fill(Cell(6, -426, 348, 434), Ink);
            int total = (draft.redSquads + draft.blueSquads) * draft.members;
            Text(Cell(12, -425, 156, 36), $"待应用  {total} 人", 16, true);
            Text(Cell(168, -425, 180, 36), "长按加减可连续调整", 13);
            for (int i = 0; i < Categories.Length; i++)
                if (Button(Cell(14 + i * 56, -386, 52), Categories[i], category == i))
                    category = i;

            float Row(int i) => -334 + i * (category == 0 || category == 4 ? 47 : 58);

            float Number(int row, string name, float value, float min, float max, float step = 1, string suffix = "")
            {
                float y = Row(row);
                Text(Cell(10, y, 132), name, 14);
                Text(Cell(193, y, 102), value.ToString("0.##") + suffix, 17, true);
                int direction = Button(Cell(143, y, 48), "-", false, true, 22) ? -1 :
                    Button(Cell(297, y, 48), "+", false, true, 22) ? 1 : 0;
                if (direction == 0) return value;
                float next = Mathf.Round((value + step * direction) * 100) / 100;
                return Mathf.Clamp(next, min, max);
            }

            bool Option(int row, string name, string value)
            {
                Text(Cell(10, Row(row), 132), name, 14);
                return Button(Cell(143, Row(row), 202), value + "   >");
            }

            switch (category)
            {
                case 0:
                    for (int i = 0; i < Populations.Length; i++)
                    {
                        var (squads, members, size, spacing) = Populations[i];
                        int count = squads * members * 2;
                        bool selected = draft.redSquads == squads && draft.blueSquads == squads && draft.members == members;
                        if (!Button(Cell(14 + i % 4 * 84, Row(i / 4), 80), count.ToString(), selected)) continue;
                        draft.redSquads = draft.blueSquads = squads;
                        draft.members = members;
                        draft.size = size;
                        draft.spacing = spacing;
                    }
                    draft.redSquads = (int)Number(2, "红方队数", draft.redSquads, 1, 200);
                    draft.blueSquads = (int)Number(3, "蓝方队数", draft.blueSquads, 1, 200);
                    draft.members = (int)Number(4, "每队人数", draft.members, 1, 37);
                    if (Option(5, "伤亡规则", draft.holdStrength ? "锁定兵力" : "正常减员"))
                        draft.holdStrength = !draft.holdStrength;
                    break;
                case 1:
                    draft.speed = Number(0, "行军速度", draft.speed, .5f, 6, .1f);
                    draft.attackRange = Number(1, "攻击距离", draft.attackRange, 2, 6, .1f);
                    draft.attackTicks = (int)Number(2, "攻击间隔 / 步", draft.attackTicks, 1, 60);
                    draft.damage = (int)Number(3, "单次伤害", draft.damage, 1, 37);
                    draft.ordersPerTick = (int)Number(4, "每步指令数", draft.ordersPerTick, 1, 50);
                    break;
                case 2:
                    draft.size = Number(0, "镜头半高", draft.size, 8, 120);
                    draft.spacing = Number(1, "阵型间距", draft.spacing, .3f, 1, .05f);
                    if (Option(2, "远景分级", draft.lod ? "开启" : "关闭")) draft.lod = !draft.lod;
                    if (Option(3, "绘制方式", draftMesh ? "强制网格" : "优先实例化")) draftMesh = !draftMesh;
                    if (Option(4, "目标帧率", $"{draft.targetFps} FPS")) draft.targetFps = draft.targetFps == 30 ? 60 : 30;
                    break;
                case 3:
                    if (Option(0, "负载模式", Loads[(int)draft.load])) draft.load = (Load)(((int)draft.load + 1) % Loads.Length);
                    if (Option(1, "测试路线", Routes[(int)draft.route])) draft.route = (Config.Route)(((int)draft.route + 1) % Routes.Length);
                    draft.timeScale = Number(2, "模拟倍速", draft.timeScale, .25f, 3, .25f);
                    draft.warmup = Number(3, "预热 / 秒", draft.warmup, 0, 60);
                    draft.duration = Number(4, "采样 / 秒", draft.duration, 5, 300);
                    break;
                case 4:
                    draft.redArcherPercent = (int)Number(0, "红方弓队占比", draft.redArcherPercent, 0, 100, 10, "%");
                    draft.blueArcherPercent = (int)Number(1, "蓝方弓队占比", draft.blueArcherPercent, 0, 100, 10, "%");
                    draft.archerRange = Number(2, "弓队射程", draft.archerRange, 3, 24, .5f);
                    draft.flightTicks = (int)Number(3, "飞行步数", draft.flightTicks, 3, 18);
                    draft.arrowsPerVolley = (int)Number(4, draft.archersPerArrow == 0 ? "每队箭数 · 0 关" : "每队上限 · 0 关",
                        draft.arrowsPerVolley, 0, 12);
                    if (draft.redSquads == 1 && draft.blueSquads == 1)
                    {
                        string angle = draft.duelAngle == 0 ? "纵向" : draft.duelAngle == 45 ? "斜向" : "横向";
                        if (Option(5, "对射方向", angle)) draft.duelAngle = (draft.duelAngle + 45) % 135;
                    }
                    else Text(Cell(10, Row(5), 338), "对射方向仅在双方各一队时可调", 14);
                    break;
                case 5:
                    bool off = draft.arrowsPerVolley == 0;
                    bool auto = draft.archersPerArrow > 0;
                    if (Option(0, "箭雨模式", off ? "关闭" : auto ? "按存活人数" : "固定数量"))
                    {
                        if (off)
                        {
                            draft.arrowsPerVolley = 12;
                            if (!auto) draft.archersPerArrow = 3;
                        }
                        else if (auto) draft.archersPerArrow = 0;
                        else draft.arrowsPerVolley = 0;
                    }
                    draft.archersPerArrow = (int)Number(1, "每箭人数 · 0 固定", draft.archersPerArrow, 0, 10);
                    draft.arrowsPerVolley = (int)Number(2, auto ? "每队箭数上限" : "每队固定箭数",
                        draft.arrowsPerVolley, 0, 12);
                    draft.arcHeight = Number(3, "弧线高度", draft.arcHeight, .3f, 2, .1f);
                    draft.arrowSpread = Number(4, "箭束散布", draft.arrowSpread, 0, 2, .1f);
                    break;
            }
            if (Button(Cell(14, -46, 76, 46), "取消")) draft = null;
            else if (Button(Cell(95, -46, 100, 46), "恢复最低"))
            {
                draft = Config.Minimum();
                draftMesh = false;
                category = 0;
            }
            else if (Button(Cell(200, -46, 146, 46), "应用并重开", true))
            {
                config = draft;
                forceMesh = draftMesh;
                draft = null;
                StartRun();
                RefreshStressReadout();
            }
            return true;
        }
    }
}
