#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Sanguo.Presentation
{
    public sealed partial class GMManager
    {
        private static readonly Color Sheet = new(.045f, .105f, .15f, .99f);
        private static readonly Color Card = new(.095f, .18f, .21f);
        private static readonly Color Control = new(.14f, .27f, .29f);
        private static readonly Color Active = new(.1f, .37f, .33f);
        private static readonly Color Gold = new(1, .86f, .55f);
        private static readonly Color Muted = new(.65f, .76f, .77f);
        private static readonly Color White = new(.96f, .98f, .96f);
        private static readonly Color Shade = new(.01f, .03f, .05f, .54f);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private const string FavoritesKey = "GM.Favorites";
        private const string RecentKey = "GM.Recent";
        private const int VisibleTabs = 6;
        private const float TabGap = 5;
        private List<string> favorites, recent;
        private string category, query = "";
        private readonly Dictionary<string, float> positions = new();
        private GUIStyle panelStyle, editStyle;
        private enum Dialog { None, Edit, Search, Choose, Confirm, Apply, Discard }
        private Dialog dialog;
        private GMItem edited;
        private string editValue, inputError;
        private float listPosition;
        private Rect textRect;
        private bool EditingText => dialog == Dialog.Edit || dialog == Dialog.Search;

        private static List<string> LoadKeys(string key)
        {
            return PlayerPrefs.GetString(key, "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        private void Remember(GMItem item, bool favorite)
        {
            var keys = favorite ? favorites : recent;
            if (!keys.Remove(item.key) || !favorite) keys.Insert(0, item.key);
            if (!favorite && keys.Count > 12) keys.RemoveRange(12, keys.Count - 12);
            PlayerPrefs.SetString(favorite ? FavoritesKey : RecentKey, string.Join("\n", keys));
        }

        private static void Fill(Rect rect, Color color, float radius = 0)
        {
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius);
        }

        private void Text(Rect rect, string value, Color color, int size = 14,
            TextAnchor alignment = TextAnchor.MiddleCenter, bool wrap = false)
        {
            panelStyle ??= new GUIStyle(GUI.skin.label)
            {
                font = gmCity.font, padding = new RectOffset(), clipping = TextClipping.Clip, richText = false
            };
            panelStyle.fontSize = size;
            panelStyle.alignment = alignment;
            panelStyle.wordWrap = wrap;
            panelStyle.normal.textColor = color;
            GUI.Label(rect, value ?? "", panelStyle);
        }

        private void Button(Rect rect, string value, Action tap, bool emphasized = false, int size = 14)
        {
            bool down = captured && !swiped && !multiple && pressed.tap != null &&
                pressed.area.Contains(pressPoint) && rect.Contains(pressPoint - clippedArea.position);
            Fill(new Rect(rect.x, rect.y + 3, rect.width, rect.height - 6),
                emphasized || down ? Active : Control, 8);
            Text(rect, value, tap == null ? Muted : emphasized || down ? Gold : White, size,
                TextAnchor.MiddleCenter, true);
            Target(rect, tap);
        }

        private void BeginClip(Rect rect)
        {
            clippedArea = rect;
            GUI.BeginGroup(rect);
        }

        private void EndClip()
        {
            GUI.EndGroup();
            clippedArea = default;
        }

        private void OnGUI()
        {
            if (Suppressed) return;
            // IMGUI persists depth on this component between events.
            GUI.depth = -900;
            bool paint = Event.current.type == EventType.Repaint;
            if (!paint && !(Open && EditingText)) return;
            Matrix4x4 matrix = GUI.matrix;
            Color tint = GUI.color;
            GUI.color = Color.white;
            if (paint) DrawOverlays();
            GUI.matrix = Matrix4x4.Scale(new Vector3(PanelScale, PanelScale, 1));
            if (paint && !Open && !DraggingOrder)
            {
                var r = Logical(EntryRect);
                Fill(r, new Color(.81f, .86f, .76f, .92f), 12);
                Fill(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), opening && captured ? Active : Sheet, 11);
                Text(r, "GM", opening && captured ? Gold : White, 16);
            }
            if (Open)
            {
                if (paint) DrawPanel();
                if (EditingText) DrawTextField();
            }
            GUI.color = tint;
            GUI.matrix = matrix;
        }

        private void DrawPanel()
        {
            favorites ??= LoadKeys(FavoritesKey);
            recent ??= LoadKeys(RecentKey);
            if (category == null)
            {
                string preferred = gmRun ? "battle" : gmCity.Inside ? "city" : "map";
                category = Items.Find(i => i.module == preferred)?.module ?? Items[0].module;
                int index = Items.Select(i => i.module).Distinct().ToList().IndexOf(category);
                tabIndex = Mathf.Max(0, index + 3 - VisibleTabs);
            }
            targets.Clear();
            sliderArea = tabsArea = rowsArea = default;
            var screen = Logical(new Rect(0, 0, Screen.width, Screen.height));
            var panel = Logical(DrawerRect);
            Fill(screen, Shade);
            Fill(panel, Sheet, 14);
            if (dialog != Dialog.None)
            {
                DrawDialog(panel, screen);
                return;
            }
            Target(screen, Back);
            Target(panel, () => { });
            float x = panel.x + 10, y = panel.y + 4, width = panel.width - 20;
            Text(new Rect(x + 3, y, width - 218, 44), "GM 调试", Gold, 17, TextAnchor.MiddleLeft);
            Text(new Rect(x + 80, y, width - 183, 44), ContextName, Muted, 12);
            Button(new Rect(panel.xMax - 112, y, 58, 44), "搜索", Search, query.Length > 0);
            Button(new Rect(panel.xMax - 50, y, 44, 44), "×", Back, false, 21);
            y += 46;
            if (query.Length > 0)
            {
                Text(new Rect(x, y, width - 62, 44), "全局搜索   " + query, Gold, 14, TextAnchor.MiddleLeft);
                Button(new Rect(x + width - 58, y, 58, 44), "清除", () => { query = ""; rowsOffset = 0; });
            }
            else DrawTabs(new Rect(x, y, width, 44));
            y += 50;
            float footer = Dirty ? 84 : 36;
            rowsArea = new Rect(x, y, width, Mathf.Max(1, panel.yMax - footer - y));
            DrawRows();
            Text(new Rect(x, rowsArea.yMax, width, 36), Status, Muted, 12, TextAnchor.MiddleCenter, true);
            if (Dirty)
            {
                Button(new Rect(x, panel.yMax - 46, 96, 44), "放弃修改", () => AskDiscard(false));
                Button(new Rect(x + 104, panel.yMax - 46, width - 104, 44),
                    $"应用并重开（{changes.Count} 项）", () => dialog = Dialog.Apply, true);
            }
        }

        private void DrawTabs(Rect rect)
        {
            tabsArea = rect;
            BeginClip(rect);
            tabStep = (rect.width + TabGap) / VisibleTabs;
            if (!captured || !tabsArea.Contains(pressPoint)) tabsOffset = tabIndex * tabStep;
            float x = -tabsOffset;
            void Tab(string id, string title)
            {
                Button(new Rect(x, 0, tabStep - TabGap, 44), title, () =>
                {
                    positions[category] = rowsOffset;
                    category = id;
                    positions.TryGetValue(id, out rowsOffset);
                }, category == id, title.Length > 3 ? 11 : 14);
                x += tabStep;
            }
            Tab("#favorites", "常用");
            Tab("#recent", "最近");
            string last = null;
            foreach (var i in Items)
            {
                if (last == i.module) continue;
                Tab(i.module, i.moduleName ?? "?");
                last = i.module;
            }
            maxTabs = Mathf.Max(0, x + tabsOffset - rect.width - TabGap);
            tabsOffset = Mathf.Clamp(tabsOffset, 0, maxTabs);
            tabIndex = Mathf.RoundToInt(tabsOffset / tabStep);
            EndClip();
            if (maxTabs > 0)
            {
                float thumb = rect.width * rect.width / (rect.width + maxTabs);
                Fill(new Rect(rect.x, rect.yMax, rect.width, 2), Card, 1);
                Fill(new Rect(rect.x + (rect.width - thumb) * tabsOffset / maxTabs, rect.yMax, thumb, 2), Muted, 1);
            }
        }

        private IEnumerable<GMItem> Filter()
        {
            if (query.Length > 0)
                return Items.Where(i => $"{i.moduleName} {i.group} {i.name} {i.key} {i.description}"
                    .IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            if (category == "#recent" || category == "#favorites")
                return (category == "#recent" ? recent : favorites).Select(k => Items.Find(i => i.key == k))
                    .Where(i => i != null);
            return Items.Where(i => i.module == category);
        }

        private static string Display(GMItem i, string raw)
        {
            if (i.type == "Toggle") return raw == "true" ? "开" : "关";
            if (i.type == "Dropdown") return i.options?.FirstOrDefault(o => o?.value == raw)?.label ?? raw;
            if (i.type == "Button") return "执行";
            if (i.type == "Vector2" && string.IsNullOrEmpty(raw)) return "输入坐标";
            return string.IsNullOrEmpty(raw) ? "输入" : raw;
        }

        private void DrawRows()
        {
            BeginClip(rowsArea);
            float w = rowsArea.width - 4, y = -rowsOffset;
            string previous = null;
            foreach (var i in Filter())
            {
                string group = string.IsNullOrEmpty(i.group) ? i.moduleName : i.group;
                if (query.Length > 0 || category.StartsWith("#")) group = i.moduleName + " · " + group;
                if (group != previous)
                {
                    Text(new Rect(4, y, w, 24), group, Gold, 12, TextAnchor.MiddleLeft);
                    y += 24;
                    previous = group;
                }
                string reason = Reason(i);
                string pending = Pending(i);
                string note = reason ?? (i.applyMode == "Restart" ? "重开后生效" : i.description);
                bool label = i.type == "Label";
                float h = string.IsNullOrEmpty(note) && !label ? 48 :
                    !string.IsNullOrEmpty(note) && note.Length * 12 > w - 50 ? 86 : 68;
                if (y + h >= 0 && y < rowsArea.height)
                {
                    Fill(new Rect(0, y, w, h), Card, 8);
                    Rect star = new(0, y + 2, 44, 44);
                    bool favorite = favorites.Contains(i.key);
                    Text(star, favorite ? "★" : "☆", favorite ? Gold : Muted, 19);
                    Target(star, () => Remember(i, true));
                    string value = reason == null ? Read(i) : "";
                    float controlWidth = Mathf.Min(w * .46f, pending != null ? 152 : 112);
                    float textWidth = label ? w - 52 : w - controlWidth - 52;
                    Text(new Rect(44, y + 2, textWidth, 44), i.name, reason == null ? White : Muted,
                        14, TextAnchor.MiddleLeft, true);
                    if (label || !string.IsNullOrEmpty(note))
                        Text(new Rect(44, y + 46, w - 50, h - 48), label && reason == null ? value : note,
                            pending != null ? Gold : Muted, 12, TextAnchor.MiddleLeft, true);
                    if (!label)
                    {
                        string title = reason == null ? Display(i, value) : "不可用";
                        if (pending != null) title += " → " + Display(i, pending);
                        if (i.type == "Dropdown" && reason == null) title += "  >";
                        Button(new Rect(w - controlWidth - 5, y + 2, controlWidth, 44),
                            title, reason == null ? () => StartEdit(i) : null,
                            pending != null || i.type == "Toggle" && value == "true", title.Length > 8 ? 11 : 14);
                    }
                }
                y += h + 5;
            }
            if (previous == null)
                Text(new Rect(0, 0, w, rowsArea.height), query.Length > 0 ? "未找到相关设置" :
                    category == "#favorites" ? "点设置左侧的 ☆ 加入常用" : "暂无使用记录", Muted);
            EndClip();
            UpdateScroll(y + rowsOffset);
        }

        private void UpdateScroll(float contentHeight)
        {
            maxRows = Mathf.Max(0, contentHeight - rowsArea.height);
            rowsOffset = Mathf.Clamp(rowsOffset, 0, maxRows);
            if (maxRows <= 0) return;
            float thumb = Mathf.Max(12, rowsArea.height * rowsArea.height / contentHeight);
            Fill(new Rect(rowsArea.xMax - 2, rowsArea.y + (rowsArea.height - thumb) * rowsOffset / maxRows,
                2, thumb), Muted, 1);
        }
    }
}
#endif
