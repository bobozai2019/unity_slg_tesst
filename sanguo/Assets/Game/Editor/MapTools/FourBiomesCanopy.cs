using System;
using System.IO;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed partial class LookBake
        {
            // A depth test per tree removes hidden facets without losing the gaps
            // between branches. Both LODs use the same 3D points and vertex paint.
            // Reuse the workspace for the entire tile.
            private sealed class CanopyView
            {
                private static readonly Quaternion North = Quaternion.Inverse(Quaternion.Euler(45, 0, 0));
                private static readonly Quaternion Outer = Quaternion.Inverse(Quaternion.Euler(44.7f, -4, 0));
                private Vector3[] projected = Array.Empty<Vector3>();
                private int[] indices = Array.Empty<int>();
                private bool[] visible = Array.Empty<bool>();
                private float[] depth = Array.Empty<float>();
                private int[] winner = Array.Empty<int>();

                public void CopyVisible(Batch source, int start, int firstIndex, Vector3 root,
                    Tree species, Color leaf, Batch output)
                {
                    int vertices = source.Count - start;
                    int faces = (source.Indices.Count - firstIndex) / 3;
                    if (vertices > indices.Length)
                    {
                        projected = new Vector3[vertices];
                        indices = new int[vertices];
                    }
                    if (faces > visible.Length) visible = new bool[faces];
                    Array.Clear(visible, 0, faces);
                    Array.Fill(indices, -1, 0, vertices);
                    // At H=49.5 the portrait view resolves ~9.7 px/unit. From H=80
                    // to the overview at H=104 the view turns by up to 3.5 degrees.
                    MarkFaces(source, start, firstIndex, root, North, 10);
                    MarkFaces(source, start, firstIndex, root, Outer, 5);

                    // One unindexed anchor in the same 16-byte stream. The inventory
                    // can verify placement and species even when the foot is hidden.
                    Color label = leaf * .71f;
                    label.a = ((int)species + 1) / 255f;
                    output.Point(root, label);
                    int first = output.Count;
                    int Copy(int vertex)
                    {
                        int local = vertex - start;
                        if (indices[local] < 0)
                            indices[local] = output.Point(source.Position(vertex), source.Tint(vertex));
                        return indices[local];
                    }
                    for (int i = 0; i < faces; i++)
                    {
                        if (!visible[i]) continue;
                        int t = firstIndex + 3 * i;
                        var ids = source.Indices;
                        output.Triangle(Copy(ids[t]), Copy(ids[t + 1]), Copy(ids[t + 2]));
                    }
                    if (first == output.Count)
                        throw new InvalidDataException($"Empty far canopy at {root}");
                }

                private void MarkFaces(Batch source, int start, int firstIndex, Vector3 root,
                    Quaternion orientation, float scale)
                {
                    Vector2 low = Vector2.positiveInfinity;
                    Vector2 high = Vector2.negativeInfinity;
                    for (int i = start; i < source.Count; i++)
                    {
                        Vector3 p = orientation * (source.Position(i) - root) * scale;
                        projected[i - start] = p;
                        low = Vector2.Min(low, p);
                        high = Vector2.Max(high, p);
                    }
                    int x0 = Mathf.FloorToInt(low.x), y0 = Mathf.FloorToInt(low.y);
                    int width = Mathf.CeilToInt(high.x) - x0;
                    int count = width * (Mathf.CeilToInt(high.y) - y0);
                    if (count > depth.Length)
                    {
                        depth = new float[count];
                        winner = new int[count];
                    }
                    Array.Fill(depth, float.PositiveInfinity, 0, count);
                    var ids = source.Indices;
                    for (int t = firstIndex; t < ids.Count; t += 3)
                    {
                        Vector3 a = projected[ids[t] - start];
                        Vector3 b = projected[ids[t + 1] - start];
                        Vector3 c = projected[ids[t + 2] - start];
                        Vector3 u = b - a, v = c - a;
                        float det = u.x * v.y - u.y * v.x;
                        if (Mathf.Abs(det) < .00001f) continue;
                        float inv = 1 / det;
                        int bottom = Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)));
                        int top = Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)));
                        int left = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)));
                        int right = Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
                        for (int y = bottom; y < top; y++)
                        for (int x = left; x < right; x++)
                        {
                            float dx = x + .5f - a.x, dy = y + .5f - a.y;
                            float l = (dx * v.y - dy * v.x) * inv;
                            float m = (dy * u.x - dx * u.y) * inv;
                            if (l < 0 || m < 0 || l + m > 1) continue;
                            int k = (y - y0) * width + x - x0;
                            float z = a.z + l * u.z + m * v.z;
                            if (z >= depth[k]) continue;
                            depth[k] = z;
                            winner[k] = (t - firstIndex) / 3;
                        }
                    }
                    for (int k = 0; k < count; k++)
                        if (depth[k] < float.PositiveInfinity) visible[winner[k]] = true;
                }
            }
        }
    }
}
