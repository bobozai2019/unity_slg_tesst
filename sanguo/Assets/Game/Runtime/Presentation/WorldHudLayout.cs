using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Presentation
{
    public readonly struct WorldHudLayout
    {
        private readonly float left;
        private readonly float right;
        private readonly float top;
        private readonly float safeTop;

        public readonly float Scale;
        public static WorldHudLayout Current => new(Screen.safeArea, Screen.height);

        public WorldHudLayout(Rect safeArea, float screenHeight)
        {
            Scale = Mathf.Min(safeArea.width / 360f, screenHeight / 530f);
            left = safeArea.xMin;
            right = safeArea.xMax;
            safeTop = screenHeight - safeArea.yMax;
            // IMGUI's origin is at the top left. Both groups sit 14 units above the safe bottom.
            top = screenHeight - safeArea.yMin - 60 * Scale;
        }

        // The two city buttons end at 208. The first troop card starts at 360 - 144 = 216.
        public Rect CityButton(int index) => new(left + (12 + index * 102) * Scale,
            top, 94 * Scale, 46 * Scale);

        public Rect ManagementButton(int index) => new(left + (12 + index * 86) * Scale,
            top, 78 * Scale, 46 * Scale);

        public Rect BuildingCatalog => new(left + 12 * Scale, top - 182 * Scale, 336 * Scale, 174 * Scale);

        public Rect BuildingCard(int index) => new(BuildingCatalog.x + (6 + 65.5f * (index % 5)) * Scale,
            BuildingCatalog.y + (32 + 70 * (index / 5)) * Scale, 62 * Scale, 66 * Scale);

        public Rect TroopCard(int index) => new(right - (144 - index * 68) * Scale,
            top, 62 * Scale, 46 * Scale);

        public Rect CityDirectory => new(right - 94 * Scale, safeTop + 12 * Scale, 82 * Scale, 44 * Scale);

        public Rect Landmark(int index) => new(right - 156 * Scale,
            safeTop + (62 + index * 49) * Scale, 144 * Scale, 45 * Scale);

        // IMGUI coordinates. Prefer the familiar position above the pointer. Near
        // an edge or a badge, try the other sides without moving the order itself.
        public Rect OrderTip(Vector2 end, Vector2 source, IReadOnlyList<Rect> obstacles)
        {
            float s = Scale, w = 98 * s, h = 23 * s;
            float x0 = left + 4 * s, x1 = right - w - 4 * s;
            float y0 = safeTop + 4 * s, y1 = Mathf.Max(y0, top - h - 4 * s);
            var landing = new Rect(end.x - 10 * s, end.y - 10 * s, 20 * s, 20 * s);
            Vector2 delta = end - source;
            Vector2 normal = new(-delta.y, delta.x);
            float band = Mathf.Abs(normal.x) * (w * .5f + 2*s) + Mathf.Abs(normal.y) * (h * .5f + 2*s);
            Rect best = default;
            int lowest = int.MaxValue;
            void TryPlace(float x, float y)
            {
                var box = new Rect(Mathf.Clamp(x, x0, x1), Mathf.Clamp(y, y0, y1), w, h);
                int cost = box.Overlaps(landing) ? 100 : 0;
                // Separating axes for a finite segment and a padded label.
                if (Mathf.Max(source.x, end.x) >= box.xMin - 2*s &&
                    Mathf.Min(source.x, end.x) <= box.xMax + 2*s &&
                    Mathf.Max(source.y, end.y) >= box.yMin - 2*s &&
                    Mathf.Min(source.y, end.y) <= box.yMax + 2*s &&
                    Mathf.Abs(Vector2.Dot(box.center - end, normal)) <= band) cost++;
                for (int i = 0; i < obstacles.Count; i++)
                    if (box.Overlaps(obstacles[i])) cost += 4;
                if (cost >= lowest) return;
                best = box;
                lowest = cost;
            }
            TryPlace(end.x - w * .5f, end.y - 55 * s);
            if (lowest != 0) TryPlace(end.x + 22 * s, end.y - h * .5f);
            if (lowest != 0) TryPlace(end.x - w - 22 * s, end.y - h * .5f);
            if (lowest != 0) TryPlace(end.x - w * .5f, end.y + 22 * s);
            return best;
        }
    }
}
