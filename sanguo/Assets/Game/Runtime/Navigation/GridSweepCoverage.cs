using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Navigation
{
    internal static class GridSweepCoverage
    {
        // Conservative column spans containing every grid square touched by the capsule.
        // Narrow phase still decides contact; no point sampling approximates clearance.
        internal static IEnumerable<RectInt> Columns(Vector2 a, Vector2 b, float radius, float cellSize = 1)
        {
            a /= cellSize;
            b /= cellSize;
            radius /= cellSize;
            float dx = b.x - a.x;
            int first = Mathf.FloorToInt(Mathf.Min(a.x, b.x) - radius);
            int last = Mathf.FloorToInt(Mathf.Max(a.x, b.x) + radius);
            for (int u = first; u <= last; u++)
            {
                float t0 = 0, t1 = 1;
                if (Mathf.Abs(dx) > .000001f)
                {
                    float left = (u - radius - a.x) / dx;
                    float right = (u + 1 + radius - a.x) / dx;
                    t0 = Mathf.Max(0, Mathf.Min(left, right));
                    t1 = Mathf.Min(1, Mathf.Max(left, right));
                    if (t0 > t1) continue;
                }
                float y0 = Mathf.Lerp(a.y, b.y, t0), y1 = Mathf.Lerp(a.y, b.y, t1);
                int low = Mathf.FloorToInt(Mathf.Min(y0, y1) - radius);
                int high = Mathf.FloorToInt(Mathf.Max(y0, y1) + radius);
                yield return new RectInt(u, low, 1, high - low + 1);
            }
        }
    }
}
