using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    // The same exact capsule test serves graph construction, endpoint attachment and preview.
    // Portal patches remove only the shared opening from the union's exterior boundary.
    public sealed class NavigationDomain
    {
        private readonly MapDefinition map;
        private readonly MapState state;
        private readonly Dictionary<string, NavigationSurface> surfaces = new();
        private readonly TerrainCellIndex cells;
        private readonly Dictionary<string, List<Blocker>> blockers = new();
        private readonly Dictionary<(string surface, int u, int v), List<Blocker>> blockerTiles = new();
        private const int BlockerTileSize = 16;
        private readonly Dictionary<string, ModuleInstance> gates = new();
        private readonly Dictionary<string, List<ConnectorDefinition>> connections = new();
        private readonly Func<GeometryBatch> geometryBatch;
        private GeometryQueries activeQueries;
        internal sealed class GeometryQueries
        {
            internal readonly Dictionary<(string surface, Vector2 point, string profile, string medium, float radius, bool strict), bool> points = new();
            internal readonly Dictionary<(string surface, Vector2 from, Vector2 to, string profile, string medium, float radius), bool> sweeps = new();
            internal GeometryBatch owner;
        }

        // One synchronous planning transaction, shared by read-only future
        // worlds with exactly the same compiled geometry and gate state.
        internal sealed class GeometryBatch
        {
            private const int MaximumEntries = 32768;
            private Dictionary<NavigationDomain, Snapshot> snapshots = new();
            private Dictionary<(MapDefinition map, string source, int world, int compiler, int nav, string gates), GeometryQueries> results = new();
            internal long coreHits, coreMisses, sweepHits, sweepMisses;
            internal int storedEntries;
            internal bool CanStore => storedEntries < MaximumEntries;

            private sealed class Snapshot
            {
                internal string source;
                internal int world, compiler, nav;
                internal (string id, GateState state, GateStatus status, bool pending)[] gates;
                internal GeometryQueries queries;
                internal bool Matches(NavigationDomain domain)
                {
                    if (source != domain.map.sourceHash || world != domain.map.worldRevision || compiler != domain.map.compilerVersion || nav != domain.state.navRevision || gates.Length != domain.state.gates.Count)
                        return false;
                    foreach (var gate in gates)
                        if (!domain.state.gates.TryGetValue(gate.id, out var current) || !ReferenceEquals(current, gate.state) || current.status != gate.status || current.pendingClose != gate.pending)
                            return false;
                    return true;
                }
            }

            internal GeometryQueries Get(NavigationDomain domain)
            {
                if (snapshots.TryGetValue(domain, out var prior) && prior.Matches(domain))
                    return prior.queries;
                var snapshot = new Snapshot
                {
                    source = domain.map.sourceHash,
                    world = domain.map.worldRevision,
                    compiler = domain.map.compilerVersion,
                    nav = domain.state.navRevision,
                    gates = domain.state.gates.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value, x.Value.status, x.Value.pendingClose)).ToArray()
                };
                var signature = new StringBuilder();
                foreach (var gate in snapshot.gates)
                    signature.Append(gate.id.Length).Append(':').Append(gate.id).Append('=').Append((int)gate.status).Append(gate.pending ? '1' : '0').Append(';');
                var key = (domain.map, snapshot.source, snapshot.world, snapshot.compiler, snapshot.nav, signature.ToString());
                if (!results.TryGetValue(key, out var queries))
                {
                    queries = new GeometryQueries
                    {
                        owner = this
                    };
                    results.Add(key, queries);
                }

                snapshot.queries = queries;
                snapshots[domain] = snapshot;
                return queries;
            }

            internal void Release()
            {
                // A retained statistics handle must not retain cache arrays,
                // compiled maps, or speculative world snapshots after dispose.
                snapshots = null;
                results = null;
            }
        }

        private sealed class Patch
        {
            public string neighbor;
            public List<Vector2> polygon;
        }

        private sealed class Blocker
        {
            public int order;
            public ObstacleDefinition definition;
            public Rect bounds;
        }

        private static bool Overlaps(Rect a, Rect b) => a.xMax >= b.xMin && a.xMin <= b.xMax && a.yMax >= b.yMin && a.yMin <= b.yMax;
        public NavigationDomain(MapDefinition map, MapState state) : this(map, state, null)
        {
        }

        internal NavigationDomain(MapDefinition map, MapState state, Func<GeometryBatch> geometryBatch)
        {
            this.map = map;
            this.state = state;
            this.geometryBatch = geometryBatch;
            foreach (NavigationSurface surface in map.surfaces)
            {
                surfaces.Add(surface.surfaceId, surface);
                blockers.Add(surface.surfaceId, new List<Blocker>());
                connections.Add(surface.surfaceId, new List<ConnectorDefinition>());
            }

            cells = map.worldGrid==null ? new TerrainCellIndex(map.terrainCells) : new TerrainCellIndex(map.worldGrid);
            for (int obstacleIndex = 0; obstacleIndex < map.obstacles.Count; obstacleIndex++)
            {
                ObstacleDefinition obstacle = map.obstacles[obstacleIndex];
                // All consumers below already ignore water footprints: ground cells own water clearance.
                if (obstacle.obstacleId.StartsWith("water:")) continue;
                var blocker = new Blocker
                {
                    definition = obstacle,
                    bounds = MapCompiler.PolygonBounds(obstacle.polygonUV)
                };
                foreach (string surfaceId in obstacle.surfaceIds)
                    if (blockers.TryGetValue(surfaceId, out var list))
                    {
                        blocker.order = obstacleIndex;
                        list.Add(blocker);
                        for (int u = Mathf.FloorToInt(blocker.bounds.xMin / BlockerTileSize); u <= Mathf.FloorToInt(blocker.bounds.xMax / BlockerTileSize); u++)
                            for (int v = Mathf.FloorToInt(blocker.bounds.yMin / BlockerTileSize); v <= Mathf.FloorToInt(blocker.bounds.yMax / BlockerTileSize); v++)
                            {
                                var key = (surfaceId, u, v);
                                if (!blockerTiles.TryGetValue(key, out var tile)) blockerTiles.Add(key, tile = new List<Blocker>());
                                tile.Add(blocker);
                            }
                    }
            }

            foreach (ModuleInstance module in map.moduleInstances)
                if (module.kind == ModuleKind.Gate)
                    gates[module.instanceId + ":passage"] = module;
                else if (map.singleLayer && module.moduleId == "single-layer-ramp")
                    gates[module.instanceId] = module;
            foreach (ConnectorDefinition connector in map.connectors)
            {
                if (connections.TryGetValue(connector.fromSurfaceId, out var from))
                    from.Add(connector);
                if (connections.TryGetValue(connector.toSurfaceId, out var to))
                    to.Add(connector);
            }
        }

        public bool TrySurface(string id, out NavigationSurface surface) => surfaces.TryGetValue(id ?? "", out surface);
        private IEnumerable<Blocker> QueryBlockers(string id, Rect query)
        {
            if (blockers[id].Count <= 8) return blockers[id];
            int minU = Mathf.FloorToInt(query.xMin / BlockerTileSize), maxU = Mathf.FloorToInt(query.xMax / BlockerTileSize);
            int minV = Mathf.FloorToInt(query.yMin / BlockerTileSize), maxV = Mathf.FloorToInt(query.yMax / BlockerTileSize);
            if ((maxU - minU + 1) * (maxV - minV + 1) > 16) return blockers[id];
            if (minU == maxU && minV == maxV)
                return blockerTiles.TryGetValue((id, minU, minV), out var singleTile) ? singleTile : Array.Empty<Blocker>();
            var found = new HashSet<Blocker>();
            for (int u = minU; u <= maxU; u++)
                for (int v = minV; v <= maxV; v++)
                    if (blockerTiles.TryGetValue((id, u, v), out var tile))
                        foreach (var blocker in tile) found.Add(blocker);
            return found.OrderBy(b => b.order);
        }
        public bool IsAuthored(Vector2 position) => cells.ContainsKey(new Vector2Int(Mathf.FloorToInt(position.x), Mathf.FloorToInt(position.y)));
        private IEnumerable<Blocker> QuerySweepBlockers(string id, Vector2 a, Vector2 b, float radius)
        {
            if (blockers[id].Count <= 8) return blockers[id];
            var found = new HashSet<Blocker>();
            foreach (RectInt column in GridSweepCoverage.Columns(a, b, radius, BlockerTileSize))
                foreach (Vector2Int coord in column.allPositionsWithin)
                    if (blockerTiles.TryGetValue((id, coord.x, coord.y), out var tile))
                        foreach (Blocker blocker in tile) found.Add(blocker);
            return found.OrderBy(blocker => blocker.order);
        }
        public bool ConnectorOpen(ConnectorDefinition connector, NavigationAgentProfile profile)
        {
            return connector.width + NavGeometry.Epsilon >= profile.radius * 2 && connector.allowedProfiles.Contains(profile.profileId) && (string.IsNullOrEmpty(connector.gateId) || (state.gates.TryGetValue(connector.gateId, out GateState gate) && gate.status != GateStatus.Closed));
        }

        private bool SurfaceOpen(NavigationSurface surface, NavigationAgentProfile profile)
        {
            if (surface.movementMedium != profile.movementMedium)
                return false;
            return !gates.TryGetValue(surface.surfaceId, out ModuleInstance gate) || (state.gates.TryGetValue(gate.instanceId, out GateState gateState) && gateState.status != GateStatus.Closed);
        }

        private bool InsideCore(string id, Vector2 point, NavigationAgentProfile profile, bool strictBlocker)
        {
            var queries = activeQueries;
            if (queries == null)
                return InsideCoreUncached(id, point, profile, strictBlocker);
            var key = (id, point, profile.profileId, profile.movementMedium, profile.radius, strictBlocker);
            if (queries.points.TryGetValue(key, out bool cached))
            {
                queries.owner.coreHits++;
                return cached;
            }

            queries.owner.coreMisses++;
            bool result = InsideCoreUncached(id, point, profile, strictBlocker);
            if (queries.owner.CanStore)
            {
                queries.points.Add(key, result);
                queries.owner.storedEntries++;
            }

            return result;
        }

        private bool InsideCoreUncached(string id, Vector2 point, NavigationAgentProfile profile, bool strictBlocker)
        {
            NavigationSurface surface = surfaces[id];
            if (!SurfaceOpen(surface, profile) || !NavGeometry.Contains(surface.walkPolygonUV, point))
                return false;
            if (surface.role == SurfaceRole.Ground && (!cells.TryGetValue(new Vector2Int(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.y)), out TerrainCell cell) || cell.terrain == TerrainKind.Water))
                return false;
            Rect pointBounds = NavGeometry.SweepBounds(point, point, NavGeometry.Epsilon);
            foreach (var blocker in QueryBlockers(id, pointBounds))
                if (!blocker.definition.obstacleId.StartsWith("water:") && Overlaps(pointBounds, blocker.bounds) && NavGeometry.Contains(blocker.definition.polygonUV, point, !strictBlocker))
                    return false;
            return true;
        }

        // Conservative certificate: the complete capsule stays on this named
        // surface. Portal support alone cannot certify sideways centre lanes.
        internal bool CanSweepWithinSurface(string id, Vector2 a, Vector2 b, NavigationAgentProfile profile)
        {
            return surfaces.ContainsKey(id) && FitsOwn(id, a, b, profile);
        }

        private bool FitsOwn(string id, Vector2 a, Vector2 b, NavigationAgentProfile profile)
        {
            NavigationSurface surface = surfaces[id];
            if (!InsideCore(id, a, profile, true) || !InsideCore(id, b, profile, true))
                return false;
            for (int i = 0; i < surface.walkPolygonUV.Count; i++)
                if (NavGeometry.SegmentDistance(a, b, surface.walkPolygonUV[i], surface.walkPolygonUV[(i + 1) % surface.walkPolygonUV.Count]) < profile.radius - NavGeometry.Epsilon)
                    return false;
            Rect sweepBounds = NavGeometry.SweepBounds(a, b, profile.radius + NavGeometry.Epsilon);
            foreach (var blocker in QuerySweepBlockers(id, a, b, profile.radius + NavGeometry.Epsilon))
            {
                var obstacle = blocker.definition;
                // Water is already included in the ground cell domain below.
                if (obstacle.obstacleId.StartsWith("water:") || !Overlaps(sweepBounds, blocker.bounds))
                    continue;
                if (NavGeometry.CapsuleIntersectsPolygon(a, b, profile.radius, obstacle.polygonUV))
                    return false;
            }

            if (surface.role == SurfaceRole.Ground)
            {
                foreach (RectInt column in GridSweepCoverage.Columns(a, b, profile.radius + NavGeometry.Epsilon))
                    foreach (Vector2Int coord in column.allPositionsWithin)
                        if ((!cells.TryGetValue(coord, out TerrainCell cell) || cell.terrain == TerrainKind.Water) && NavGeometry.CapsuleIntersectsPolygon(a, b, profile.radius, MapCompiler.Rectangle(new Rect(coord.x, coord.y, 1, 1))))
                            return false;
            }

            return true;
        }

        private List<Patch> Patches(string id, Rect query, NavigationAgentProfile profile)
        {
            var patches = new List<Patch>();
            foreach (ConnectorDefinition connector in connections[id])
            {
                bool from = connector.fromSurfaceId == id;
                Vector2 point = from ? connector.entryUVH : connector.exitUVH;
                // The entire portal support rectangle is within this axis-aligned square
                // regardless of its tangent. Distant cities cannot contribute to this sweep.
                float reach = .5f * connector.width + profile.radius + .003f;
                if (point.x + reach < query.xMin || point.x - reach > query.xMax ||
                    point.y + reach < query.yMin || point.y - reach > query.yMax) continue;
                if (!ConnectorOpen(connector, profile)) continue;
                string neighbor = from ? connector.toSurfaceId : connector.fromSurfaceId;
                if (!surfaces.ContainsKey(neighbor) || !SurfaceOpen(surfaces[neighbor], profile))
                    continue;
                Vector2 tangent = Vector2.right;
                float distance = float.PositiveInfinity;
                var polygon = surfaces[id].walkPolygonUV;
                for (int i = 0; i < polygon.Count; i++)
                {
                    Vector2 edge = polygon[(i + 1) % polygon.Count] - polygon[i];
                    float candidate = NavGeometry.PointSegmentDistance(point, polygon[i], polygon[(i + 1) % polygon.Count]);
                    if (candidate < distance)
                    {
                        distance = candidate;
                        tangent = edge.normalized;
                    }
                }

                if (distance > 0.001f)
                {
                    // Ground portals lie on the boundary of the module cutout, inside the large ground polygon.
                    polygon = surfaces[neighbor].walkPolygonUV;
                    distance = float.PositiveInfinity;
                    Vector2 neighborPoint = from ? connector.exitUVH : connector.entryUVH;
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        float candidate = NavGeometry.PointSegmentDistance(neighborPoint, polygon[i], polygon[(i + 1) % polygon.Count]);
                        if (candidate < distance)
                        {
                            distance = candidate;
                            tangent = (polygon[(i + 1) % polygon.Count] - polygon[i]).normalized;
                        }
                    }
                }

                Vector2 normal = new Vector2(-tangent.y, tangent.x);
                Vector2 t = tangent * connector.width * 0.5f, n = normal * (profile.radius + 0.002f);
                var patch = new List<Vector2>
                {
                    point - t - n,
                    point + t - n,
                    point + t + n,
                    point - t + n
                };
                if (MapCompiler.PolygonBounds(patch).Overlaps(query))
                    patches.Add(new Patch { neighbor = neighbor, polygon = patch });
            }

            return patches;
        }

        private void AddDomainEdges(string id, Rect query, List<NavGeometry.Segment> edges)
        {
            NavigationSurface surface = surfaces[id];
            NavGeometry.AddEdges(edges, surface.walkPolygonUV, query);
            Rect blockerQuery = Rect.MinMaxRect(query.xMin - NavGeometry.Epsilon, query.yMin - NavGeometry.Epsilon, query.xMax + NavGeometry.Epsilon, query.yMax + NavGeometry.Epsilon);
            foreach (var blocker in QueryBlockers(id, blockerQuery))
                if (!blocker.definition.obstacleId.StartsWith("water:") && Overlaps(blockerQuery, blocker.bounds))
                    NavGeometry.AddEdges(edges, blocker.definition.polygonUV, query);
            if (surface.role != SurfaceRole.Ground)
                return;
            bool WalkableCell(int u, int v) => cells.TryGetValue(new Vector2Int(u, v), out var cell) && cell.terrain != TerrainKind.Water;
            void AddBoundary(Vector2 a, Vector2 b)
            {
                if (NavGeometry.SweepBounds(a, b, NavGeometry.Epsilon).Overlaps(query))
                    edges.Add(new NavGeometry.Segment(a, b));
            }
            // Only a walkable/non-walkable cell boundary can change this
            // domain. Shared interior grid lines are not collision edges;
            // adding them makes portal-union splitting needlessly quadratic.
            // The extra ring retains boundaries at an exact query-grid edge.
            for (int u = Mathf.FloorToInt(query.xMin) - 1; u <= Mathf.FloorToInt(query.xMax) + 1; u++)
                for (int v = Mathf.FloorToInt(query.yMin) - 1; v <= Mathf.FloorToInt(query.yMax) + 1; v++)
                {
                    if (!WalkableCell(u, v)) continue;
                    if (!WalkableCell(u - 1, v)) AddBoundary(new Vector2(u, v), new Vector2(u, v + 1));
                    if (!WalkableCell(u + 1, v)) AddBoundary(new Vector2(u + 1, v), new Vector2(u + 1, v + 1));
                    if (!WalkableCell(u, v - 1)) AddBoundary(new Vector2(u, v), new Vector2(u + 1, v));
                    if (!WalkableCell(u, v + 1)) AddBoundary(new Vector2(u, v + 1), new Vector2(u + 1, v + 1));
                }
        }

        public bool CanWalk(string id, Vector2 point, NavigationAgentProfile profile) => CanSweep(id, point, point, profile);
        public bool CanSweep(string id, Vector2 a, Vector2 b, NavigationAgentProfile profile)
        {
            var batch = geometryBatch?.Invoke();
            if (batch == null)
                return CanSweepUncached(id, a, b, profile);
            var queries = batch.Get(this);
            var key = (id, a, b, profile.profileId, profile.movementMedium, profile.radius);
            if (queries.sweeps.TryGetValue(key, out bool cached))
            {
                batch.sweepHits++;
                return cached;
            }

            batch.sweepMisses++;
            var prior = activeQueries;
            activeQueries = queries;
            try
            {
                bool result = CanSweepUncached(id, a, b, profile);
                if (batch.CanStore)
                {
                    queries.sweeps.Add(key, result);
                    batch.storedEntries++;
                }

                return result;
            }
            finally
            {
                activeQueries = prior;
            }
        }

        private bool CanSweepUncached(string id, Vector2 a, Vector2 b, NavigationAgentProfile profile)
        {
            if (!surfaces.ContainsKey(id) || !InsideCore(id, a, profile, true) || !InsideCore(id, b, profile, true))
                return false;
            if (FitsOwn(id, a, b, profile))
                return true;
            Rect query = NavGeometry.SweepBounds(a, b, profile.radius + 0.003f);
            List<Patch> patches = Patches(id, query, profile);
            if (patches.Count == 0)
                return false;
            var edges = new List<NavGeometry.Segment>();
            AddDomainEdges(id, query, edges);
            foreach (Patch patch in patches)
            {
                AddDomainEdges(patch.neighbor, query, edges);
                NavGeometry.AddEdges(edges, patch.polygon, query);
            }

            bool InUnion(Vector2 point)
            {
                if (InsideCore(id, point, profile, false))
                    return true;
                foreach (Patch patch in patches)
                    if (NavGeometry.Contains(patch.polygon, point) && InsideCore(patch.neighbor, point, profile, false))
                        return true;
                return false;
            }

            // Keep this path on its named surface: a portal's footprint support cannot silently switch its centre to another level.
            var cuts = new List<float>
            {
                0,
                1
            };
            foreach (var edge in edges)
                if (NavGeometry.Intersection(a, b, edge.a, edge.b, out float cut))
                    cuts.Add(Mathf.Clamp01(cut));
            cuts.Sort();
            for (int i = 1; i < cuts.Count; i++)
                if (!InsideCore(id, Vector2.Lerp(a, b, (cuts[i - 1] + cuts[i]) * 0.5f), profile, true))
                    return false;
            if (!InUnion(a) || !InUnion(b))
                return false;
            // Split overlapping outlines before identifying the exterior of the joint domain.
            foreach (var edge in edges)
            {
                cuts.Clear();
                cuts.Add(0);
                cuts.Add(1);
                Vector2 delta = edge.b - edge.a;
                float lengthSquared = delta.sqrMagnitude;
                foreach (var other in edges)
                {
                    if (NavGeometry.Intersection(edge.a, edge.b, other.a, other.b, out float cut))
                        cuts.Add(Mathf.Clamp01(cut));
                    // Collinear endpoints also split a shared edge.
                    if (lengthSquared < 0.00000001f)
                        continue;
                    if (NavGeometry.PointSegmentDistance(other.a, edge.a, edge.b) < NavGeometry.Epsilon)
                        cuts.Add(Mathf.Clamp01(Vector2.Dot(other.a - edge.a, delta) / lengthSquared));
                    if (NavGeometry.PointSegmentDistance(other.b, edge.a, edge.b) < NavGeometry.Epsilon)
                        cuts.Add(Mathf.Clamp01(Vector2.Dot(other.b - edge.a, delta) / lengthSquared));
                }

                cuts.Sort();
                for (int i = 1; i < cuts.Count; i++)
                {
                    if (cuts[i] - cuts[i - 1] < 0.00001f)
                        continue;
                    Vector2 start = Vector2.Lerp(edge.a, edge.b, cuts[i - 1]), end = Vector2.Lerp(edge.a, edge.b, cuts[i]);
                    Vector2 middle = (start + end) * 0.5f;
                    Vector2 normal = new Vector2(-(end - start).y, (end - start).x).normalized * 0.0003f;
                    if (InUnion(middle + normal) == InUnion(middle - normal))
                        continue;
                    if (NavGeometry.SegmentDistance(a, b, start, end) < profile.radius - NavGeometry.Epsilon)
                        return false;
                }
            }

            return true;
        }

        public float Cost(string surfaceId, Vector2 point)
        {
            if (surfaces[surfaceId].role != SurfaceRole.Ground)
                return 1;
            if (!cells.TryGetValue(Vector2Int.FloorToInt(point), out TerrainCell cell))
                return 1;
            return cell.road == RoadKind.Stone ? 0.65f : cell.road == RoadKind.Dirt ? 0.8f : 1;
        }
    }
}
