using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed partial class LookBake
        {
            // Split dense woods across the narrow dimension of the portrait viewport.
            // All strips of a tier share a material, a visibility switch and a light mask.
            private const int ExtraStrips = 4;
            private readonly Batch[,] treeStrips = new Batch[3, ExtraStrips];
            private readonly System.Random treeSeed = new System.Random(1702);

            private enum Tree
            {
                Forest, Lime, Palm, Bamboo, Spruce, Larch, Maple, Willow, Fir, SmallFir, Poplar, Scrub
            }

            private static readonly string[] Leaves =
            {
                "617d40", "a2ac47", "7b9b46", "9ca53d", "567359", "ecb240",
                "d27139", "acaa43", "607060", "70795c", "dfa135", "99904d"
            };

            private float Jitter(float min, float max) => Range(treeSeed, min, max);

            private static Vector3 Radial(float a) => new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));

            private static void JoinRings(Batch mesh, int first, int sides)
            {
                for (int i = 0; i < sides; i++)
                {
                    int a = first + i, b = first + (i + 1) % sides;
                    mesh.Triangle(a, b, a + sides);
                    mesh.Triangle(b, b + sides, a + sides);
                }
            }

            private static void Stem(Batch mesh, Vector3 root, Vector3 end, float r, Color bark)
            {
                int first = mesh.Count;
                for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < 4; i++)
                {
                    Vector3 offset = Radial(i * Mathf.PI * .5f) * r;
                    mesh.Point(ring == 0 ? root + offset : end + offset * .48f, bark * (ring == 0 ? .61f : 1.16f));
                }
                JoinRings(mesh, first, 4);
            }

            // Lumpy crown with an irregular hem, a shoulder and an off-centre apex.
            private void Crown(Batch mesh, Vector3 basePoint, float radius, float height, Color leaf,
                int sides, bool pine = false, bool snow = false)
            {
                int first = mesh.Count;
                float turn = Jitter(0, 6.28f);
                Vector3 top = basePoint + Vector3.up * height + Radial(turn) * (.13f * radius);
                Color cap = snow ? Palette("fff2ef").linear : leaf * new Color(1.33f, 1.24f, .94f);
                for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < sides; i++)
                {
                    bool tip = pine && i % 2 == 0;
                    float angle = turn + 2 * Mathf.PI * (i + .19f * ring) / sides;
                    float width = ring == 0 ? (tip ? 1.13f : pine ? .82f : .98f) : pine ? .78f : .82f;
                    float y = ring == 0 ? (tip ? -.09f : .04f) : pine ? (tip ? .13f : .29f) : .59f;
                    Vector3 offset = Radial(angle) * (radius * width * Jitter(.87f, 1.12f));
                    float variance = pine ? .059f : .14f;
                    Vector3 pos = basePoint + offset + Vector3.up * (height * (y + Jitter(-variance, variance)));
                    Color tint = ring == 0 ? leaf * .58f : leaf * Jitter(.87f, 1.13f);
                    mesh.Point(pos, tint);
                }
                JoinRings(mesh, first, sides);
                int baseRing = first + sides;
                if (snow)
                {
                    // A separate ring gives the snow cap a sharp, broken edge.
                    baseRing = mesh.Count;
                    for (int i = 0; i < sides; i++)
                        mesh.Point(mesh.Position(first + sides + i), cap * Jitter(.69f, .94f));
                }
                int apex = mesh.Point(top, cap);
                for (int i = 0; i < sides; i++)
                    mesh.Triangle(baseRing + i, baseRing + (i + 1) % sides, apex);
            }

            private void Fronds(Batch mesh, Vector3 stem, float span, Color leaf, int count)
            {
                float turn = Jitter(0, 6.28f);
                int center = mesh.Point(stem, leaf * .62f);
                for (int i = 0; i < count; i++)
                {
                    Vector3 axis = Radial(turn + i * 2 * Mathf.PI / count);
                    Vector3 side = Vector3.Cross(axis, Vector3.up) * (span * .215f);
                    float length = span * Jitter(.73f, 1.13f);
                    Vector3 mid = stem + axis * (.52f * length) + Vector3.up * (span * Jitter(.12f, .46f));
                    Vector3 edge = mid - Vector3.up * (.135f * span);
                    int a = mesh.Point(edge - side, leaf * .8f);
                    int b = mesh.Point(mid, leaf * 1.34f);
                    int c = mesh.Point(edge + side, leaf);
                    int d = mesh.Point(stem + axis * length - Vector3.up * (span * Jitter(.12f, .67f)), leaf * .63f);
                    mesh.Triangle(center, a, b);
                    mesh.Triangle(center, b, c);
                    mesh.Triangle(a, b, d);
                    mesh.Triangle(b, c, d);
                }
            }

            private void DrapedLeaves(Batch mesh, Vector3 basePoint, float radius, float h, Color leaf)
            {
                int first = mesh.Count;
                for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < 5; i++)
                {
                    Vector3 offset = Radial(i * 2 * Mathf.PI / 5) * radius;
                    float y = ring == 0 ? Jitter(-.06f, .29f) : .71f;
                    mesh.Point(basePoint + offset * (ring == 0 ? .42f : 1) + Vector3.up * (h * y),
                        leaf * (ring == 0 ? .44f : 1.06f));
                }
                JoinRings(mesh, first, 5);
                int top = mesh.Point(basePoint + Vector3.up * h, leaf * 1.32f);
                for (int i = 0; i < 5; i++)
                    mesh.Triangle(first + 5 + i, first + 5 + (i + 1) % 5, top);
            }

            private void MakeTree(int level, int species, float x, float z, float h)
            {
                var tree = (Tree)species;
                int strip = IsOasis ? 0 : Mathf.Clamp(Mathf.FloorToInt((x - centerX + 70) / 28), 0, ExtraStrips);
                Batch mesh = strip == 0 ? layers[3 + level] : (treeStrips[level, strip - 1] ??= new Batch());
                int first = mesh.Indices.Count;
                int firstVertex = mesh.Count;
                Vector3 root = new Vector3(x, Y(x, z) - .17f, z);
                Vector3 up = Vector3.up * h * 1.21f;
                float turn = Jitter(0, 6.28f);
                Vector3 lean = Radial(turn) * (h * .066f);
                float r = h * Jitter(.29f, .38f);
                Color bark = Palette("795334").linear;
                Color leaf = Palette(Leaves[species]).linear * Jitter(.76f, 1.13f);
                if (tree == Tree.Bamboo || tree == Tree.Palm)
                {
                    bool bamboo = tree == Tree.Bamboo;
                    for (int k = 0; k < (bamboo ? 3 : 1); k++)
                    {
                        Vector3 foot = root + Radial(turn + 2.1f * k) * (bamboo ? .42f * r : 0);
                        Vector3 top = foot + up * Jitter(.63f, .87f) + lean * (bamboo ? .5f : 1.5f);
                        Stem(mesh, foot, top, h * (bamboo ? .024f : .06f), bamboo ? leaf * .62f : bark);
                        Fronds(mesh, top, r * (bamboo ? .79f : 1.38f), leaf, bamboo ? 5 : 10);
                    }
                }
                else
                {
                    Stem(mesh, root, root + up * .71f + lean, h * .079f, bark);
                    if (tree == Tree.Spruce || tree == Tree.Larch || IsSnow)
                    {
                        for (int i = 0; i < 3; i++)
                            Crown(mesh, root + up * (.29f + .217f * i) + lean * (.55f + .22f * i),
                                r * (.91f - i * .21f), up.y * .38f, leaf * (.88f + .19f * i), 8, true, IsSnow);
                    }
                    else if (tree == Tree.Poplar)
                    {
                        Crown(mesh, root + up * .24f, .62f * r, up.y * .57f, leaf * .75f, 7);
                        Crown(mesh, root + up * .46f + lean, .45f * r, up.y * .57f, leaf, 6);
                    }
                    else
                    {
                        bool willow = tree == Tree.Willow;
                        int lobes = willow ? 6 : 4;
                        for (int k = 0; k < lobes; k++)
                        {
                            Vector3 arm = Radial(turn + k * 2 * Mathf.PI / lobes) * (r * .74f);
                            float baseHeight = willow ? Jitter(.19f, .37f) : Jitter(.41f, .62f);
                            Vector3 at = root + arm + up * baseHeight;
                            Color shade = leaf * Jitter(.58f, 1.09f);
                            if (willow)
                                DrapedLeaves(mesh, at, r * .40f, up.y * (.81f - baseHeight), shade);
                            else
                                Crown(mesh, at, r * .66f, up.y * .28f, shade, 5);
                        }
                        Crown(mesh, root + lean + up * .66f, r * .93f, up.y * .29f, leaf * 1.12f, 7);
                    }
                }
                if (world != null)
                {
                    treeRoots.Add(root);
                    if (originalRings != null)
                        LegacyCreekTree(root, up, r, leaf, tree);
                    else
                    {
                        mesh.MarkPlantedTree(firstVertex);
                        canopy.CopyVisible(mesh, firstVertex, first, root, tree, leaf, distantTrees);
                    }
                }
                Contact(x, z, r * .82f, level, .74f);
                ProjectTree(mesh, first, root.y, level);
            }

            private static Vector2 Project(Vector3 p, float y) =>
                new Vector2(p.x - .56f * (p.y - y), p.z - .33f * (p.y - y));

            private void ProjectTree(Batch mesh, int first, float y, int level)
            {
                var ids = mesh.Indices;
                for (int t = first; t < ids.Count; t += 3)
                {
                    Vector2 a = Project(mesh.Position(ids[t]), y);
                    Vector2 b = Project(mesh.Position(ids[t + 1]), y);
                    Vector2 c = Project(mesh.Position(ids[t + 2]), y);
                    Vector2 u = b - a, v = c - a;
                    float det = u.x * v.y - u.y * v.x;
                    if (Mathf.Abs(det) < .00001f) continue;
                    Vector2 min = Vector2.Min(a, Vector2.Min(b, c));
                    Vector2 max = Vector2.Max(a, Vector2.Max(b, c));
                    int xmax = Ix(max.x), zmax = Iz(max.y);
                    for (int j = Iz(min.y); j <= zmax; j++)
                    for (int i = Ix(min.x); i <= xmax; i++)
                    {
                        float dx = X(i) - a.x, dz = Z(j) - a.y;
                        float l = (dx * v.y - dz * v.x) / det;
                        float m = (u.x * dz - u.y * dx) / det;
                        if (l >= 0 && m >= 0 && l + m <= 1) Mark(j * W + i, level, .75f);
                    }
                }
            }
        }
    }
}
