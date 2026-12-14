using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Navigation
{
    public static class NavGeometry
    {
        public const float Epsilon = 0.0001f;
        public readonly struct Segment
        {
            public readonly Vector2 a;
            public readonly Vector2 b;
            public Segment(Vector2 a, Vector2 b)
            {
                this.a = a;
                this.b = b;
            }
        }

        public static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        public static float PointSegmentDistance(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 delta = b - a;
            float t = delta.sqrMagnitude > Epsilon * Epsilon ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude) : 0;
            return Vector2.Distance(point, a + delta * t);
        }

        public static bool Intersection(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float t)
        {
            Vector2 r = b - a, s = d - c;
            float denominator = Cross(r, s);
            t = 0;
            if (Mathf.Abs(denominator) < Epsilon * Epsilon)
                return false;
            t = Cross(c - a, s) / denominator;
            float u = Cross(c - a, r) / denominator;
            return t >= -Epsilon && t <= 1 + Epsilon && u >= -Epsilon && u <= 1 + Epsilon;
        }

        public static float SegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            if (Intersection(a, b, c, d, out _))
                return 0;
            return Mathf.Min(Mathf.Min(PointSegmentDistance(a, c, d), PointSegmentDistance(b, c, d)), Mathf.Min(PointSegmentDistance(c, a, b), PointSegmentDistance(d, a, b)));
        }

        public static bool Contains(IReadOnlyList<Vector2> polygon, Vector2 point, bool boundary = true)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[j], b = polygon[i];
                if (PointSegmentDistance(point, a, b) <= Epsilon)
                    return boundary;
                if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        public static void AddEdges(List<Segment> edges, IReadOnlyList<Vector2> polygon, Rect query)
        {
            for (int i = 0; i < polygon.Count; i++)
            {
                var edge = new Segment(polygon[i], polygon[(i + 1) % polygon.Count]);
                Rect bounds = SweepBounds(edge.a, edge.b, Epsilon);
                if (bounds.Overlaps(query))
                    edges.Add(edge);
            }
        }

        public static Rect SweepBounds(Vector2 a, Vector2 b, float radius) => Rect.MinMaxRect(Mathf.Min(a.x, b.x) - radius, Mathf.Min(a.y, b.y) - radius, Mathf.Max(a.x, b.x) + radius, Mathf.Max(a.y, b.y) + radius);
        public static bool CapsuleIntersectsPolygon(Vector2 a, Vector2 b, float radius, IReadOnlyList<Vector2> polygon)
        {
            if (Contains(polygon, a, false) || Contains(polygon, b, false))
                return true;
            for (int i = 0; i < polygon.Count; i++)
                if (SegmentDistance(a, b, polygon[i], polygon[(i + 1) % polygon.Count]) < radius - Epsilon)
                    return true;
            return false;
        }
    }
}
