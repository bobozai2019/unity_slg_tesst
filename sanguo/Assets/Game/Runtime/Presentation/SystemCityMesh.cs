using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Presentation
{
    public static class SystemCityMesh
    {
        // Mesh is local to the city center. Passage retains ground below a separate, non-walkable lintel.
        public static Mesh Build(SystemCityGeometry city)
        {
            var points = new List<Vector3>();
            var triangles = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                if (Vector3.Cross(b-a,c-a).sqrMagnitude < 1e-8f) return;
                triangles.Add(points.Count);
                triangles.Add(points.Count+1);
                triangles.Add(points.Count+2);
                points.Add(a);
                points.Add(b);
                points.Add(c);
            }
            foreach (var part in city.Parts)
            {
                var ring = part.Polygon;
                bool passage = part.Kind == RegionKind.Passage;
                Vector3 At(int index, bool upper)
                {
                    Vector2 q = ring[index] - city.Center;
                    float y = upper ? (passage ? 5 : part.Height(ring[index])) : (passage ? 3.5f : 0);
                    return new Vector3(q.x,y,q.y);
                }
                bool reverse = Vector3.Cross(At(1,true)-At(0,true),At(2,true)-At(0,true)).y < 0;
                for (int k = 1; k < ring.Length - 1; k++)
                {
                    int a = reverse ? k+1 : k, b = reverse ? k : k+1;
                    Tri(At(0,true),At(a,true),At(b,true));
                    if (passage) Tri(At(0,false),At(b,false),At(a,false));
                }
                for (int k = 0; k < ring.Length; ++k)
                {
                    int next = (k+1)%ring.Length;
                    int a = reverse ? next : k, b = reverse ? k : next;
                    Tri(At(a,true),At(a,false),At(b,true));
                    Tri(At(b,true),At(a,false),At(b,false));
                }
            }
            var mesh = new Mesh { name = city.Definition.cityId + " graybox" };
            mesh.SetVertices(points);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
