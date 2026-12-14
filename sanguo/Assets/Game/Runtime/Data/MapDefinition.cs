using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Data
{
    [CreateAssetMenu(menuName = "Sanguo/Map Definition")]
    public class MapDefinition : ScriptableObject
    {
        public string schemaVersion = "2.0";
        public int compilerVersion;
        public bool singleLayer;
        [System.NonSerialized] public FourBiomesGrid worldGrid;
        public List<GateState> initialGates = new();
        public string mapId;
        public int sourceRevision;
        public string sourceHash;
        public string projectionProfileId;
        public int worldRevision;
        public Rect boundsUV;
        public int chunkSizeUV;
        public List<ChunkDefinition> chunks = new();
        public List<TerrainCell> terrainCells = new();
        public List<ModuleInstance> moduleInstances = new();
        public List<NavigationSurface> surfaces = new();
        public List<ObstacleDefinition> obstacles = new();
        public List<ConnectorDefinition> connectors = new();
        public List<SpawnDefinition> spawns = new();
        public List<ValidationIssue> validationIssues = new();
        [System.NonSerialized]
        public MapCompilationReport buildReport;
    }
}
