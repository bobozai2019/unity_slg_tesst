using System.IO;
using System.Linq;
using Sanguo.Data;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        public const string BattleArenaPath = "Assets/Game/Content/Definitions/LocalBattle/Arena.json";
        private static string BattleTile(int z) =>
            $"Assets/Game/Content/Biomes/FourBiomesWorld/tile-3-{z}/Tile.prefab";

        public static string BattleTerrainHash() =>
            AssetDatabase.GetAssetDependencyHash(BattleTile(4)).ToString() +
            AssetDatabase.GetAssetDependencyHash(BattleTile(5)).ToString();

        [MenuItem("Sanguo/Battle/Bake Local Arena")]
        public static void BakeLocalArena()
        {
            var sources = new[] { Bamboo, RedOasis, RiceCountry, SnowPass };
            var landscape = new CombinedLandscape(sources.Select((source, i) =>
                new CombinedRegion(source, i % 2, i / 2)).ToArray());
            var arena = new LocalBattleArena { hash = BattleTerrainHash() };
            const int size = LocalBattleArena.Size;
            var probe = new GameObject("Local arena probe").AddComponent<MeshCollider>();
            try
            {
                for (int tile = 4; tile <= 5; tile++)
                {
                    var terrain = AssetDatabase.LoadAssetAtPath<GameObject>(BattleTile(tile))
                        .GetComponentsInChildren<MeshFilter>().Single(f => f.sharedMesh.name == "Transition terrain");
                    probe.transform.position = terrain.transform.position;
                    probe.sharedMesh = terrain.sharedMesh;
                    Physics.SyncTransforms();
                    for (int v = 0; v <= size; v++)
                    {
                        int z = LocalBattleArena.Z + v;
                        if ((z < 480) != (tile == 4)) continue;
                        for (int u = 0; u <= size; u++)
                        {
                            int x = LocalBattleArena.X + u;
                            var ray = new Ray(new Vector3(x, 40, z), Vector3.down);
                            if (!probe.Raycast(ray, out var hit, 60))
                                throw new InvalidDataException($"Missing terrain {x},{z}");
                            arena.heights[v * (size + 1) + u] = hit.point.y;
                            if (v == size || u == size) continue;
                            arena.blocked[v * size + u] = landscape.Shore(new Vector2(x + .5f, z + .5f)) < 1.6f;
                        }
                    }
                }
                for (int v = 0; v < size; v++)
                for (int u = 0; u < size; u++)
                {
                    float h = arena.World(u + .5f, v + .5f).y;
                    for (int k = 0; k < 4; k++)
                        if (Mathf.Abs(arena.World(u + k % 2, v + k / 2).y - h) > .3f)
                            arena.blocked[v * size + u] = true;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(BattleArenaPath));
                File.WriteAllText(BattleArenaPath, JsonUtility.ToJson(arena));
                AssetDatabase.Refresh();
                Debug.Log("Local arena blocked cells " + arena.blocked.Count(b => b));
            }
            finally
            {
                Object.DestroyImmediate(probe.gameObject);
            }
        }
    }
}
