using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class MapCompilationReport
    {
        public List<string> changedChunks = new();
        public List<string> rebuiltChunks = new();
        public List<string> reusedChunks = new();
        public List<string> removedChunks = new();
        public int generatedModules;
        public int rebuiltSurfacePairs;
        public int reusedSurfacePairs;
    }

    // An authoring-session cache. Snapshots receive deep copies, never cache-owned objects.
    // Fingerprints intentionally exclude global revisions: native Inspector and Undo edits
    // must invalidate by actual content even when callers did not invoke MapEditing.Touch.
    public sealed class MapCompilationCache
    {
        private sealed class ChunkEntry
        {
            public string signature;
            public Vector2Int coord;
            public Geometry fragment;
        }

        internal sealed class Geometry
        {
            public List<NavigationSurface> surfaces = new();
            public List<ObstacleDefinition> obstacles = new();
            public List<ConnectorDefinition> connectors = new();
        }

        private sealed class PairEntry
        {
            public string signature;
            public ConnectorDefinition connector;
        }

        private readonly Dictionary<string, ChunkEntry> chunks = new();
        private readonly Dictionary<string, PairEntry> pairs = new();
        private HashSet<string> currentPairs;
        private string identity;
        public MapCompilationReport LastReport { get; private set; } = new();

        internal void Compile(MapAuthoring source, MapDefinition output)
        {
            string nextIdentity = source.mapId + ":" + source.chunkSizeUV + ":" + source.projectionProfileId + ":" + MapCompiler.Version;
            if (source.SingleLayer)
                nextIdentity += System.FormattableString.Invariant(
                    $"|single-layer-v1|{GridSpec.World.Revision}|{source.worldOrigin.x:F5},{source.worldOrigin.y:F5}");
            if (nextIdentity != identity)
            {
                chunks.Clear();
                pairs.Clear();
                identity = nextIdentity;
            }

            LastReport = new MapCompilationReport();
            currentPairs = new HashSet<string>();
            var signatures = new Dictionary<string, string>();
            var dirtyCoords = new HashSet<Vector2Int>();
            foreach (ChunkDefinition chunk in source.chunks)
            {
                var text = new StringBuilder(JsonUtility.ToJson(chunk.boundsUV));
                text.Append(JsonUtility.ToJson(chunk.coordXY)).Append(chunk.contentRef);
                foreach (TerrainCell cell in source.terrainCells)
                    if (MapEditing.ChunkCoord(cell.coord, source.chunkSizeUV) == chunk.coordXY)
                        text.Append(JsonUtility.ToJson(cell));
                foreach (ModuleInstance module in source.moduleInstances)
                    if (module.owningChunkId == chunk.chunkId || Touches(MapCompiler.Bounds(module), chunk.boundsUV))
                        text.Append(JsonUtility.ToJson(module));
                foreach (NavigationSurface surface in source.authoredSurfaces)
                    if (Touches(MapCompiler.PolygonBounds(surface.walkPolygonUV), chunk.boundsUV))
                        text.Append(JsonUtility.ToJson(surface));
                foreach (ConnectorDefinition connector in source.authoredConnectors)
                    if (ContainsClosed(chunk.boundsUV, connector.entryUVH) || ContainsClosed(chunk.boundsUV, connector.exitUVH))
                        text.Append(JsonUtility.ToJson(connector));
                if (source.SingleLayer)
                {
                    Rect area = chunk.boundsUV;
                    area.position += source.worldOrigin;
                    if (source.terrace != null && Touches(source.terrace.Bounds,area))
                        text.Append(source.terrace.Signature);
                    foreach (var city in (source.systemCities ?? Array.Empty<SystemCityGeometry>()).OrderBy(c => c.Definition.cityId, System.StringComparer.Ordinal))
                        if (Touches(city.Bounds, area)) text.Append(city.Signature);
                }
                string signature = Hash(text.ToString());
                signatures.Add(chunk.chunkId, signature);
                if (!chunks.TryGetValue(chunk.chunkId, out ChunkEntry old) || old.signature != signature || old.coord != chunk.coordXY)
                {
                    dirtyCoords.Add(chunk.coordXY);
                    if (old != null)
                        dirtyCoords.Add(old.coord);
                    LastReport.changedChunks.Add(chunk.chunkId);
                }
            }

            foreach (string id in chunks.Keys.ToArray())
                if (!signatures.ContainsKey(id))
                {
                    dirtyCoords.Add(chunks[id].coord);
                    chunks.Remove(id);
                    LastReport.removedChunks.Add(id);
                }

            // Include corner neighbors: a circular footprint can touch a diagonal seam.
            foreach (ChunkDefinition chunk in source.chunks)
            {
                bool dirty = !chunks.ContainsKey(chunk.chunkId) || dirtyCoords.Any(x => Mathf.Abs(x.x - chunk.coordXY.x) <= 1 && Mathf.Abs(x.y - chunk.coordXY.y) <= 1);
                if (dirty)
                {
                    var geometry = new Geometry();
                    foreach (TerrainCell cell in source.terrainCells)
                        if (cell.terrain == TerrainKind.Water && MapEditing.ChunkCoord(cell.coord, source.chunkSizeUV) == chunk.coordXY)
                            geometry.obstacles.Add(new ObstacleDefinition { obstacleId = $"water:{cell.coord.x}:{cell.coord.y}", surfaceIds = new List<string> { "ground" }, polygonUV = MapCompiler.Rectangle(new Rect(cell.coord, Vector2.one)) });
                    foreach (ModuleInstance module in source.moduleInstances)
                        if (module.owningChunkId == chunk.chunkId)
                        {
                            MapCompiler.CompileModule(geometry, module);
                            LastReport.generatedModules++;
                        }

                    chunks[chunk.chunkId] = new ChunkEntry
                    {
                        signature = signatures[chunk.chunkId],
                        coord = chunk.coordXY,
                        fragment = geometry
                    };
                    LastReport.rebuiltChunks.Add(chunk.chunkId);
                }
                else
                    LastReport.reusedChunks.Add(chunk.chunkId);
                Geometry fragment = chunks[chunk.chunkId].fragment;
                output.surfaces.AddRange(fragment.surfaces.Select(Clone));
                output.obstacles.AddRange(fragment.obstacles.Select(Clone));
                output.connectors.AddRange(fragment.connectors.Select(Clone));
            }
        }

        internal ConnectorDefinition Connect(NavigationSurface from, NavigationSurface to)
        {
            string key = from.surfaceId + "->" + to.surfaceId;
            currentPairs.Add(key);
            string signature = Hash(JsonUtility.ToJson(from) + JsonUtility.ToJson(to));
            if (pairs.TryGetValue(key, out PairEntry entry) && entry.signature == signature)
            {
                LastReport.reusedSurfacePairs++;
                return entry.connector == null ? null : Clone(entry.connector);
            }

            ConnectorDefinition connector = MapCompiler.ConnectPair(from, to);
            pairs[key] = new PairEntry
            {
                signature = signature,
                connector = connector
            };
            LastReport.rebuiltSurfacePairs++;
            return connector == null ? null : Clone(connector);
        }

        internal void Finish()
        {
            foreach (string key in pairs.Keys.ToArray())
                if (!currentPairs.Contains(key))
                    pairs.Remove(key);
        }

        internal static T Clone<T>(T value) => JsonUtility.FromJson<T>(JsonUtility.ToJson(value));
        public static bool Touches(Rect a, Rect b) => a.xMax >= b.xMin - 0.001f && a.xMin <= b.xMax + 0.001f && a.yMax >= b.yMin - 0.001f && a.yMin <= b.yMax + 0.001f;
        public static bool ContainsClosed(Rect rect, Vector2 point) => point.x >= rect.xMin - 0.001f && point.x <= rect.xMax + 0.001f && point.y >= rect.yMin - 0.001f && point.y <= rect.yMax + 0.001f;
        public static string Hash(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }
    }
}
