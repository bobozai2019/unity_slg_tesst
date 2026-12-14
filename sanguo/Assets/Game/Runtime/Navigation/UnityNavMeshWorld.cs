using System;
using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Sanguo.Navigation
{
    // Navigation uses ordinary 3D coordinates (u,h,v); only presentation is oblique.
    public sealed class UnityNavMeshWorld : IDisposable
    {
        private readonly MapDefinition map;
        private readonly float radius;
        private readonly SquadRoutingObstacles traffic;
        private readonly List<Mesh> meshes = new();
        private readonly List<NavMeshBuildSource> sources = new();
        private readonly List<(ConnectorDefinition definition, NavMeshLinkData data)> surfaceLinks = new();
        private readonly List<NavMeshLinkData> regionLinks = new();
        private readonly HashSet<string> adjustedGroundPortals = new();
        private readonly List<(Vector3 approach, Vector3 landing)> portalSeams = new();
        private readonly List<NavMeshData> upperData = new();
        private static readonly Dictionary<NavMeshData,int> upperOwners = new();
        private void OwnUpper(NavMeshData item)
        {
            upperData.Add(item);
            upperOwners.TryGetValue(item,out int count);
            upperOwners[item] = count + 1;
        }
        public int CreatedSurfaces { get; private set; }
        public int Registrations { get; private set; }
        private readonly Dictionary<Vector2Int, List<NavigationSurface>> surfaceTiles = new();
        private readonly List<Rect> nonGroundBounds = new();
        private NavigationSurface groundSurface;
        private readonly Dictionary<string, List<Vector2>> contourDirections = new();
        private static readonly LinkedList<UnityNavMeshWorld> living = new();
        private LinkedListNode<UnityNavMeshWorld> lifetime;
        private NavMeshData data;
        private readonly PrebakedNavigationCatalog worldCatalog;
        private readonly HashSet<int> sharedSurfaceRegions = new();
        private bool ownsData = true;
        private readonly List<NavMeshData> ownedRegionData = new();
        public List<string> RebuiltRegionIds { get; } = new();
        public IReadOnlyList<NavMeshData> BakeData => new[] { data }.Concat(upperData).ToArray();
        public bool IsDisposed => data == null;
        public double BuildMilliseconds { get; private set; }
        public string Backend => "Unity NavMesh";
        public string LastQueryStatus { get; private set; }
        public Action<string, double> QueryTimingObserver { get; set; }
        public static Vector3 ToNative(Vector3 uvh) => new(uvh.x, uvh.z, uvh.y);
        public static Vector3 FromNative(Vector3 xyz) => new(xyz.x, xyz.z, xyz.y);

        public UnityNavMeshWorld(MapDefinition map, float radius = .5f, SquadRoutingObstacles traffic = null, int tileSize = 128)
            : this(map, radius, traffic, tileSize, null) { }

        internal UnityNavMeshWorld(MapDefinition map, float radius, SquadRoutingObstacles traffic,
            int tileSize, UnityNavMeshWorld shared, bool worldTraffic = false)
        {
            this.map = map;
            this.radius = radius;
            this.traffic = traffic;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            IndexSurfaces();
            IndexContourDirections();
            var holes = map.singleLayer ? map.obstacles.Where(o => o.surfaceIds.Contains("ground") &&
                !o.obstacleId.StartsWith("water:")).Select(o => o.polygonUV).ToList() : null;
            foreach (var group in map.terrainCells.Where(c => c.terrain != TerrainKind.Water).GroupBy(c => c.road == RoadKind.Stone ? 3 : c.road == RoadKind.Dirt ? 4 : 0))
            {
                var vertices = new List<Vector3>(); var triangles = new List<int>();
                foreach (var rect in NavMeshSourceGeometry.MergeGroundCells(group))
                {
                    if (holes != null)
                    {
                        GroundCutouts.Append(rect, holes, vertices, triangles);
                        continue;
                    }
                    Quad(vertices, triangles, new Vector3(rect.xMin, rect.yMin, 0), new Vector3(rect.xMax, rect.yMin, 0),
                        new Vector3(rect.xMax, rect.yMax, 0), new Vector3(rect.xMin, rect.yMax, 0));
                }
                AddMesh(vertices, triangles, group.Key);
            }
            foreach (var module in map.moduleInstances)
            {
                if (map.singleLayer) continue;
                var obstacle = map.obstacles.FirstOrDefault(o => o.obstacleId == module.instanceId && o.surfaceIds.Contains("ground"));
                if (obstacle == null) continue;
                Rect bounds = MapCompiler.PolygonBounds(obstacle.polygonUV);
                float floor = module.positionUVH.z;
                if (module.kind == ModuleKind.Gate)
                {
                    Box(bounds, floor + 3, 1, 1);
                    Modifier(bounds, floor, .2f);
                }
                else if (module.kind == ModuleKind.Stair)
                {
                    Modifier(bounds, floor, .12f);
                }
                else if (module.kind == ModuleKind.Wall)
                    Box(bounds, floor, 4, 1);
                else
                    Box(bounds, floor, 8, 1);
            }
            AddTraffic(sources, map.surfaces.Single(s => s.surfaceId == "ground"), traffic);
            PrepareSurfaceLinks();
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = radius;
            settings.agentHeight = 1;
            settings.agentClimb = .2f;
            settings.agentSlope = 60;
            settings.overrideVoxelSize = true;
            // Four samples per radius on temporary world ground only. Exact proxy
            // sweeps, the static meshes and the higher-resolution decks stay unchanged.
            settings.voxelSize = worldTraffic ? Mathf.Min(.125f,radius / 4) :
                Mathf.Min(map.singleLayer && traffic!=null ? .08f : .05f, radius / 6);
            settings.overrideTileSize = true;
            settings.tileSize = tileSize;
            settings.minRegionArea = 0;
            var boundsUV = map.boundsUV;
            data = NavMeshBuilder.BuildNavMeshData(settings, sources,
                new Bounds(new Vector3(boundsUV.center.x, 4, boundsUV.center.y), new Vector3(boundsUV.width + 4, 24, boundsUV.height + 4)), Vector3.zero, Quaternion.identity);
            if (data == null) throw new InvalidOperationException("Unity NavMesh bake failed");
            settings.agentRadius = radius;
            foreach (var surface in map.surfaces.Where(surface => surface.surfaceId != "ground"))
            {
                if (shared != null)
                {
                    Rect area = MapCompiler.PolygonBounds(surface.walkPolygonUV);
                    area = Rect.MinMaxRect(area.xMin-1,area.yMin-1,area.xMax+1,area.yMax+1);
                    if (!traffic.Bodies.Any(body => area.Contains(body.position) ||
                        area.Overlaps(new Rect((Vector2)body.position-Vector2.one*body.radius, Vector2.one*2*body.radius))))
                    {
                        OwnUpper(shared.upperData[upperData.Count]);
                        continue;
                    }
                }
                var vertices = surface.walkPolygonUV.Select(point => ToNative(new Vector3(point.x, point.y, surface.heightModel.At(point)))).ToList();
                var triangles = NavMeshSourceGeometry.Triangulate(surface.walkPolygonUV);
                var mesh = new Mesh { name = "NavMesh surface " + surface.surfaceId, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds(); meshes.Add(mesh);
                var input = new List<NavMeshBuildSource> { new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Mesh, sourceObject = mesh, transform = Matrix4x4.identity, area = 0 } };
                foreach (var blocker in map.obstacles.Where(o => o.surfaceIds.Contains(surface.surfaceId)))
                {
                    var box = MapCompiler.PolygonBounds(blocker.polygonUV);
                    input.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.ModifierBox, area = 1,
                        size = new Vector3(box.width, 2, box.height), transform = Matrix4x4.TRS(new Vector3(box.center.x, surface.heightModel.At(box.center), box.center.y), Quaternion.identity, Vector3.one) });
                }
                AddTraffic(input, surface, traffic);
                var bounds = mesh.bounds; bounds.Expand(4);
                var surfaceSettings = settings;
                surfaceSettings.voxelSize = Mathf.Min(.01f, radius / 10);
                var baked = NavMeshBuilder.BuildNavMeshData(surfaceSettings, input, bounds, Vector3.zero, Quaternion.identity);
                if (baked == null) throw new InvalidOperationException("Unity NavMesh bake failed on " + surface.surfaceId);
                baked.name = map.mapId + " " + surface.surfaceId;
                OwnUpper(baked);
                CreatedSurfaces++;
            }
            CreatedSurfaces++;
            data.name = map.mapId + " NavMesh";
            BuildMilliseconds = timer.Elapsed.TotalMilliseconds;
            foreach (var mesh in meshes) DestroyOwned(mesh);
            meshes.Clear(); sources.Clear();
            lifetime = living.AddLast(this);
            while (living.Count > 8) living.First.Value.Dispose();
        }

        public UnityNavMeshWorld(MapDefinition map, PrebakedNavigationCatalog catalog, float radius = .5f, SquadRoutingObstacles traffic = null, Action<string, double> observer = null)
        {
            catalog.Validate(map, radius, "land");
            if(map.worldGrid!=null) worldCatalog=catalog;
            this.map = map;
            this.radius = radius;
            this.traffic = traffic;
            ownsData = false;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var replacements = traffic != null && traffic.Bodies.Count > 0
                ? PrebakedTrafficRegions.Build(map, catalog, traffic, radius, RebuiltRegionIds)
                : new Dictionary<int, NavMeshData>();
            ownedRegionData.AddRange(replacements.Values);
            var selected = catalog.data.Select((item, index) => replacements.TryGetValue(index, out var replacement) ? replacement : item).ToArray();
            data = selected[0];
            upperData.AddRange(selected.Skip(1));
            observer?.Invoke("prepare-data", timer.Elapsed.TotalMilliseconds);
            var phaseTimer = System.Diagnostics.Stopwatch.StartNew();
            regionLinks.AddRange(PrebakedTrafficRegions.Links(map, catalog, traffic, radius));
            // A surface is stored by its centre and can span two regions. Keep those
            // owners active even for queries approaching the seam from the other side.
            // A self-contained town needs no registrations for remote local queries.
            foreach (var region in catalog.regions)
            {
                if (region.dataCount <= 1) continue;
                foreach (var id in region.surfaceIds)
                {
                    if (id == "ground") continue;
                    var surface = map.surfaces.Find(s => s.surfaceId == id);
                    if (surface == null) continue;
                    Rect bounds = MapCompiler.PolygonBounds(surface.walkPolygonUV);
                    Vector2 inset = Vector2.one * (radius + 1);
                    if (!region.boundsUV.Contains(bounds.min - inset) || !region.boundsUV.Contains(bounds.max + inset))
                    {
                        sharedSurfaceRegions.Add(region.firstData);
                        break;
                    }
                }
            }
            observer?.Invoke("prepare-region-links", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            IndexSurfaces();
            observer?.Invoke("prepare-surface-index", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            IndexContourDirections();
            observer?.Invoke("prepare-contours", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            PrepareSurfaceLinks();
            observer?.Invoke("prepare-surface-links", phaseTimer.Elapsed.TotalMilliseconds);
            if (RebuiltRegionIds.Count > 0) BuildMilliseconds = timer.Elapsed.TotalMilliseconds;
        }

        private void IndexSurfaces()
        {
            foreach (var surface in map.surfaces)
            {
                var bounds = MapCompiler.PolygonBounds(surface.walkPolygonUV);
                if (surface.surfaceId == "ground") groundSurface = surface;
                else nonGroundBounds.Add(bounds);
                for (int u = Mathf.FloorToInt(bounds.xMin / 16); u <= Mathf.FloorToInt(bounds.xMax / 16); u++)
                    for (int v = Mathf.FloorToInt(bounds.yMin / 16); v <= Mathf.FloorToInt(bounds.yMax / 16); v++)
                    {
                        var key = new Vector2Int(u, v);
                        if (!surfaceTiles.TryGetValue(key, out var bucket)) surfaceTiles[key] = bucket = new List<NavigationSurface>();
                        bucket.Add(surface);
                    }
            }
        }

        private void IndexContourDirections()
        {
            bool HasDirection(List<Vector2> directions, Vector2 normal)
            {
                for (int i = 0; i < directions.Count; i++)
                    if (Vector2.Dot(directions[i], normal) > .9999f) return true;
                return false;
            }
            void AddNormals(List<Vector2> directions, IReadOnlyList<Vector2> polygon)
            {
                for (int n = 0; n < polygon.Count; n++)
                {
                    Vector2 tangent = (polygon[(n + 1) % polygon.Count] - polygon[n]).normalized;
                    Vector2 normal = new(-tangent.y, tangent.x);
                    if (!HasDirection(directions, normal)) directions.Add(normal);
                    if (!HasDirection(directions, -normal)) directions.Add(-normal);
                }
            }
            foreach (NavigationSurface surface in map.surfaces)
            {
                var directions = new List<Vector2> { Vector2.up, Vector2.down, Vector2.left, Vector2.right,
                    new Vector2(1,1).normalized, new Vector2(-1,1).normalized, new Vector2(1,-1).normalized, new Vector2(-1,-1).normalized };
                AddNormals(directions, surface.walkPolygonUV);
                contourDirections.Add(surface.surfaceId, directions);
            }
            foreach (ObstacleDefinition obstacle in map.obstacles)
                if (!obstacle.obstacleId.StartsWith("water:", StringComparison.Ordinal))
                    foreach (string surfaceId in obstacle.surfaceIds)
                        if (contourDirections.TryGetValue(surfaceId, out var directions)) AddNormals(directions, obstacle.polygonUV);
        }

        private void PrepareSurfaceLinks()
        {
            foreach (var connector in map.connectors.Where(c => c.width >= radius * 2))
            {
                var a = map.surfaces.Single(s => s.surfaceId == connector.fromSurfaceId);
                var b = map.surfaces.Single(s => s.surfaceId == connector.toSurfaceId);
                Vector3 insideA = Inside(a, connector.entryUVH);
                Vector3 insideB = Inside(b, connector.exitUVH);
                if (a.surfaceId == "ground") { insideA = connector.entryUVH * 2 - insideB; insideA.z = a.heightModel.At(insideA); }
                if (b.surfaceId == "ground") { insideB = connector.exitUVH * 2 - insideA; insideB.z = b.heightModel.At(insideB); }
                foreach (Vector3 landingA in a.surfaceId == "ground" ? GroundLandings(insideA, connector.entryUVH) : new[] { insideA })
                    foreach (Vector3 landingB in b.surfaceId == "ground" ? GroundLandings(insideB, connector.exitUVH) : new[] { insideB })
                    {
                        bool adjusted = landingA != insideA || landingB != insideB;
                        if (adjusted) adjustedGroundPortals.Add(connector.connectorId);
                        surfaceLinks.Add((connector, new NavMeshLinkData { startPosition = ToNative(landingA), endPosition = ToNative(landingB), width = adjusted ? .01f : Mathf.Max(.01f, connector.width - radius * 2), bidirectional = connector.bidirectional, agentTypeID = 0, area = 0, costModifier = 1 }));
                    }
            }
        }

        private IEnumerable<Vector3> GroundLandings(Vector3 point, Vector3 portal)
        {
            yield return point;
            // A real gate/stair portal may meet a regional erosion strip. Connect its
            // ground end to both adjacent faces; annotation and exact sweeps still
            // require crossing the original logical portal at the permitted width.
            foreach (NavMeshLinkData link in regionLinks)
            {
                Vector3 from = FromNative(link.startPosition), to = FromNative(link.endPosition);
                Vector2 normal = ((Vector2)(to - from)).normalized;
                Vector2 tangent = new(-normal.y, normal.x);
                Vector2 delta = point - (from + to) * .5f;
                if (Mathf.Abs(Vector2.Dot(delta, normal)) > radius + .25f || Mathf.Abs(Vector2.Dot(delta, tangent)) > link.width * .5f) continue;
                yield return point + (Vector3)(normal * (radius + .25f));
                yield return point - (Vector3)(normal * (radius + .25f));
            }
            // A wall can clip the entire native seam at the foot of a portal. Its ground
            // landing then lies in an eroded sliver. Continue straight across the seam
            // only on clear terrain, using the same gate-controlled surface link.
            if (!worldCatalog) yield break;
            Vector2 outward = ((Vector2)(point - portal)).normalized;
            foreach (var seam in worldCatalog.regionLinks)
            {
                Vector2 normal = ((Vector2)(seam.toUVH - seam.fromUVH)).normalized;
                if (Mathf.Abs(Vector2.Dot(normal, outward)) < .999f) continue;
                Vector2 offset = (seam.toUVH + seam.fromUVH) * .5f - point;
                float distance = Vector2.Dot(offset, outward);
                if (distance < 0 || distance > radius + .25f ||
                    Mathf.Abs(Vector2.Dot(offset, Vector2.Perpendicular(normal))) + radius > seam.width * .5f) continue;
                Vector3 landing = point + (Vector3)(outward * (distance + radius + .25f));
                if (!ClearLanding(point, landing)) continue;
                portalSeams.Add((point, landing));
                yield return landing;
            }
        }

        private bool ClearLanding(Vector3 point, Vector3 landing)
        {
            if (map.obstacles.Any(o => o.surfaceIds.Contains("ground") &&
                NavGeometry.CapsuleIntersectsPolygon(point, landing, radius, o.polygonUV))) return false;
            return traffic == null || !traffic.Bodies.Any(body => Mathf.Abs(body.position.z - point.z) <= .5f &&
                NavGeometry.PointSegmentDistance(body.position, point, landing) < body.radius + radius);
        }

        public Vector3[] FindCorners(Vector3 start, Vector3 goal, MapState state, string startSurface = "ground", string goalSurface = "ground", string profileId = "infantry")
        {
            if(worldCatalog)
            {
                var area=Rect.MinMaxRect(Mathf.Min(start.x,goal.x)-16,Mathf.Min(start.y,goal.y)-16,
                    Mathf.Max(start.x,goal.x)+16,Mathf.Max(start.y,goal.y)+16);
                var nearby=Query(start,goal,state,startSurface,goalSurface,profileId,area);
                if(nearby.Length!=0) return nearby;
            }
            return Query(start,goal,state,startSurface,goalSurface,profileId,null);
        }

        private Vector3[] Query(Vector3 start,Vector3 goal,MapState state,string startSurface,string goalSurface,
            string profileId,Rect? area)
        {
            var instances = ActivateData(area);
            var links = new List<NavMeshLinkInstance>();
            try
            {
                foreach (var link in surfaceLinks)
                    if (link.definition.allowedProfiles.Contains(profileId) && (string.IsNullOrEmpty(link.definition.gateId) || state.gates.TryGetValue(link.definition.gateId, out var gate) && gate.status != GateStatus.Closed))
                        links.Add(NavMesh.AddLink(link.data));
                foreach (NavMeshLinkData link in regionLinks)
                {
                    if(area.HasValue)
                    {
                        Vector2 point=FromNative(link.startPosition);
                        if((Vector2.Max(area.Value.min,Vector2.Min(point,area.Value.max))-point).sqrMagnitude>
                            link.width*link.width*.25f) continue;
                    }
                    links.Add(NavMesh.AddLink(link));
                }
                var filter = new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
                filter.SetAreaCost(0, 1 / .65f);
                filter.SetAreaCost(3, 1);
                filter.SetAreaCost(4, .85f / .65f);
                var starts = EndpointSamples(start, startSurface, state, profileId, filter);
                var goals = EndpointSamples(goal, goalSurface, state, profileId, filter);
                if (starts.Count == 0 || goals.Count == 0) { LastQueryStatus = "endpoint not sampled"; return Array.Empty<Vector3>(); }
                Vector3[] best = null;
                float bestLength = float.PositiveInfinity;
                LastQueryStatus = "PathPartial";
                foreach (var a in starts)
                    foreach (var b in goals)
                    {
                        var path = new NavMeshPath();
                        Vector3[] nativeCorners;
                        if (NavMesh.CalculatePath(a, b, filter, path) && path.status == NavMeshPathStatus.PathComplete)
                            nativeCorners = path.corners;
                        else
                        {
                            nativeCorners = UnityExpandedPathQuery.FindComplete(a, b, filter, out string detail);
                            if (nativeCorners == null) { LastQueryStatus = "PathPartial (" + detail + ")"; continue; }
                        }
                        var points = new List<Vector3> { start };
                        points.AddRange(nativeCorners.Select(FromNative));
                        points.Add(goal);
                        float length = 0;
                        for (int i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
                        if (length >= bestLength) continue;
                        best = points.ToArray(); bestLength = length;
                    }
                if (best != null) LastQueryStatus = "PathComplete";
                return best ?? Array.Empty<Vector3>();
            }
            finally
            {
                foreach (var link in links) link.Remove();
                foreach (var instance in instances) instance.Remove();
            }
        }

        private List<NavMeshDataInstance> ActivateData(Rect? area=null)
        {
            if(area.HasValue && worldCatalog)
            {
                var subset=new List<NavMeshDataInstance>();
                foreach(var region in worldCatalog.regions)
                {
                    if(!area.Value.Overlaps(region.boundsUV) && !sharedSurfaceRegions.Contains(region.firstData)) continue;
                    for(int i=region.firstData;i<region.firstData+region.dataCount;i++)
                        subset.Add(NavMesh.AddNavMeshData(i==0 ? data : upperData[i-1]));
                }
                Registrations+=subset.Count;
                return subset;
            }
            Registrations += upperData.Count + 1;
            var instances = new List<NavMeshDataInstance> { NavMesh.AddNavMeshData(data) };
            foreach (var surface in upperData) instances.Add(NavMesh.AddNavMeshData(surface));
            return instances;
        }

        private List<Vector3> EndpointSamples(Vector3 point, string surfaceId, MapState state, string profileId, NavMeshQueryFilter filter)
        {
            var samples = new List<Vector3>();
            var surface = map.surfaces.Single(s => s.surfaceId == surfaceId);
            void Sample(Vector3 candidate)
            {
                if (!NavMesh.SamplePosition(ToNative(candidate), out var hit, .35f, filter)) return;
                var logical = FromNative(hit.position);
                if (!NavGeometry.Contains(surface.walkPolygonUV, logical) || Mathf.Abs(surface.heightModel.At(logical) - logical.z) > .15f) return;
                samples.Add(hit.position);
            }
            Sample(point);
            // After a deferred close the squad may already be on ground, but on a
            // disconnected strip. Also try its clear ground-side landing. Never enter
            // the passage or change the gate state to obtain an endpoint sample.
            if (surfaceId == "ground")
                foreach (var seam in portalSeams)
                    if (NavGeometry.PointSegmentDistance(point, seam.approach, seam.landing) <= radius &&
                        Vector3.Distance(point, seam.landing) > .1f && ClearLanding(point, seam.landing))
                        Sample(seam.landing);
            if (samples.Count == 0)
                foreach (var connector in map.connectors)
                {
                    bool from = connector.fromSurfaceId == surfaceId;
                    if (!from && connector.toSurfaceId != surfaceId) continue;
                    if (!connector.allowedProfiles.Contains(profileId) || connector.width < radius * 2) continue;
                    if (!string.IsNullOrEmpty(connector.gateId) && (!state.gates.TryGetValue(connector.gateId, out var gate) || gate.status == GateStatus.Closed)) continue;
                    var portal = from ? connector.entryUVH : connector.exitUVH;
                    if (Vector3.Distance(portal, point) < radius + .5f)
                        Sample(Inside(surface, portal));
                    else if (surface.role == SurfaceRole.GatePassage)
                    {
                        // A wide gate can be entered well away from its centre. Sample
                        // the agent's lane on the inset edge, not only the centreline.
                        Vector3 inset = Inside(surface, portal);
                        Vector2 tangent = Vector2.Perpendicular(((Vector2)(inset - portal)).normalized);
                        float side = Mathf.Clamp(Vector2.Dot(point - portal, tangent),
                            radius - connector.width * .5f, connector.width * .5f - radius);
                        Vector3 shift = (Vector3)(tangent * side);
                        if (Vector3.Distance(point, portal + shift) < radius + .5f) Sample(inset + shift);
                    }
                }
            if (samples.Count == 0 && surfaceId == "ground")
                foreach (NavMeshLinkData link in regionLinks)
                {
                    Vector3 from = FromNative(link.startPosition), to = FromNative(link.endPosition);
                    if (Mathf.Abs(point.z - from.z) > .15f) continue;
                    Vector2 normal = ((Vector2)(to - from)).normalized;
                    Vector2 tangent = new(-normal.y, normal.x);
                    Vector2 delta = point - from;
                    float lateral = Mathf.Clamp(Vector2.Dot(delta, tangent), -link.width * .5f, link.width * .5f);
                    Vector3 shift = (Vector3)(tangent * lateral);
                    if (NavGeometry.PointSegmentDistance(point, from + shift, to + shift) > radius + .5f) continue;
                    Sample(from + shift);
                    Sample(to + shift);
                }
            return samples;
        }

        public List<PathWaypoint> WalkablePoints(NavigationDomain domain, NavigationAgentProfile profile)
        {
            var instances = ActivateData();
            try
            {
                var geometry = NavMesh.CalculateTriangulation();
                var points = new List<PathWaypoint>();
                var seen = new HashSet<string>();
                for (int i = 0; i < geometry.indices.Length; i += 3)
                {
                    Vector3 point = FromNative((geometry.vertices[geometry.indices[i]] + geometry.vertices[geometry.indices[i + 1]] + geometry.vertices[geometry.indices[i + 2]]) / 3);
                    var key = new Vector2Int(Mathf.FloorToInt(point.x / 16), Mathf.FloorToInt(point.y / 16));
                    if (!surfaceTiles.TryGetValue(key, out var candidates)) continue;
                    foreach (var surface in candidates)
                    {
                        if (Mathf.Abs(surface.heightModel.At(point) - point.z) > .15f) continue;
                        Vector3 snapped = new(point.x, point.y, surface.heightModel.At(point));
                        if (!domain.CanWalk(surface.surfaceId, snapped, profile) || !seen.Add(SurfaceNavigator.PointKey(snapped, surface.surfaceId))) continue;
                        points.Add(new PathWaypoint { uvh = snapped, surfaceId = surface.surfaceId });
                    }
                }
                return points;
            }
            finally { foreach (var instance in instances) instance.Remove(); }
        }

        public PathResult FindRoute(Vector3 start, string startSurface, Vector3 goal, string goalSurface, MapState state, NavigationDomain domain, NavigationAgentProfile profile)
        {
            var phaseTimer = System.Diagnostics.Stopwatch.StartNew();
            var result = new PathResult { mapId = map.mapId, sourceHash = map.sourceHash, worldRevision = map.worldRevision, navRevision = state.navRevision, status = PathStatus.UNREACHABLE };
            Vector3[] corners = FindCorners(start, goal, state, startSurface, goalSurface, profile.profileId);
            QueryTimingObserver?.Invoke("native-corners", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            if (corners.Length == 0) { result.reason = "Unity NavMesh: " + LastQueryStatus; return result; }
            result.waypoints.Add(new PathWaypoint { uvh = start, surfaceId = startSurface });
            Vector3 previous = start;
            string surface = startSurface;
            var ownershipProfile = new NavigationAgentProfile { profileId = profile.profileId, movementMedium = profile.movementMedium, radius = .001f };
            if (map.surfaces.Count == 1 && startSurface == goalSurface && map.surfaces[0].surfaceId == startSurface)
            {
                // With one authored surface there is no ownership transition to discover.
                // Every retained native segment is still checked by exact capsule clearance below.
                NavigationSurface only = map.surfaces[0];
                foreach (Vector3 corner in corners)
                    result.waypoints.Add(new PathWaypoint { uvh = new Vector3(corner.x, corner.y, only.heightModel.At(corner)), surfaceId = startSurface });
            }
            else
            {
                for (int segment = 0; segment < corners.Length - 1; segment++)
                {
                    Vector3 a = segment == 0 ? start : corners[segment];
                    Vector3 b = segment == corners.Length - 2 ? goal : corners[segment + 1];
                    // Outside every upper-surface footprint, ownership cannot change.
                    // Preserve the native bend and validate the whole skipped segment
                    // with the same exact capsule test below instead of labelling it
                    // every quarter cell across kilometres of open ground.
                    if (surface == "ground" && (segment < corners.Length - 2 || goalSurface == "ground") && IsGroundOnlySegment(a, b))
                    {
                        b.z = groundSurface.heightModel.At(b);
                        result.waypoints.Add(new PathWaypoint { uvh = b, surfaceId = surface });
                        previous = b;
                        continue;
                    }
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / .25f));
                    for (int step = 1; step <= steps; step++)
                    {
                        Vector3 point = Vector3.Lerp(a, b, step / (float)steps);
                        NavigationSurface selected = null;
                        float error = float.PositiveInfinity;
                        var key = new Vector2Int(Mathf.FloorToInt(point.x / 16), Mathf.FloorToInt(point.y / 16));
                        if (!surfaceTiles.TryGetValue(key, out var candidates)) { result.reason = "NavMesh outside authored surface tiles"; return result; }
                        foreach (var candidate in candidates)
                        {
                            if (!NavGeometry.Contains(candidate.walkPolygonUV, point)) continue;
                            float candidateError = Mathf.Abs(candidate.heightModel.At(point) - point.z);
                            if (candidateError > .85f || candidateError >= error) continue;
                            var snapped = new Vector3(point.x, point.y, candidate.heightModel.At(point));
                            if (!domain.CanWalk(candidate.surfaceId, snapped, ownershipProfile)) continue;
                            selected = candidate; error = candidateError;
                        }
                        if (segment == corners.Length - 2 && step == steps)
                            selected = map.surfaces.Single(s => s.surfaceId == goalSurface);
                        if (selected == null) { result.reason = "NavMesh corner outside the logical footprint at " + point; return result; }
                        point.z = selected.heightModel.At(point);
                        if (selected.surfaceId != surface)
                        {
                            if (!Transition(previous, point, surface, selected.surfaceId, domain, profile, out var connector, out var crossing))
                            { result.reason = "NavMesh surface transition has no permitted portal: " + surface + " -> " + selected.surfaceId; return result; }
                            var oldSurface = map.surfaces.Single(s => s.surfaceId == surface);
                            Vector3 before = Inside(oldSurface, crossing, radius + .1f), after = Inside(selected, crossing, radius + .1f);
                            if (oldSurface.role == SurfaceRole.Ground) { before = crossing * 2 - after; before.z = oldSurface.heightModel.At(before); }
                            if (selected.role == SurfaceRole.Ground) { after = crossing * 2 - before; after.z = selected.heightModel.At(after); }
                            while (result.waypoints.Count > 1 && result.waypoints[result.waypoints.Count - 1].surfaceId == surface && Vector2.Distance(result.waypoints[result.waypoints.Count - 1].uvh, crossing) < radius + .25f)
                                result.waypoints.RemoveAt(result.waypoints.Count - 1);
                            result.waypoints.Add(new PathWaypoint { uvh = before, surfaceId = surface });
                            result.waypoints.Add(new PathWaypoint { uvh = crossing, surfaceId = surface });
                            result.waypoints.Add(new PathWaypoint { uvh = crossing, surfaceId = selected.surfaceId, connectorId = connector.connectorId });
                            result.waypoints.Add(new PathWaypoint { uvh = after, surfaceId = selected.surfaceId });
                            surface = selected.surfaceId;
                        }
                        // Retain native bends and surface crossings; straight samples are only for labelling.
                        if (step == steps) result.waypoints.Add(new PathWaypoint { uvh = point, surfaceId = surface });
                        previous = point;
                    }
                }
            }
            QueryTimingObserver?.Invoke("surface-labels", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            FitContourCorners(result.waypoints, domain, profile);
            QueryTimingObserver?.Invoke("contour-fit", phaseTimer.Elapsed.TotalMilliseconds);
            phaseTimer.Restart();
            for (int i = 1; i < result.waypoints.Count; i++)
            {
                var a = result.waypoints[i - 1]; var b = result.waypoints[i];
                if (a.surfaceId == b.surfaceId && !domain.CanSweep(a.surfaceId, a.uvh, b.uvh, profile))
                { result.reason = "NavMesh route failed logical body clearance on " + a.surfaceId + " at " + a.uvh + " -> " + b.uvh; return result; }
            }
            result.status = PathStatus.Success;
            QueryTimingObserver?.Invoke("final-clearance", phaseTimer.Elapsed.TotalMilliseconds);
            return result;
        }

        private bool IsGroundOnlySegment(Vector3 a, Vector3 b)
        {
            if (groundSurface == null || Mathf.Abs(a.z - groundSurface.heightModel.At(a)) > .0001f || Mathf.Abs(b.z - groundSurface.heightModel.At(b)) > .0001f) return false;
            Rect bounds = Rect.MinMaxRect(Mathf.Min(a.x, b.x) - .001f, Mathf.Min(a.y, b.y) - .001f,
                Mathf.Max(a.x, b.x) + .001f, Mathf.Max(a.y, b.y) + .001f);
            foreach (Rect upper in nonGroundBounds)
                if (bounds.Overlaps(upper)) return false;
            return true;
        }

        private void FitContourCorners(List<PathWaypoint> points, NavigationDomain domain, NavigationAgentProfile profile)
        {
            bool Fixed(int i) => i == 0 || i == points.Count - 1 || points[i - 1].surfaceId != points[i].surfaceId || points[i + 1].surfaceId != points[i].surfaceId;
            bool Edge(int a, int b) => (points[a].surfaceId != points[b].surfaceId || domain.CanSweep(points[a].surfaceId, points[a].uvh, points[b].uvh, profile)) &&
                (traffic == null || traffic.CanSweep(points[a].uvh, points[b].uvh, profile.radius));
            bool Project(int i, bool edges)
            {
                if (Fixed(i)) return false;
                var point = points[i];
                var surface = map.surfaces.Single(s => s.surfaceId == point.surfaceId);
                var directions = contourDirections[point.surfaceId];
                Vector3 original = point.uvh;
                foreach (float distance in new[] { .005f, .01f, .02f, .04f, .08f, .16f })
                    foreach (var direction in directions)
                    {
                        Vector3 candidate = original + (Vector3)(direction * distance);
                        candidate.z = surface.heightModel.At(candidate);
                        if (!domain.CanWalk(surface.surfaceId, candidate, profile)) continue;
                        if (traffic != null && !traffic.CanSweep(candidate, candidate, profile.radius)) continue;
                        point.uvh = candidate;
                        if (!edges || Edge(i - 1, i) && Edge(i, i + 1)) return true;
                    }
                point.uvh = original;
                return false;
            }
            // Local projection only: preserve the engine's route and portal sequence.
            // Rasterised contour vertices may be a few millimetres outside an exact capsule.
            for (int i = 1; i < points.Count - 1; i++)
                if (!domain.CanWalk(points[i].surfaceId, points[i].uvh, profile) || traffic != null && !traffic.CanSweep(points[i].uvh, points[i].uvh, profile.radius)) Project(i, false);
            for (int pass = 0; pass < 3; pass++)
                for (int i = 1; i < points.Count; i++)
                    if (!Edge(i - 1, i)) { if (!Project(i, true)) Project(i - 1, true); }
            // A raster contour may cut the round clearance corner between two valid vertices.
            // Fit one local bend without changing the native corridor or portal sequence.
            for (int i = 1; i < points.Count; i++)
            {
                if (Edge(i - 1, i) || points[i - 1].surfaceId != points[i].surfaceId) continue;
                var a = points[i - 1];
                var b = points[i];
                // Diagonal terrain edges can graze several successive cliff corners.
                // A single midpoint displacement leaves the two ends grazing. Keep
                // both native endpoints and allow each end to clear its own corner.
                if (worldCatalog && a.surfaceId=="ground" &&
                    TryOffsetGroundEdge(points,i,domain,profile))
                {
                    i += 2;
                    continue;
                }
                Vector3 middle = (a.uvh + b.uvh) * .5f;
                bool fitted = false;
                foreach (float distance in new[] { .01f, .02f, .04f, .08f, .16f, .32f })
                {
                    for (int direction = 0; direction < 16; direction++)
                    {
                        float angle = direction * Mathf.PI / 8;
                        Vector3 candidate = middle + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * distance;
                        if (!domain.CanWalk(a.surfaceId, candidate, profile) ||
                            !domain.CanSweep(a.surfaceId, a.uvh, candidate, profile) ||
                            !domain.CanSweep(a.surfaceId, candidate, b.uvh, profile) ||
                            traffic != null && (!traffic.CanSweep(a.uvh, candidate, profile.radius) || !traffic.CanSweep(candidate, b.uvh, profile.radius))) continue;
                        points.Insert(i, new PathWaypoint { uvh = candidate, surfaceId = a.surfaceId });
                        fitted = true;
                        break;
                    }
                    if (fitted) break;
                }
                if (fitted) i++;
            }
        }

        private bool TryOffsetGroundEdge(List<PathWaypoint> points, int index, NavigationDomain domain, NavigationAgentProfile profile)
        {
            Vector3 a = points[index-1].uvh, b = points[index].uvh;
            Vector2 delta = b-a;
            if (delta.sqrMagnitude<.01f) return false;
            Vector3 normal = Vector2.Perpendicular(delta.normalized);
            bool Fits(Vector3 from, Vector3 to) => domain.CanSweep("ground",from,to,profile) &&
                (traffic==null || traffic.CanSweep(from,to,profile.radius));
            bool Bend(float startShift, float endShift, float from=0, float to=1)
            {
                Vector3 left = Vector3.Lerp(a,b,from)+normal*startShift;
                Vector3 right = Vector3.Lerp(a,b,to)+normal*endShift;
                if (!Fits(a,left) || !Fits(right,b) || !Fits(left,right)) return false;
                points.Insert(index,new PathWaypoint { uvh=left, surfaceId="ground" });
                points.Insert(index+1,new PathWaypoint { uvh=right, surfaceId="ground" });
                return true;
            }
            for (float distance=.01f; distance<=.32f; distance*=2)
            for (int sign=-1; sign<=1; sign+=2)
            {
                float shift = distance*sign;
                if (Bend(shift,shift) || Bend(shift,-shift)) return true;
                // Leave a native endpoint tangent to a cliff in place, and bend
                // before reaching it when there is no room to move sideways there.
                if (Bend(shift,-shift,0,.75f) || Bend(shift,-shift,.25f,1)) return true;
                // Offset asymmetrically for an S-bend with an off-centre pinch.
                if (distance>=.04f && (Bend(shift*.25f,-shift) || Bend(shift,-shift*.25f))) return true;
                if (distance>=.16f && (Bend(shift*.0625f,-shift) || Bend(shift,-shift*.0625f))) return true;
            }
            return false;
        }

        private bool Transition(Vector3 a, Vector3 b, string from, string to, NavigationDomain domain, NavigationAgentProfile profile, out ConnectorDefinition found, out Vector3 crossing)
        {
            foreach (var connector in map.connectors)
            {
                bool forward = connector.fromSurfaceId == from && connector.toSurfaceId == to;
                if (!forward && !(connector.bidirectional && connector.toSurfaceId == from && connector.fromSurfaceId == to)) continue;
                if (!domain.ConnectorOpen(connector, profile)) continue;
                Vector3 portal = forward ? connector.entryUVH : connector.exitUVH;
                var boundary = map.surfaces.Single(s => s.surfaceId == (from == "ground" ? to : from));
                float nearest = float.PositiveInfinity;
                Vector2 normal = Vector2.zero;
                for (int edge = 0; edge < boundary.walkPolygonUV.Count; edge++)
                {
                    Vector2 p = boundary.walkPolygonUV[edge], q = boundary.walkPolygonUV[(edge + 1) % boundary.walkPolygonUV.Count];
                    float distance = NavGeometry.PointSegmentDistance(portal, p, q);
                    if (distance < nearest) { nearest = distance; Vector2 direction = (q - p).normalized; normal = new Vector2(-direction.y, direction.x); }
                }
                float denominator = Vector2.Dot((Vector2)(b - a), normal);
                if (Mathf.Abs(denominator) < .000001f) continue;
                float t = Vector2.Dot((Vector2)(portal - a), normal) / denominator;
                if (t < -.01f || t > 1.01f) continue;
                Vector3 point = Vector3.Lerp(a, b, Mathf.Clamp01(t));
                float available = Mathf.Max(0, connector.width * .5f - profile.radius);
                if (Vector2.Distance(point, portal) > available + .02f)
                {
                    if (!adjustedGroundPortals.Contains(connector.connectorId) || Vector2.Distance(point, portal) > available + radius + .3f) continue;
                    Vector2 lateral = (Vector2)(point - portal) - normal * Vector2.Dot(point - portal, normal);
                    point = portal + (Vector3)Vector2.ClampMagnitude(lateral, available * .8f);
                }
                point.z = boundary.heightModel.At(point);
                found = connector; crossing = point; return true;
            }
            found = null; crossing = default; return false;
        }

        private Vector3 Inside(NavigationSurface surface, Vector3 portal, float inset = -1)
        {
            Vector2 center = MapCompiler.PolygonBounds(surface.walkPolygonUV).center;
            Vector2 direction = Vector2.zero;
            float nearest = float.PositiveInfinity;
            for (int edge = 0; edge < surface.walkPolygonUV.Count; edge++)
            {
                Vector2 a = surface.walkPolygonUV[edge], b = surface.walkPolygonUV[(edge + 1) % surface.walkPolygonUV.Count];
                float distance = NavGeometry.PointSegmentDistance(portal, a, b);
                if (distance >= nearest) continue;
                nearest = distance;
                Vector2 tangent = (b - a).normalized;
                direction = new Vector2(-tangent.y, tangent.x);
                if (Vector2.Dot(center - (Vector2)portal, direction) < 0) direction = -direction;
            }
            float depth = surface.walkPolygonUV.Max(p => Vector2.Dot(p - (Vector2)portal, direction));
            Vector2 point = (Vector2)portal + direction * Mathf.Min(inset < 0 ? radius + .25f : inset, depth * .5f);
            return new Vector3(point.x, point.y, surface.heightModel.At(point));
        }

        private void Modifier(Rect bounds, float floor, float height) => sources.Add(new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.ModifierBox, area = 1,
            size = new Vector3(bounds.width, height + .2f, bounds.height),
            transform = Matrix4x4.TRS(new Vector3(bounds.center.x, floor + height * .5f, bounds.center.y), Quaternion.identity, Vector3.one)
        });

        private static void AddTraffic(List<NavMeshBuildSource> input, NavigationSurface surface, SquadRoutingObstacles traffic)
        {
            if (traffic == null) return;
            var bounds = MapCompiler.PolygonBounds(surface.walkPolygonUV);
            foreach (var body in traffic.Bodies)
            {
                if (Mathf.Abs(surface.heightModel.At(body.position) - body.position.z) > .5f) continue;
                var box = new Rect(body.position.x - body.radius, body.position.y - body.radius, body.radius * 2, body.radius * 2);
                if (!bounds.Overlaps(box)) continue;
                input.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.ModifierBox, area = 1,
                    size = new Vector3(body.radius * 2 + .16f, 2, body.radius * 2 + .16f),
                    transform = Matrix4x4.TRS(ToNative(body.position), Quaternion.identity, Vector3.one) });
            }
        }

        private void Box(Rect bounds, float floor, float height, int area) => sources.Add(new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box, area = area,
            size = new Vector3(bounds.width, height, bounds.height),
            transform = Matrix4x4.TRS(new Vector3(bounds.center.x, floor + height * .5f, bounds.center.y), Quaternion.identity, Vector3.one)
        });

        private static void Quad(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = vertices.Count;
            vertices.Add(ToNative(a)); vertices.Add(ToNative(b)); vertices.Add(ToNative(c)); vertices.Add(ToNative(d));
            triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
            triangles.Add(i); triangles.Add(i + 3); triangles.Add(i + 2);
        }

        private void AddMesh(List<Vector3> vertices, List<int> triangles, int area)
        {
            var mesh = new Mesh { name = "NavMesh bake geometry", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateBounds();
            meshes.Add(mesh);
            sources.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Mesh, sourceObject = mesh, transform = Matrix4x4.identity, area = area });
        }

        public void Dispose()
        {
            if (lifetime != null) { living.Remove(lifetime); lifetime = null; }
            if (ownsData)
            {
                if (data != null) DestroyOwned(data);
                foreach (var surface in upperData)
                    if (--upperOwners[surface] == 0)
                    {
                        upperOwners.Remove(surface);
                        DestroyOwned(surface);
                    }
            }
            upperData.Clear();
            foreach (NavMeshData region in ownedRegionData) DestroyOwned(region);
            ownedRegionData.Clear();
            foreach (var mesh in meshes) if (mesh != null) DestroyOwned(mesh);
            meshes.Clear(); data = null;
        }

        private static void DestroyOwned(Object value)
        {
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ReleaseAllGeneratedNavigation()
        {
            while (living.Count > 0) living.First.Value.Dispose();
        }
    }
}
