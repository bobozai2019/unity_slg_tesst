using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed partial class WorldTroops
    {
        private static readonly Color Blue = new(.11f, .66f, 1f);
        private static readonly Color Red = new(1f, .31f, .18f);
        private static readonly Color Gold = new(1, .83f, .38f);
        private static readonly Color Ink = new(.045f, .105f, .15f, .94f);
        private GUIStyle text;
        private readonly string[] numbers = new string[37];
        private readonly string[] cardText = new string[2];
        private readonly System.Collections.Generic.List<Vector3> pathSamples = new();
        private readonly System.Collections.Generic.List<Rect> tipObstacles = new(8);
        internal bool ShowingOrderPreview => isActiveAndEnabled && Dragging && moved && Active;
        private FormationMovePreview paintedRoute;

        private void SampleTerrainPath()
        {
            if (ReferenceEquals(paintedRoute,preview)) return;
            paintedRoute = preview;
            pathSamples.Clear();
            var points = preview.route.waypoints;
            for (int i=1;i<points.Count;i++)
            {
                var first = points[i-1];
                var last = points[i];
                if (Arena.grid != null && first.surfaceId == "ground" && last.surfaceId == "ground")
                {
                    int pieces = Mathf.CeilToInt(Vector3.Distance(first.uvh,last.uvh));
                    for (int j=1;j<pieces;j++)
                        pathSamples.Add(WorldPoint(Vector3.Lerp(first.uvh,last.uvh,j/(float)pieces)));
                }
                pathSamples.Add(WorldPoint(last.uvh));
            }
        }
        private readonly int[] cardKeys = { -1, -1 };
        private float Scale => WorldHudLayout.Current.Scale;

        private static Vector2 GuiPoint(Vector2 screen) => new(screen.x, Screen.height - screen.y);
        private Rect Card(int index) => WorldHudLayout.Current.TroopCard(index);

        private Rect Badge(Vector2 anchor)
        {
            float dy = Mathf.Max(12 * Scale, 1.9f * view.pixelHeight / (2 * view.orthographicSize));
            return new Rect(anchor.x - 15 * Scale, Screen.height - anchor.y - dy - 16 * Scale,
                30 * Scale, 16 * Scale);
        }

        private void Box(Rect r, Color color, float radius = 5)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius * Scale);
        }

        private void Label(Rect r, string value, int size, Color color)
        {
            text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = city.font,
                padding = new RectOffset() };
            text.fontSize = Mathf.Max(9, Mathf.RoundToInt(size * Scale));
            text.normal.textColor = color;
            GUI.Label(r, value, text);
        }

        private static void Segment(Vector2 a, Vector2 b, Color color, float s)
        {
            var delta = b - a;
            if (delta.sqrMagnitude < 1) return;
            var original = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            float length = delta.magnitude;
            GUI.DrawTexture(new Rect(a.x, a.y - 2*s, length, 4*s), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, Ink, 0, 0);
            GUI.DrawTexture(new Rect(a.x, a.y - s, length, 2*s), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, color, 0, 0);
            GUI.matrix = original;
        }

        private static void Landing(Vector2 end, Color color, float s, bool invalid)
        {
            void Ring(float radius, float width, Color tint)
            {
                float r = s * radius;
                GUI.DrawTexture(new Rect(end.x - r, end.y - r, 2*r, 2*r), Texture2D.whiteTexture,
                    ScaleMode.StretchToFill, true, 0, tint, width * s, r);
            }
            Ring(8, 4, Ink);
            Ring(7, 2, color);
            if (!invalid) return;
            var d = new Vector2(4*s, 4*s);
            Segment(end - d, end + d, color, s);
            d.y = -d.y;
            Segment(end - d, end + d, color, s);
        }

        private Vector2 DrawPath(Vector2 end, bool valid, Color color, float s)
        {
            Vector2 a = GuiPoint(ScreenPoint(Session.units[selected].position));
            Vector2 approach = a;
            float rim = 6*s;
            if (valid)
            {
                SampleTerrainPath();
                // Merge nearly straight runs before drawing the HUD.
                Vector2 previous = a;
                for (int i=0;i<pathSamples.Count;i++)
                {
                    Vector2 b = GuiPoint(view.WorldToScreenPoint(pathSamples[i]));
                    // The last terrain point often lands inside the ring. Stop the
                    // stroke at its rim and keep the marker centre unobscured.
                    if (i == pathSamples.Count - 1 && (b-end).sqrMagnitude <= rim*rim) break;
                    Vector2 delta = b-a, offset = previous-a;
                    float cross = delta.x*offset.y-delta.y*offset.x;
                    if (cross*cross > .16f*delta.sqrMagnitude || Vector2.Dot(offset,b-previous)<0)
                    {
                        Segment(a, previous, color, s);
                        if ((a-end).sqrMagnitude > 400*s*s) approach = a;
                        a = previous;
                    }
                    previous = b;
                }
                if ((previous-end).sqrMagnitude > rim*rim)
                {
                    Segment(a, previous, color, s);
                    if ((a-end).sqrMagnitude > 400*s*s) approach = a;
                    a = previous;
                }
            }
            Segment(a, Vector2.MoveTowards(end, a, rim), color, s);
            return (a-end).sqrMagnitude > 400*s*s ? a : approach;
        }

        private void DrawTarget(Vector2 end, Vector2 approach, bool valid, Color color, float s)
        {
            Landing(end, color, s, !valid);
            Vector2 marker = GuiPoint(view.WorldToScreenPoint(city.Position));
            tipObstacles.Add(new Rect(marker.x - 16*s, marker.y - 18*s, 32*s, 36*s));
            Rect tip = WorldHudLayout.Current.OrderTip(end, approach, tipObstacles);
            Box(tip, Ink);
            Label(tip, valid ? enemy >= 0 ? "松开攻击" : "松开行军" : "无法到达", 12, color);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !Active) return;
            float s = Scale;
            GUI.color = Color.white;
            tipObstacles.Clear();
            bool drawing = Dragging && moved;
            bool valid = preview != null && preview.accepted;
            Color ink = valid ? enemy >= 0 ? Gold : Blue : Red;
            Vector2 end = GuiPoint(pointer);
            // Keep the line behind the troop counts and the target above them.
            Vector2 approach = drawing ? DrawPath(end, valid, ink, s) : default;
            if (!world.OverviewOnly && view.orthographicSize < 90)
            {
                for (int i = 0; i < Session.units.Length; i++)
                {
                    var unit = Session.units[i];
                    if (unit.count <= 0) continue;
                    Vector2 p = ScreenPoint(unit.position);
                    if (!view.pixelRect.Contains(p)) continue;
                    var r = Badge(p);
                    if (drawing)
                        tipObstacles.Add(new Rect(r.x - s, r.y - s, r.width + 2*s, r.height + 4*s));
                    Box(r, selected == i || enemy == i ? Gold : unit.team == 1 ? Blue : Red);
                    r = new Rect(r.x + s, r.y + s, r.width - 2 * s, r.height - 2 * s);
                    Box(r, Ink);
                    if(Session.nav.Map.singleLayer)
                    {
                        float fraction=unit.count/(unit.team==1 ? 36f : 18f);
                        Box(new Rect(r.x,r.yMax,r.width,2*s),Ink,0);
                        Box(new Rect(r.x,r.yMax,r.width*fraction,2*s),unit.team==1 ? Blue : Red,0);
                    }
                    Label(r, numbers[unit.count] ??= unit.count.ToString(), 11, Color.white);
                }
            }
            if (drawing)
            {
                DrawTarget(end, approach, valid, ink, s);
#if UNITY_EDITOR
                PreviewPainted?.Invoke(pointer,preview != null && preview.accepted,
                    preview == null ? "INVALID_TARGET" : preview.reason);
#endif
            }
            if (Session.Result != LocalBattleSession.Outcome.Running)
            {
                var banner = new Rect(Screen.width / 2f - 66*s, Screen.height - Screen.safeArea.yMax + 12*s, 132*s, 30*s);
                Box(banner, Ink);
                Label(banner, Session.Result == LocalBattleSession.Outcome.Blue ? "敌军已肃清" :
                    Session.Result == LocalBattleSession.Outcome.Draw ? "双方战平" : "我军战败", 15, Gold);
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                var unit = Session.units[i];
                var r = Card(i);
                Box(r, selected == i ? Gold : unit.count > 0 ? Blue : Color.gray, 9);
                Box(new Rect(r.x + s, r.y + s, r.width - 2*s, r.height - 2*s), Ink, 8);
                Label(new Rect(r.x, r.y + 2*s, r.width, 19*s), i == 0 ? "一队" : "二队", 13, Color.white);
                int key = unit.action * 37 + unit.count;
                if (key != cardKeys[i])
                {
                    cardKeys[i] = key;
                    string state = unit.action == 2 ? "交战" : unit.action == 1 ? "行军" : "待命";
                    cardText[i] = unit.count == 0 ? "阵亡" : state + " " + unit.count;
                }
                Label(new Rect(r.x, r.y + 19*s, r.width, 18*s), cardText[i], 11, unit.action == 2 ? Gold : Color.white);
                if (unit.count > 0) Box(new Rect(r.x + 6*s, r.yMax - 7*s, 50*s * unit.count / 36, 3*s), Blue);
            }
            bool rejected = Time.unscaledTime < rejectedUntil;
            if (!Dragging && (rejected || Session.Tick < 140))
            {
                var tip = new Rect(Screen.width / 2f - 109*s, Screen.height - Screen.safeArea.yMin - 92*s, 218*s, 24*s);
                Box(tip, Ink);
                Label(tip, rejected ? rejection : "拖动蓝队行军，拖到红队攻击", 12, rejected ? Gold : Color.white);
            }
        }
    }
}
