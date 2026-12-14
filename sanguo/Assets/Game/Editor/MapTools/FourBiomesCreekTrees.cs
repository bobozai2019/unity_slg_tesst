using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed partial class LookBake
        {
            private List<Vector3> originalRings;

            public Mesh CreekSilhouettes(out List<Vector3> original)
            {
                original = originalRings = new List<Vector3>();
                BuildWorldGeometry();
                return distantTrees.Build("TreeSilhouettes");
            }
        }

        // Regenerate from the same seeds and input terrain as ExportWorld. Validate
        // the entire selection before saving only the existing far-tree assets.
        public static int UpdateCreekTreeSilhouettes(bool sampleOnly = true, bool restoreOriginal = false)
        {
            var regions = new[] { Bamboo, RedOasis, RiceCountry, SnowPass }
                .Select((sample, i) => new CombinedRegion(sample, i % 2, i / 2)).ToArray();
            var landscape = new CombinedLandscape(regions);
            var previous = activeSample;
            var pending = new List<(string path, Mesh mesh)>();
            try
            {
                activeSample = Bamboo;
                for (int z = 0; z < 5; z++)
                for (int x = 0; x < 4; x++)
                {
                    if (sampleOnly && (x != 1 || z != 4)) continue;
                    string folder = $"{CombinedRoot}/tile-{x}-{z}";
                    string path = folder + "/TreeSilhouettes.asset";
                    var current = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (!current || EditorUtility.IsDirty(current))
                        throw new InvalidDataException("Missing or unsaved mesh at " + path);
                    var tile = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Tile.prefab");
                    var ground = tile.GetComponentsInChildren<MeshFilter>().Single(f =>
                        f.sharedMesh.name is "Terrain" or "Transition terrain" or "Foothills");
                    var bake = new LookBake(ground.sharedMesh, regions[0].tiles[x, z], landscape);
                    var next = bake.CreekSilhouettes(out var original);
                    pending.Add((path, next));
                    if (PrepareCreekUpdate(current, next, original, restoreOriginal)) continue;
                    pending.RemoveAt(pending.Count - 1);
                    Object.DestroyImmediate(next);
                }

                foreach (var item in pending)
                {
                    item.mesh.UploadMeshData(true);
                    AssetDatabase.SaveAssetIfDirty(PersistWorldAsset(item.mesh, item.path));
                }
                return pending.Count;
            }
            finally
            {
                activeSample = previous;
                foreach (var item in pending)
                    if (item.mesh && !EditorUtility.IsPersistent(item.mesh)) Object.DestroyImmediate(item.mesh);
            }
        }

        private static bool PrepareCreekUpdate(Mesh current, Mesh next, List<Vector3> original, bool restoreOriginal)
        {
            string path = AssetDatabase.GetAssetPath(current);
            if (current.vertexCount != next.vertexCount || current.subMeshCount != 1 ||
                current.indexFormat != next.indexFormat || current.GetIndexCount(0) != next.GetIndexCount(0) ||
                !current.GetVertexAttributes().SequenceEqual(next.GetVertexAttributes()))
                throw new InvalidDataException("Tree mesh layout changed at " + path);

            using var snapshot = MeshUtility.AcquireReadOnlyMeshData(current);
            var data = snapshot[0];
            using var vertices = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp);
            using var colors = new NativeArray<Color32>(data.vertexCount, Allocator.Temp);
            using var indices = new NativeArray<int>((int)current.GetIndexCount(0), Allocator.Temp);
            data.GetVertices(vertices);
            data.GetColors(colors);
            data.GetIndices(indices, 0);
            if (!indices.ToArray().SequenceEqual(next.triangles) || !colors.ToArray().SequenceEqual(next.colors32))
                throw new InvalidDataException("Tree indices or colours changed at " + path);

            var points = next.vertices;
            bool oldShape = true, newShape = true;
            for (int i = 0; i < points.Length; i++)
            {
                int slot = i % 8;
                Vector3 before = slot < 6 ? original[i / 8 * 6 + slot] : points[i];
                oldShape &= vertices[i].Equals(before);
                newShape &= vertices[i].Equals(points[i]);
                if (!oldShape && !newShape)
                    throw new InvalidDataException($"Unexpected tree vertex {i} at {path}");
                if (restoreOriginal && slot < 6) points[i] = before;
            }
            if (!restoreOriginal) return !newShape;
            if (oldShape) return false;

            // Rebuild both mesh and submesh bounds from the unchanged triangle order.
            next.vertices = points;
            next.SetTriangles(next.triangles, 0, calculateBounds: true);
            return true;
        }
    }
}
