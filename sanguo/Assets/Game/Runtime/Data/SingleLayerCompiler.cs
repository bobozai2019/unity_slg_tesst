using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanguo.Data
{
    public static class SingleLayerCompiler
    {
        internal static void Append(MapAuthoring source, MapDefinition map)
        {
            map.singleLayer = true;
            var occupied = new HashSet<HexCoord>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (source.terrace != null)
            {
                source.terrace.Append(map,source.worldOrigin);
                occupied.UnionWith(source.terrace.Occupied);
                ids.Add(source.terrace.Id);
            }
            foreach (var city in (source.systemCities ?? Array.Empty<SystemCityGeometry>()).OrderBy(x => x.Definition.cityId, StringComparer.Ordinal))
            {
                var def = city.Definition;
                Vector2 origin = source.worldOrigin;
                if (!ids.Add(def.cityId) || def.footprint.At(def.worldHex.Cell).Any(c => !occupied.Add(c)))
                {
                    map.validationIssues.Add(new ValidationIssue { code = "DUPLICATE_CITY", objectId = def.cityId,
                        positionUVH = city.Center-origin, reason = "Duplicate id or overlapping construction footprint" });
                    continue;
                }
                var gate = def.gates.Single();
                string gateId = gate.Id(def.cityId);
                foreach (var part in city.Parts)
                {
                    var ring = part.Polygon.Select(p => p-origin).ToList();
                    if (ring.Any(p => !map.boundsUV.Contains(p)))
                        map.validationIssues.Add(new ValidationIssue { code = "OUTSIDE_CITY", objectId = part.Id,
                            positionUVH = ring[0], reason = "Incomplete city in navigation window" });
                    map.obstacles.Add(new ObstacleDefinition { obstacleId = part.Id,
                        polygonUV = ring, surfaceIds = new List<string> { "ground" } });
                    if (!part.Kind.HasValue) continue;
                    bool door = part.Kind == RegionKind.Passage;
                    map.surfaces.Add(new NavigationSurface
                    {
                        surfaceId = door ? gateId + ":passage" : part.Id,
                        role = door ? SurfaceRole.GatePassage : part.Kind == RegionKind.Stair ? SurfaceRole.Stair : SurfaceRole.WallTop,
                        walkPolygonUV = new List<Vector2>(ring),
                        heightModel = new HeightModel { baseHeight = part.Base - Vector2.Dot(part.Rise,ring[0]), slopeUV = part.Rise }
                    });
                    if (!door) continue;
                    var bounds = MapCompiler.PolygonBounds(ring);
                    map.moduleInstances.Add(new ModuleInstance
                    {
                        instanceId = gateId, moduleId = "single-layer-gate", kind = ModuleKind.Gate,
                        positionUVH = bounds.center, sizeUV = bounds.size,
                        owningChunkId = MapEditing.ChunkId(MapEditing.ChunkCoord(bounds.center,map.chunkSizeUV)),
                        overlappedChunkIds = map.chunks.Where(c => MapCompilationCache.Touches(bounds,c.boundsUV))
                            .Select(c => c.chunkId).ToList()
                    });
                    map.initialGates.Add(new GateState { gateId = gateId,
                        status = gate.initial == PassageState.Open ? GateStatus.Open :
                            gate.initial == PassageState.Destroyed ? GateStatus.Destroyed : GateStatus.Closed,
                        hp = gate.initial == PassageState.Destroyed ? 0 : 1000 });
                }
                int serial = 0;
                foreach (var edge in city.OpenEdges)
                {
                    Vector2 center = (edge.A + edge.B)*.5f-origin;
                    Vector3 p = new(center.x,center.y,edge.Height);
                    map.connectors.Add(new ConnectorDefinition
                    {
                        connectorId = def.cityId + ":edge-" + serial++,
                        fromSurfaceId = edge.From, toSurfaceId = edge.To, width = Vector2.Distance(edge.A,edge.B),
                        entryUVH = p, exitUVH = p, gateId = edge.From == gateId + ":passage" ? gateId : null
                    });
                }
            }
        }
    }
}
