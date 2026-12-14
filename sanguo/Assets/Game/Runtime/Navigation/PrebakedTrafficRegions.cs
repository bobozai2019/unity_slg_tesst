using System;
using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace Sanguo.Navigation
{
    internal static class PrebakedTrafficRegions
    {
        internal static Dictionary<int, NavMeshData> Build(MapDefinition map, PrebakedNavigationCatalog catalog,
            SquadRoutingObstacles traffic, float radius, List<string> rebuilt)
        {
            if (catalog.regions.Count == 0) throw new InvalidOperationException("Prebuilt traffic requires region metadata: " + map.mapId);
            var output = new Dictionary<int, NavMeshData>();
            try
            {
                foreach (PrebakedRegionRecord region in catalog.regions)
                {
                    var owned = region.surfaceIds.Count == 0
                        ? new HashSet<string>(map.surfaces.Where(surface => surface.surfaceId != "ground" && region.boundsUV.Overlaps(MapCompiler.PolygonBounds(surface.walkPolygonUV))).Select(surface => surface.surfaceId))
                        : new HashSet<string>(region.surfaceIds.Where(id => id != "ground"));
                    bool Touched(Vector3 position, float bodyRadius)
                    {
                        Rect body = new((Vector2)position - Vector2.one * (bodyRadius + radius + .16f), Vector2.one * (bodyRadius + radius + .16f) * 2);
                        return region.boundsUV.Overlaps(body) || map.surfaces.Any(surface => owned.Contains(surface.surfaceId) && MapCompiler.PolygonBounds(surface.walkPolygonUV).Overlaps(body));
                    }
                    if (!traffic.Bodies.Any(body => Touched(body.position, body.radius))) continue;
                    if (region.boundsUV.width > 256 || region.boundsUV.height > 256 || region.firstData < 0 || region.dataCount <= 0 || region.firstData + region.dataCount > catalog.data.Count)
                        throw new InvalidOperationException("Unbounded or invalid traffic bake region: " + region.regionId);
                    var local = ScriptableObject.CreateInstance<MapDefinition>();
                    local.singleLayer = map.singleLayer;
                    local.mapId = region.regionId;
                    local.sourceHash = map.sourceHash;
                    local.boundsUV = region.boundsUV;
                    try
                    {
                        if(map.worldGrid!=null) local.terrainCells.AddRange(map.worldGrid.Region(region.boundsUV));
                        else local.terrainCells.AddRange(map.terrainCells.Where(cell => region.boundsUV.Contains((Vector2)cell.coord + Vector2.one * .5f)));
                        local.moduleInstances.AddRange(map.moduleInstances.Where(module => region.boundsUV.Overlaps(MapCompiler.Bounds(module))));
                        var ids = new HashSet<string>(local.moduleInstances.Select(module => module.instanceId));
                        local.surfaces.Add(new NavigationSurface { surfaceId = "ground", walkPolygonUV = MapCompiler.Rectangle(region.boundsUV) });
                        foreach(var surface in map.surfaces)
                        {
                            if(!owned.Contains(surface.surfaceId)) continue;
                            if(map.worldGrid!=null && !traffic.Bodies.Any(body=>
                                Mathf.Abs(surface.heightModel.At(body.position)-body.position.z)<=.5f &&
                                MapCompiler.PolygonBounds(surface.walkPolygonUV).Overlaps(new Rect(
                                    (Vector2)body.position-Vector2.one*body.radius,Vector2.one*2*body.radius)))) continue;
                            local.surfaces.Add(surface);
                        }
                        var surfaces = new HashSet<string>(local.surfaces.Select(surface => surface.surfaceId));
                        local.obstacles.AddRange(map.obstacles.Where(obstacle => ids.Contains(obstacle.obstacleId) ||
                            map.singleLayer && region.boundsUV.Overlaps(MapCompiler.PolygonBounds(obstacle.polygonUV)) ||
                            obstacle.surfaceIds.Any(id => id != "ground" && surfaces.Contains(id)) && region.boundsUV.Overlaps(MapCompiler.PolygonBounds(obstacle.polygonUV))));
                        local.connectors.AddRange(map.connectors.Where(link => surfaces.Contains(link.fromSurfaceId) && surfaces.Contains(link.toSurfaceId)));
                        using var baked = new UnityNavMeshWorld(local, radius, traffic, catalog.buildTileSize,
                            null, worldTraffic: map.worldGrid != null);
                        IReadOnlyList<NavMeshData> data = baked.BakeData;
                        if(map.worldGrid!=null)
                        {
                            for(int i=0;i<data.Count;i++)
                            {
                                int slot=region.surfaceIds.IndexOf(local.surfaces[i].surfaceId);
                                if(slot<0) throw new InvalidOperationException("Unknown region surface");
                                output.Add(region.firstData+slot,Object.Instantiate(data[i]));
                            }
                            rebuilt.Add(region.regionId);
                            continue;
                        }
                        if (data.Count != region.dataCount) throw new InvalidOperationException("Traffic surface layout differs from prebuilt region: " + region.regionId);
                        for (int i = 0; i < data.Count; i++) output.Add(region.firstData + i, Object.Instantiate(data[i]));
                        rebuilt.Add(region.regionId);
                    }
                    finally { Release(local); }
                }
                return output;
            }
            catch
            {
                foreach (NavMeshData data in output.Values) Release(data);
                throw;
            }
        }

        internal static IEnumerable<NavMeshLinkData> Links(MapDefinition map, PrebakedNavigationCatalog catalog, SquadRoutingObstacles traffic, float radius)
        {
            var groundSolids = map.obstacles.Where(obstacle => obstacle.surfaceIds.Contains("ground") && !obstacle.obstacleId.StartsWith("water:"))
                .ToArray();
            var solidBounds=groundSolids.Select(o=>MapCompiler.PolygonBounds(o.polygonUV)).ToArray();
            const int tileSize = 16;
            var solidTiles = new Dictionary<Vector2Int, List<int>>();
            for (int index = 0; index < solidBounds.Length; index++)
            {
                Rect bounds = solidBounds[index];
                for (int u = Mathf.FloorToInt(bounds.xMin / tileSize); u <= Mathf.FloorToInt(bounds.xMax / tileSize); u++)
                    for (int v = Mathf.FloorToInt(bounds.yMin / tileSize); v <= Mathf.FloorToInt(bounds.yMax / tileSize); v++)
                    {
                        var key = new Vector2Int(u, v);
                        if (!solidTiles.TryGetValue(key, out var bucket)) solidTiles[key] = bucket = new List<int>();
                        bucket.Add(index);
                    }
            }
            foreach (PrebakedRegionLink link in catalog.regionLinks)
            {
                Vector2 normal = ((Vector2)(link.toUVH - link.fromUVH)).normalized;
                Vector2 tangent = new(-normal.y, normal.x);
                Vector2 middle = (link.fromUVH + link.toUVH) * .5f;
                float half = link.width * .5f - radius;
                if (half < 0) continue;
                var spans = new List<Vector2> { new(-half, half) };
                // Portal manifests sample cell centres. Fractional wall/prop bounds
                // can extend into the last nominally open cell. Clip the native
                // link against actual solid geometry, including the proxy radius.
                float crossingHalf = Vector3.Distance(link.fromUVH, link.toUVH) * .5f;
                // Query the full portal strip expanded by the same proxy radius.
                // Keep original obstacle order so clipping stays deterministic.
                Vector2 portalPadding = new Vector2(Mathf.Abs(tangent.x), Mathf.Abs(tangent.y)) * half + Vector2.one * radius;
                Vector2 min = Vector2.Min(link.fromUVH, link.toUVH) - portalPadding;
                Vector2 max = Vector2.Max(link.fromUVH, link.toUVH) + portalPadding;
                var candidates = new HashSet<int>();
                for (int u = Mathf.FloorToInt(min.x / tileSize); u <= Mathf.FloorToInt(max.x / tileSize); u++)
                    for (int v = Mathf.FloorToInt(min.y / tileSize); v <= Mathf.FloorToInt(max.y / tileSize); v++)
                        if (solidTiles.TryGetValue(new Vector2Int(u, v), out var bucket))
                            foreach (int index in bucket) candidates.Add(index);
                foreach (int index in candidates.OrderBy(value => value))
                {
                    Rect bounds = solidBounds[index];
                    Vector2 delta = bounds.center - middle;
                    float normalHalf = (Mathf.Abs(normal.x) * bounds.width + Mathf.Abs(normal.y) * bounds.height) * .5f;
                    if (Mathf.Abs(Vector2.Dot(delta, normal)) >= normalHalf + crossingHalf + radius) continue;
                    if(map.singleLayer)
                    {
                        var polygon=groundSolids[index].polygonUV;
                        if(Projection(polygon,middle,normal,tangent,crossingHalf+radius,out var interval))
                            spans=Subtract(spans,interval.x-radius,interval.y+radius);
                        if(spans.Count==0) break;
                        continue;
                    }
                    float center = Vector2.Dot(delta, tangent);
                    float tangentHalf = (Mathf.Abs(tangent.x) * bounds.width + Mathf.Abs(tangent.y) * bounds.height) * .5f + radius;
                    spans = Subtract(spans, center - tangentHalf, center + tangentHalf);
                    if (spans.Count == 0) break;
                }
                bool interrupted = false;
                if (traffic != null)
                    foreach (var body in traffic.Bodies)
                    {
                        Vector2 delta = (Vector2)body.position - middle;
                        if (Mathf.Abs(body.position.z - link.fromUVH.z) > .5f || Mathf.Abs(Vector2.Dot(delta, normal)) > Vector3.Distance(link.fromUVH, link.toUVH) * .5f + body.radius + radius + .16f) continue;
                        float center = Vector2.Dot(delta, tangent), padding = body.radius + radius + .16f;
                    if (center+padding<=-half || center-padding>=half) continue;
                    interrupted = true;
                        spans = Subtract(spans, center - padding, center + padding);
                    }
                foreach (Vector2 span in spans)
                {
                    // A long link can send a detour to the middle of a valley.
                    // Subdivide only the interrupted seam, preserving the free width.
                    int pieces = interrupted && map.worldGrid != null
                        ? Mathf.Max(1,Mathf.CeilToInt((span.y-span.x)/2f)) : 1;
                    float extent = (span.y-span.x)/pieces;
                    for (int k=0;k<pieces;k++)
                    {
                        float center = pieces == 1 ? (span.x+span.y)*.5f : span.x+(k+.5f)*extent;
                        Vector3 shift = (Vector3)(tangent * center);
                        yield return new NavMeshLinkData
                        {
                            startPosition = UnityNavMeshWorld.ToNative(link.fromUVH + shift),
                            endPosition = UnityNavMeshWorld.ToNative(link.toUVH + shift),
                            width = Mathf.Max(.01f,extent), bidirectional = true,
                            agentTypeID = 0, area = 0, costModifier = -1
                        };
                    }
                }
            }
        }

        // Clip each segment to the strip traversed by the disc before projecting onto the seam.
        private static bool Projection(List<Vector2> polygon,Vector2 origin,Vector2 normal,Vector2 tangent,
            float half,out Vector2 interval)
        {
            float low=float.PositiveInfinity, high=float.NegativeInfinity;
            for(int i=0;i<polygon.Count;i++)
            {
                Vector2 a=polygon[i]-origin, b=polygon[(i+1)%polygon.Count]-origin;
                float offset=Vector2.Dot(a,normal);
                float change=Vector2.Dot(b-a,normal);
                float from=0,to=1;
                if(Mathf.Abs(change)<.000001f)
                {
                    if(Mathf.Abs(offset)>half) continue;
                }
                else
                {
                    float u=(-half-offset)/change, v=(half-offset)/change;
                    from=Mathf.Max(0,Mathf.Min(u,v));
                    to=Mathf.Min(1,Mathf.Max(u,v));
                    if(to<from) continue;
                }
                float first=Vector2.Dot(Vector2.Lerp(a,b,from),tangent);
                float last=Vector2.Dot(Vector2.Lerp(a,b,to),tangent);
                low=Mathf.Min(low,Mathf.Min(first,last));
                high=Mathf.Max(high,Mathf.Max(first,last));
            }
            interval=new Vector2(low,high);
            return low<=high;
        }

        private static List<Vector2> Subtract(List<Vector2> spans, float min, float max)
        {
            var free = new List<Vector2>();
            foreach (Vector2 span in spans)
            {
                if (max <= span.x || min >= span.y) { free.Add(span); continue; }
                if (min > span.x) free.Add(new Vector2(span.x, min));
                if (max < span.y) free.Add(new Vector2(max, span.y));
            }
            return free;
        }

        private static void Release(Object value)
        {
            if (Application.isPlaying) Object.Destroy(value); else Object.DestroyImmediate(value);
        }
    }
}
