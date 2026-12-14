using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Presentation
{
    // One local mesh. The six trapezoids use the same endpoint calculations at each corner.
    public sealed class HomeWallMesh
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<Color> colors = new();
        private readonly List<int> triangles = new();
        private static readonly Color Stone = new(.52f, .37f, .21f);
        private static readonly Color Cap = new(.94f, .74f, .43f);
        private static readonly Color Shadow = new(.24f, .15f, .09f);
        private static readonly Color Roof = new(.075f, .28f, .38f);

        private static Vector3 Corner(int i, float radius)
        {
            float angle = (i % 6) * Mathf.PI / 3;
            return new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            int n = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);
            for (int i = 0; i < 4; i++) colors.Add(color);
            triangles.Add(n);
            triangles.Add(n + 1);
            triangles.Add(n + 2);
            triangles.Add(n);
            triangles.Add(n + 2);
            triangles.Add(n + 3);
        }

        private void Block(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float bottom, float top,
            Color side, Color cap)
        {
            var low = Vector3.up * bottom;
            var high = Vector3.up * top;
            Quad(a + high, b + high, c + high, d + high, cap);
            Quad(a + low, b + low, b + high, a + high, side);
            Quad(c + low, d + low, d + high, c + high, side * .82f);
            Quad(b + low, c + low, c + high, b + high, side * .7f);
            Quad(d + low, a + low, a + high, d + high, side * .88f);
        }

        private void Box(Vector3 p, Vector3 x, Vector3 z, float low, float high, Color side, Color cap)
        {
            Block(p - x - z, p + x - z, p + x + z, p - x + z, low, high, side, cap);
        }

        private void Tower(Vector3 center, Vector3 along, Vector3 outward, bool gate)
        {
            Vector3 x = along * (gate ? .4f : .22f), z = outward * .21f;
            Box(center, x, z, 0, .41f, Stone, Cap);
            if (gate)
            {
                Box(center + z, x * .45f, outward * .02f, 0, .33f, Shadow, Cap);
                Box(center + z * 1.12f, x * .025f, outward * .01f, 0, .32f, Stone, Cap);
            }
            Box(center, x * 1.14f, z * 1.15f, .41f, .46f, Shadow, Cap);
            Box(center, x * .83f, z * .84f, .46f, .61f, new Color(.49f,.2f,.1f), Stone);
            for (int i = 0; i < 4; i++)
            {
                float width = 1.27f - i * .24f;
                Box(center, x * width, z * width, .61f + i * .04f, .65f + i * .04f, Roof, Roof * 1.5f);
            }
            Box(center, x * .5f, z * .09f, .77f, .81f, Stone, Cap);
        }

        private void Build(CityLayoutV2 layout)
        {
            float spacing = HexHomeLayout.Grid.Spacing;
            float inner = (layout.innerRadius + .65f) * spacing;
            float outer = inner + layout.wallRings * spacing;
            for (int i = 0; i < 6; i++)
            {
                var a = Corner(i, outer);
                var b = Corner(i + 1, outer);
                var c = Corner(i + 1, inner);
                var d = Corner(i, inner);
                var along = (b - a).normalized;
                var outward = (a + b).normalized;
                Block(a, b, c, d, -.38f, .22f, Stone, Cap);
                Block(a * 1.015f, b * 1.015f, c, d, .18f, .21f, Shadow, Cap);
                int count = Mathf.RoundToInt(outer / .21f);
                for (int k = 0; k < count; k++)
                {
                    Vector3 point = Vector3.Lerp(a, b, (k + .5f) / count) - outward * .045f;
                    Box(point, along * .063f, outward * .054f, .22f, .315f, Stone, Cap);
                }
                Tower(Corner(i, outer - .13f), along, outward, false);
                if (i == 4) Tower((a + b) * .5f, along, outward, true);
            }
        }

        public static void Fill(Mesh mesh, CityLayoutV2 layout)
        {
            var wall = new HomeWallMesh();
            wall.Build(layout);
            wall.Apply(mesh);
        }

        public static void Highlight(Mesh mesh, IEnumerable<HexCoord> cells)
        {
            var shape = new HomeWallMesh();
            float radius = HexHomeLayout.Grid.Spacing * .57f;
            foreach (var cell in cells)
            {
                Vector3 p = HexHomeLayout.Center(new LocalHex(cell));
                Vector3 At(int i) => p + Quaternion.Euler(0, 30, 0) * Corner(i, radius);
                for (int i = 0; i < 6; i++)
                {
                    var a = At(i);
                    var b = At(i + 1);
                    shape.Quad(a, b, Vector3.Lerp(b, p, .1f), Vector3.Lerp(a, p, .1f), Color.white);
                    shape.Quad(Vector3.Lerp(a, p, .1f), Vector3.Lerp(b, p, .1f), p, p,
                        new Color(1, 1, 1, .28f));
                }
            }
            shape.Apply(mesh);
        }

        private void Apply(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
        }
    }
}
