using System;
using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    internal static class NavMeshSourceGeometry
    {
        // Merge only equal-area ground cells. Missing/water cells never enter a rectangle.
        internal static List<RectInt> MergeGroundCells(IEnumerable<TerrainCell> cells)
        {
            var result = new List<RectInt>();
            var active = new Dictionary<(int x, int width), int>();
            int previousRow = int.MinValue;
            foreach (var row in cells.GroupBy(c => c.coord.y).OrderBy(g => g.Key))
            {
                if (row.Key != previousRow + 1) active.Clear();
                var next = new Dictionary<(int x, int width), int>();
                int[] columns = row.Select(c => c.coord.x).Distinct().OrderBy(x => x).ToArray();
                for (int i = 0; i < columns.Length;)
                {
                    int start = columns[i], end = start + 1;
                    while (++i < columns.Length && columns[i] == end) end++;
                    var key = (start, end - start);
                    if (active.TryGetValue(key, out int index))
                    {
                        RectInt rect = result[index];
                        rect.height++;
                        result[index] = rect;
                    }
                    else
                    {
                        index = result.Count;
                        result.Add(new RectInt(start, row.Key, end - start, 1));
                    }
                    next.Add(key, index);
                }
                active = next;
                previousRow = row.Key;
            }
            return result;
        }

        // Triangulate authored simple polygons, including concave wall-top halls.
        // This creates bake input only; Unity performs all route searches.
        public static List<int> Triangulate(IReadOnlyList<Vector2> polygon)
        {
            var remaining = new List<int>();
            float winding = 0;
            for (int i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i]; var b = polygon[(i + 1) % polygon.Count];
                winding += a.x * b.y - b.x * a.y;
                remaining.Add(i);
            }
            if (winding < 0) remaining.Reverse();
            var triangles = new List<int>();
            while (remaining.Count > 2)
            {
                bool found = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i]; int c = remaining[(i + 1) % remaining.Count];
                    float turn = Cross(polygon[b] - polygon[a], polygon[c] - polygon[b]);
                    if (Mathf.Abs(turn) < .000001f) { remaining.RemoveAt(i); found = true; break; }
                    if (turn < 0) continue;
                    bool occupied = false;
                    foreach (int p in remaining)
                    {
                        if (p == a || p == b || p == c) continue;
                        if (Cross(polygon[b] - polygon[a], polygon[p] - polygon[a]) >= -.000001f &&
                            Cross(polygon[c] - polygon[b], polygon[p] - polygon[b]) >= -.000001f &&
                            Cross(polygon[a] - polygon[c], polygon[p] - polygon[c]) >= -.000001f)
                        { occupied = true; break; }
                    }
                    if (occupied) continue;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    remaining.RemoveAt(i); found = true; break;
                }
                if (!found) throw new ArgumentException("NavMesh bake surface is not a simple polygon");
            }
            return triangles;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
