using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    [CreateAssetMenu(menuName = "Sanguo/Map Authoring")]
    public class MapAuthoring : ScriptableObject
    {
        // Generated world-space inputs. Legacy serialized maps retain their original schema and hashes.
        [System.NonSerialized] public SystemCityGeometry[] systemCities;
        [System.NonSerialized] public Vector2 worldOrigin;
        [System.NonSerialized] public TerraceGeometry terrace;
        public bool SingleLayer => systemCities != null || terrace != null;
        public string schemaVersion = "2.0";
        public string mapId;
        public int sourceRevision;
        public string projectionProfileId = "fixed_oblique_v2";
        public Rect boundsUV;
        public int chunkSizeUV = 16;
        public int worldRevision;
        public List<ChunkDefinition> chunks = new();
        public List<TerrainCell> terrainCells = new();
        public List<ModuleInstance> moduleInstances = new();
        public List<NavigationSurface> authoredSurfaces = new();
        public List<ConnectorDefinition> authoredConnectors = new();
        public List<SpawnDefinition> spawns = new();
    }

}
