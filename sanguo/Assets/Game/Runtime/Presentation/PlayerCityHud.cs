using Sanguo.Data;
using Sanguo.Streaming;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed partial class PlayerCity
    {
        private float Scale => WorldHudLayout.Current.Scale;
        private bool directoryOpen;
        private bool DirectoryVisible => !inside && !relocating && CanDeploy && !HideCityControls &&
            FrontierArena?.systemCities?.Length > 1 && !(orderView && orderView.ShowingOrderPreview);

        private bool HandleDirectory(Vector2 point, bool press)
        {
            if (!DirectoryVisible) return false;
            var hud = WorldHudLayout.Current;
            if (hud.CityDirectory.Contains(point))
            {
                if (press) directoryOpen = !directoryOpen;
                return true;
            }
            if (!directoryOpen) return false;
            var cities = FrontierArena.systemCities;
            for (int i = 0; i < cities.Length; i++)
            {
                if (!hud.Landmark(i).Contains(point)) continue;
                if (press)
                {
                    directoryOpen = false;
                    Vector2 center = cities[i].Center - FrontierArena.grid.Origin;
                    var target = FrontierArena.World(center.x, center.y) + Vector3.up * 2;
                    // Frame both corners on tall portrait screens, without moving a squad.
                    float width = 24.5f;
                    foreach (var part in cities[i].Parts)
                        foreach (var vertex in part.Polygon)
                            width = Mathf.Max(width, Mathf.Abs(vertex.x - cities[i].Center.x) + 4.8f);
                    world.FlyTo(target, Mathf.Max(36, width / view.aspect), BiomeWorldStreaming.FocusTarget.SystemCity);
                }
                return true;
            }
            if (press) directoryOpen = false;
            return false;
        }

        private void DrawDirectory()
        {
            var hud = WorldHudLayout.Current;
            Panel(hud.CityDirectory, directoryOpen ? "收起" : "城池", true);
            if (!directoryOpen) return;
            var cities = FrontierArena.systemCities;
            Vector3 focus = world.Focus;
            for (int i = 0; i < cities.Length; i++)
            {
                var landmark = cities[i];
                bool current = Vector2.Distance(new Vector2(focus.x, focus.z), landmark.Center) < 8;
                string shape = landmark.Corners.Count switch
                {
                    8 => "八角",
                    4 => Mathf.Abs(landmark.Corners[1].x - landmark.Corners[0].x) < .01f ? "方形" : "梯形",
                    _ => "六角"
                };
                Panel(hud.Landmark(i), shape + "  ·  " + landmark.DisplayName, current);
            }
        }
        private bool Management => inside && CanDeploy && !relocating && selected < 0 && upgrade == null;
        private Rect Button(int index) => Management ? WorldHudLayout.Current.ManagementButton(index) :
            WorldHudLayout.Current.CityButton(index);

        public bool OverButton(Vector2 screen)
        {
            Vector2 point = new Vector2(screen.x, Screen.height - screen.y);
            if (HandleDirectory(point, false)) return true;
            if (catalogOpen) return Button(0).Contains(point) || WorldHudLayout.Current.BuildingCatalog.Contains(point);
            return Button(0).Contains(point) || Button(1).Contains(point) ||
                (Management && Button(3).Contains(point)) || (ShowThird && Button(2).Contains(point));
        }

        private bool ShowThird => Management || (inside && selected >= 0 && !Constructing &&
            layout.buildings[selected].type == 14);

        public bool PressButton(Vector2 screen)
        {
            Vector2 point = new Vector2(screen.x, Screen.height - screen.y);
            if (HandleDirectory(point, true)) return true;
            bool first = Button(0).Contains(point);
            if (catalogOpen)
            {
                if (first) { Cancel(); return true; }
                var hud = WorldHudLayout.Current;
                if (!hud.BuildingCatalog.Contains(point)) return false;
                for (int i = 0; i < HexHomeLayout.BuildTypeCount; i++)
                {
                    if (!hud.BuildingCard(i).Contains(point)) continue;
                    int type = HexHomeLayout.FirstBuildType + i;
                    int existing = System.Array.FindIndex(layout.buildings, b => b.type == type);
                    if (existing >= 0)
                    {
                        catalogOpen = false;
                        selected = existing;
                        SelectCells(layout.buildings[existing]);
                        FrameBuilding(layout.buildings[existing]);
                    }
                    else if (!BeginConstruction(type)) catalogError = "空间不足，请移动建筑或扩建";
                    break;
                }
                return true;
            }
            if (Management && Button(3).Contains(point))
            {
                catalogOpen = true;
                catalogError = null;
                return true;
            }
            if (ShowThird && Button(2).Contains(point))
            {
                if (selected >= 0) RotateSelected();
                else PreviewUpgrade(true);
                return true;
            }
            if (!first && !Button(1).Contains(point)) return false;
            if (home?.State == null) return true;
            if (!CanDeploy && !relocating)
            {
                if (home.NeedsSite)
                {
                    if (!first) BeginRelocation();
                    else home.RefreshSite();
                }
                else if (first) world.FlyCity(Position, false);
                else if (home.Commit(null, null, home.SiteRevision, home.State.sequence, "migrate-v1")) Place();
                return true;
            }
            if (moving || relocating || upgrade != null)
            {
                if (first) Cancel();
                else Confirm();
            }
            else if (selected >= 0)
            {
                if (first) Cancel();
                else MoveBuilding(layout.buildings[selected].Center);
            }
            else if (first)
            {
                if (inside) world.FlyCity(Position, false);
                else ReturnHome();
            }
            else if (inside) PreviewUpgrade(false);
            else BeginRelocation();
            return true;
        }

        private GUIStyle label;

        private static string BuildingName(int type) => type switch
        {
            1 => "市政厅",
            7 => "工人小屋",
            9 => "兵营",
            14 => "医院",
            15 => "仓库",
            29 => "公告牌",
            30 => "集市",
            31 => "客栈",
            32 => "书院",
            33 => "磨坊",
            34 => "农庄",
            35 => "染坊",
            36 => "茶亭",
            37 => "水井",
            38 => "鼓楼",
            39 => "花圃",
            _ => "绿植"
        };

        private Rect CityLabel(Vector3 pixel)
        {
            float dy = Strategic ? Screen.height * .036f : Mathf.Min(Screen.height * .32f, 4 * Screen.height / view.orthographicSize);
            return new Rect(pixel.x - 32 * Scale, Screen.height - pixel.y + dy, 64 * Scale, 30 * Scale);
        }
        private void Panel(Rect rect, string title, bool accent = false)
        {
            Color border = accent ? new Color(1,.82f,.46f) : new Color(.79f,.84f,.72f,.9f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, border, 0, 12 * Scale);
            rect = new Rect(rect.x + Scale, rect.y + Scale, rect.width - 2 * Scale, rect.height - 2 * Scale);
            Color fill = accent ? new Color(.12f,.37f,.33f) : new Color(.09f,.16f,.18f,.96f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, fill, 0, 11 * Scale);
            GUI.color = Color.white;
            label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, font = font };
            label.fontSize = Mathf.Max(10, Mathf.RoundToInt(16 * Scale));
            label.normal.textColor = accent ? new Color(1,.91f,.66f) : Color.white;
            GUI.Label(rect, title, label);
        }

        private void DrawCatalog()
        {
            var hud = WorldHudLayout.Current;
            float s = hud.Scale;
            Rect panel = hud.BuildingCatalog;
            Panel(panel, "");
            label.fontSize = Mathf.Max(10, Mathf.RoundToInt(14 * s));
            label.normal.textColor = new Color(1, .89f, .64f);
            GUI.Label(new Rect(panel.x, panel.y + 2 * s, panel.width, 28 * s),
                catalogError ?? "内城建造    已建建筑可点选定位", label);
            for (int i = 0; i < HexHomeLayout.BuildTypeCount; i++)
            {
                int type = HexHomeLayout.FirstBuildType + i;
                bool built = false;
                foreach (var b in layout.buildings)
                    if (b.type == type) { built = true; break; }
                Rect tile = hud.BuildingCard(i);
                GUI.DrawTexture(tile, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0,
                    built ? new Color(.16f,.29f,.29f) : new Color(.94f,.87f,.69f), 0, 7*s);
                GUI.DrawTexture(new Rect(tile.x, tile.y + s, tile.width, 44*s), art[type], ScaleMode.ScaleToFit);
                label.normal.textColor = built ? new Color(.7f,1,.84f) : new Color(.17f,.12f,.08f);
                label.fontSize = Mathf.Max(10, Mathf.RoundToInt((built ? 12 : 14) * s));
                GUI.Label(new Rect(tile.x, tile.y + 43*s, tile.width, 21*s),
                    BuildingName(type) + (built ? "·已建" : ""), label);
            }
            Panel(Button(0), "收起");
        }

        public bool HideCityControls { get; set; }
        private void OnGUI()
        {
            if (HideCityControls) return;
            if (!city || Event.current.type != EventType.Repaint) return;
            float s = Scale;
            if (home?.State == null)
            {
                Panel(Button(0), WorldUnavailable ? "地图资源异常" : "存档异常");
                Panel(Button(1), WorldUnavailable ? "请更新地图" : "保留原档");
                return;
            }
            if (!CanDeploy && !relocating)
            {
                Panel(Button(0), home.NeedsSite ? "重查城址" : "暂不迁移");
                Panel(Button(1), home.NeedsSite ? "重新选址" : "确认迁移", true);
                string status = home.NeedsSite ? $"城址不可用 {home.ConflictId} {home.Error}" :
                    $"旧档预览  调整 {home.Adjusted.Length} 栋";
                Panel(new Rect(Button(0).x, Button(0).y - 43*s, 270*s, 36*s), status);
                return;
            }
            // The 3D marker and its tap region stay active. Its caption can cover
            // a path or its endpoint, independent of the two OnGUI draw orders.
            if (!inside && !relocating && !(orderView && orderView.ShowingOrderPreview))
            {
                Vector3 pixel = view.WorldToScreenPoint(Position);
                float y = Screen.height - pixel.y;
                if (pixel.z > 0 && pixel.x > 0 && pixel.x < Screen.width && y > 0 && y < Screen.height)
                {
                    Panel(CityLabel(pixel), "主城", true);
                }
            }
            bool editing = relocating || moving || upgrade != null;
            if (DirectoryVisible) DrawDirectory();
            if (catalogOpen) { DrawCatalog(); return; }
            if (Management) Panel(Button(3), "建造", true);
            if (ShowThird)
                Panel(Button(2), selected >= 0 ? "旋转" : layout.wallRings == 3 ? "已加宽" : "加宽");
            if (inside && selected < 0 && upgrade == null && !relocating)
                Panel(new Rect(Button(0).x, Button(0).y - 43*s, 298*s, 36*s),
                    home.Error == Sanguo.Data.CityError.Storage ? "保存失败，请重试" :
                    $"主城 {layout.level} 级    内城 {layout.innerRadius} 圈    城墙 {layout.wallRings} 圈");
            Panel(Button(0), editing ? "取消" : selected >= 0 ? "关闭" : inside ? "出城" : "回城");
            Panel(Button(1), editing ? valid ? Constructing ? "确认建造" : "确认" : "不可放置" : selected >= 0 ? "移动" : inside ? layout.level < 3 ? "扩建" : "已满级" : "迁城", !editing || valid);
            if (!editing && selected < 0) return;
            string tip = upgrade != null ? upgrade.Added.Length > 0 ? $"新增 {upgrade.Added.Length} 格" : "城墙加宽至 3 圈" :
                relocating ? $"点选城址   {(int)site.x}, {(int)site.z}" :
                moving ? $"{BuildingName(candidate.type)}    拖动或点选空地" : $"{BuildingName(layout.buildings[selected].type)}    等级 1";
            if (home.Error == Sanguo.Data.CityError.Storage) tip = "保存失败，请重试";
            if (relocating && deploymentFailed) tip = "附近无法部署，请重新选址";
            if (relocating && passageOccupied) tip = "部队占用通道，离开后重选";
            if (home.Error == Sanguo.Data.CityError.Stale) tip = "位置已变化，请重选";
            Panel(new Rect(Button(0).x, Button(0).y - 43*s, 254*s, 36*s), tip);
        }
    }
}
