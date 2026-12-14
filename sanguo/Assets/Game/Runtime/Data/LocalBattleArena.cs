using System;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class LocalBattleArena
    {
        public const int Size = 64;
        public const int X = 242;
        public const int Z = 428;
        public string hash;
        private int offsetX, offsetZ;
        public int OriginX => X + offsetX;
        public int OriginZ => Z + offsetZ;

        // PlayerCitySites stores heights at odd world coordinates, in tenths. Zero means shore/water.
        public static LocalBattleArena AroundCity(Vector3 city, byte[] sites)
        {
            return FromTerrain(Mathf.RoundToInt(city.x) - Size / 2, Mathf.RoundToInt(city.z) - Size / 2, sites);
        }

        public static LocalBattleArena FromTerrain(int originX, int originZ, byte[] sites)
        {
            if (sites == null || sites.Length != 528 * 960) throw new ArgumentException(nameof(sites));
            var arena = new LocalBattleArena
            {
                offsetX = originX - X,
                offsetZ = originZ - Z,
                hash = "terrain-" + originX + "-" + originZ
            };
            int Sample(int u, int v)
            {
                if (arena.OriginX + u < -197 || arena.OriginZ + v < -479) return 0;
                int x = (arena.OriginX + u + 197) / 2;
                int z = (arena.OriginZ + v + 479) / 2;
                return (uint)x < 528 && (uint)z < 960 ? sites[z * 528 + x] : 0;
            }
            for (int v = 0; v <= Size; v++)
            for (int u = 0; u <= Size; u++)
            {
                int x = u & ~1, z = v & ~1;
                int a = Sample(x, z), b = Sample(x + 2, z), c = Sample(x, z + 2), d = Sample(x + 2, z + 2);
                float t = (u & 1) * .5f;
                float h = Mathf.Lerp(Mathf.Lerp(a, b, t), Mathf.Lerp(c, d, t), (v & 1) * .5f);
                arena.heights[v * (Size + 1) + u] = (h - 20) * .1f;
                if (u == Size || v == Size) continue;
                int low = Math.Min(Math.Min(a, b), Math.Min(c, d));
                int high = Math.Max(Math.Max(a, b), Math.Max(c, d));
                arena.blocked[v * Size + u] = low == 0 || high - low > 9;
            }
            return arena;
        }
        public float[] heights = new float[(Size + 1) * (Size + 1)];
        public bool[] blocked = new bool[Size * Size];

        public Vector3 World(Vector3 uvh) => World(uvh.x, uvh.y) + Vector3.up * uvh.z;

        [NonSerialized] public FourBiomesGrid grid;
        [NonSerialized] public Sanguo.Navigation.PrebakedNavigationCatalog navigation;
        [NonSerialized] public Vector2Int? playerOrigin;

        public Vector3 World(float u, float v)
        {
            if(grid!=null) return new Vector3(u+OriginX,grid.Elevation(u,v),v+OriginZ);
            int x = Mathf.Clamp(Mathf.FloorToInt(u), 0, Size - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(v), 0, Size - 1);
            int i = z * (Size + 1) + x;
            float a = Mathf.Lerp(heights[i], heights[i + 1], u - x);
            float b = Mathf.Lerp(heights[i + Size + 1], heights[i + Size + 2], u - x);
            return new Vector3(u + OriginX, Mathf.Lerp(a, b, v - z), v + OriginZ);
        }

        [NonSerialized] public SystemCityGeometry[] systemCities;
        [NonSerialized] public TerraceGeometry terrace;

        public MapDefinition Compile()
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            try
            {
                source.mapId = "local-battle-" + hash;
                source.chunkSizeUV = Size;
                source.worldOrigin = new Vector2(OriginX,OriginZ);
                source.systemCities = systemCities;
                source.terrace = terrace;
                MapEditing.AddChunk(source, Vector2Int.zero);
                for (int i = 0; i < source.terrainCells.Count; i++)
                {
                    var cell = source.terrainCells[i];
                    if (!blocked[cell.coord.y * Size + cell.coord.x]) continue;
                    cell.terrain = TerrainKind.Water;
                    source.terrainCells[i] = cell;
                }
                return MapCompiler.Build(source, worldGrid: grid);
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(source);
                else UnityEngine.Object.DestroyImmediate(source);
            }
        }
    }
}
