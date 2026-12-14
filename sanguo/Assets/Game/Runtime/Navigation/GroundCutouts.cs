using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    // Subtract each convex footprint from merged terrain. Outside pieces stay convex.
    internal static class GroundCutouts
    {
        private static float Cross(Vector2 a, Vector2 b) => a.x*b.y - a.y*b.x;
        private static float Area(List<Vector2> points)
        {
            float sum = 0;
            for (int i = 2; i < points.Count; i++)
                sum += Cross(points[i-1] - points[0], points[i] - points[0]);
            return sum * .5f;
        }

        internal static List<List<Vector2>> Cut(RectInt rect, List<List<Vector2>> holes)
        {
            var result = new List<List<Vector2>>
            {
                new() { new(rect.xMin,rect.yMin), new(rect.xMax,rect.yMin),
                    new(rect.xMax,rect.yMax), new(rect.xMin,rect.yMax) }
            };
            foreach (var ring in holes)
            {
                Rect clip = MapCompiler.PolygonBounds(ring);
                float sign = Mathf.Sign(Area(ring));
                var output = new List<List<Vector2>>();
                foreach (var piece in result)
                {
                    if (!MapCompiler.PolygonBounds(piece).Overlaps(clip))
                    {
                        output.Add(piece);
                        continue;
                    }
                    var remaining = piece;
                    int start = output.Count;
                    for (int i = 0; i < ring.Count && remaining.Count >= 3; i++)
                    {
                        Vector2 origin = ring[i], edge = ring[(i+1)%ring.Count]-origin;
                        float Side(Vector2 p) => sign * Cross(edge,p-origin);
                        var inside = new List<Vector2>();
                        var outside = new List<Vector2>();
                        Vector2 last = remaining[^1];
                        float prev = Side(last);
                        foreach (var current in remaining)
                        {
                            float d = Side(current);
                            if (prev*d < 0)
                            {
                                Vector2 intersection = Vector2.Lerp(last,current,prev/(prev-d));
                                inside.Add(intersection);
                                outside.Add(intersection);
                            }
                            if (d >= 0) inside.Add(current);
                            if (d <= 0) outside.Add(current);
                            last = current;
                            prev = d;
                        }
                        if (Area(outside) > .000001f) output.Add(outside);
                        remaining = inside;
                    }
                    if (Area(remaining) <= .000001f)
                    {
                        output.RemoveRange(start,output.Count-start);
                        output.Add(piece);
                    }
                }
                result = output;
            }
            return result;
        }

        internal static void Append(RectInt rect, List<List<Vector2>> holes, List<Vector3> vertices, List<int> triangles)
        {
            foreach (var piece in Cut(rect,holes))
            {
                int start = vertices.Count;
                vertices.AddRange(piece.Select(p => new Vector3(p.x,0,p.y)));
                for (int i = 2; i < piece.Count; i++)
                {
                    if (Cross(piece[i-1]-piece[0],piece[i]-piece[0]) <= .000001f) continue;
                    triangles.Add(start);
                    triangles.Add(start+i);
                    triangles.Add(start+i-1);
                }
            }
        }
    }
}
