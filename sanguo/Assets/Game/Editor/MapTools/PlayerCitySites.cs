using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        [MenuItem("Sanguo/Map Workshop/Bake Four Biomes City Sites")]
        public static void BakeCitySites()
        {
            var sources = new[] { Bamboo, RedOasis, RiceCountry, SnowPass };
            var landscape = new CombinedLandscape(sources.Select((source, i) =>
                new CombinedRegion(source, i % 2, i / 2)).ToArray());
            // Cell centers at one unit inside each 2x2 cell. Zero is reserved for water.
            const int width = 528;
            var samples = new byte[width * 960];
            var probe = new GameObject("City surface probe").AddComponent<MeshCollider>();
            try
            {
                for (int z = 0; z < 10; z++)
                for (int x = 0; x < 8; x++)
                {
                    var tile = AssetDatabase.LoadAssetAtPath<GameObject>(
                        $"Assets/Game/Content/Biomes/FourBiomesWorld/tile-{x}-{z}/Tile.prefab");
                    var ground = tile.GetComponentsInChildren<MeshFilter>().Single(f =>
                        f.sharedMesh.name == "Transition terrain" || f.sharedMesh.name == "Terrain" || f.sharedMesh.name == "Foothills");
                    probe.transform.position = ground.transform.position;
                    probe.sharedMesh = ground.sharedMesh;
                    Physics.SyncTransforms();
                    for (int j = z * 96; j < (z + 1) * 96; j++)
                    for (int i = x * 66; i < (x + 1) * 66; i++)
                    {
                        Vector2 point = WorldBounds.min + new Vector2(i * 2 + 1, j * 2 + 1);
                        if (landscape.Shore(point) < 1.6f) continue;
                        var ray = new Ray(new Vector3(point.x, 40, point.y), Vector3.down);
                        if (!probe.Raycast(ray, out var hit, 60))
                            throw new InvalidDataException($"Missing ground at {point}, tile {x},{z}");
                        samples[j * width + i] = (byte)Mathf.Clamp(Mathf.CeilToInt(hit.point.y * 10) + 20, 1, 255);
                    }
                }
                File.WriteAllBytes("Assets/Game/Content/Shared/PlayerCity/Sites.bytes", samples);
                AssetDatabase.Refresh();
            }
            finally
            {
                Object.DestroyImmediate(probe.gameObject);
            }
        }
    }
}
