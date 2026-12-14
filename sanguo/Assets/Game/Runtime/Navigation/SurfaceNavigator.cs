using System;
using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using Sanguo.Presentation;
using UnityEngine;

namespace Sanguo.Navigation
{
    public sealed class SurfaceNavigator
    {
        public readonly MapDefinition Map;
        public readonly MapState State;
        public readonly NavigationDomain Domain;
        // Input/preview quantisation; paths themselves are continuous NavMesh routes.
        public readonly float GridStep;
        private readonly Dictionary<string, NavigationAgentProfile> profiles = new();
        private sealed class TopologyCache
        {
            public NavMeshBakeCache bakes = new();
            public long builds;
            public long queries;
            public long queryTicks, buildTicks, portalPreparationTicks;
            public GeometryQueryScope geometryScope;
            public long coreHits, coreMisses, sweepHits, sweepMisses;
            public Action<string, double> queryTimingObserver;
        }

        private TopologyCache topologyCache = new();
        private Func<SquadRoutingObstacles> squadTraffic;
        internal SquadRoutingObstacles CaptureSquadTraffic() => squadTraffic?.Invoke();
        internal SurfaceNavigator ForSquad(string ownerId, PassageCoordinator passages)
        {
            var owned = new SurfaceNavigator(this, profiles.Values);
            owned.squadTraffic = () => passages.CaptureOtherSquads(ownerId);
            return owned;
        }

        public long TopologyGraphBuildCount => topologyCache.builds;
        public int CachedTopologyGraphCount => topologyCache.bakes.ActiveWorldCount;
        public string BackendName => "Unity NavMesh";
        public long TotalPathQueryCount => topologyCache.queries;
        public double TotalPathQueryMilliseconds => topologyCache.queryTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        public double TotalGraphBuildMilliseconds => topologyCache.buildTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        public double TotalPortalPreparationMilliseconds => topologyCache.portalPreparationTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        public int PreparedTrafficSweepCount => 0; // Retained diagnostic compatibility; no custom sweep graph exists.
        public long TotalGeometryCoreHits => topologyCache.coreHits;
        public long TotalGeometryCoreMisses => topologyCache.coreMisses;
        public long TotalGeometrySweepHits => topologyCache.sweepHits;
        public long TotalGeometrySweepMisses => topologyCache.sweepMisses;
        public Action<string, double> QueryTimingObserver
        {
            get => topologyCache.queryTimingObserver;
            set => topologyCache.queryTimingObserver = value;
        }

        public sealed class GeometryQueryScope : IDisposable
        {
            internal readonly NavigationDomain.GeometryBatch Batch;
            private Action release;
            private bool disposed;
            public long CoreHits => Batch.coreHits;
            public long CoreMisses => Batch.coreMisses;
            public long SweepHits => Batch.sweepHits;
            public long SweepMisses => Batch.sweepMisses;
            public int StoredEntries => Batch.storedEntries;

            internal GeometryQueryScope(NavigationDomain.GeometryBatch batch, Action release)
            {
                Batch = batch;
                this.release = release;
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                release();
                release = null;
                disposed = true;
            }
        }

        public GeometryQueryScope BeginGeometryQueries()
        {
            var owner = topologyCache;
            var previous = owner.geometryScope;
            var batch = previous?.Batch ?? new NavigationDomain.GeometryBatch();
            GeometryQueryScope scope = null;
            scope = new GeometryQueryScope(batch, () =>
            {
                if (!ReferenceEquals(owner.geometryScope, scope))
                    throw new InvalidOperationException("Geometry query scopes must be disposed in reverse order");
                owner.geometryScope = previous;
                if (previous == null)
                {
                    owner.coreHits += batch.coreHits;
                    owner.coreMisses += batch.coreMisses;
                    owner.sweepHits += batch.sweepHits;
                    owner.sweepMisses += batch.sweepMisses;
                    batch.Release();
                }
            });
            owner.geometryScope = scope;
            return scope;
        }

        public NavMeshBakeReport LastBakeReport => topologyCache.bakes.LastReport;
        public int PathQueryCount { get; private set; }

        private readonly string sourceHash;
        private readonly string mapId;
        private readonly int worldRevision;
        public int NavRevision => State.navRevision;
        public int PermissionRevision => State.permissionRevision;

        private void InvalidatePassage()
        {
            State.permissionRevision++;
            // Existing motors use the aggregate navigation version as a stop signal.
            State.navRevision++;
        }
        public bool ReadyForOrder => HasCurrentDefinition && topologyCache.bakes.Available(Map);
        public bool HasCurrentDefinition => Map.sourceHash == sourceHash && Map.mapId == mapId && Map.worldRevision == worldRevision && Map.compilerVersion == MapCompiler.Version;

        public float AgentRadius(string profileId) => profiles.TryGetValue(profileId, out var profile) ? profile.radius : 0;
        private SurfaceNavigator(SurfaceNavigator owner, IEnumerable<NavigationAgentProfile> customProfiles)
        {
            Map = owner.Map;
            State = owner.State;
            Domain = owner.Domain;
            GridStep = owner.GridStep;
            sourceHash = owner.sourceHash;
            mapId = owner.mapId;
            worldRevision = owner.worldRevision;
            topologyCache = owner.topologyCache;
            squadTraffic = owner.squadTraffic;
            foreach (NavigationAgentProfile profile in customProfiles)
            {
                if (profile.radius <= 0 || !float.IsFinite(profile.radius))
                    throw new ArgumentException("Agent radius must be finite and positive.");
                profiles.Add(profile.profileId, profile);
            }
        }

        public SurfaceNavigator(MapDefinition map, MapState state = null, float gridStep = 0.5f, IEnumerable<NavigationAgentProfile> customProfiles = null, NavMeshBakeCache bakeCache = null)
        {
            if (map == null || map.validationIssues.Count > 0 || map.compilerVersion != MapCompiler.Version)
                throw new ArgumentException("A current, successfully compiled map is required.");
            if (!float.IsFinite(gridStep) || gridStep < 0.1f || gridStep > 1)
                throw new ArgumentOutOfRangeException(nameof(gridStep));
            topologyCache.bakes = bakeCache ?? new NavMeshBakeCache();
            Map = map;
            sourceHash = map.sourceHash;
            mapId = map.mapId;
            worldRevision = map.worldRevision;
            State = state ?? new MapState
            {
                navRevision = map.worldRevision
            };
            GridStep = gridStep;
            if (customProfiles == null)
            {
                profiles.Add("infantry", new NavigationAgentProfile { profileId = "infantry", radius = map.singleLayer ? .5f : .18f });
                profiles.Add("archer", new NavigationAgentProfile { profileId = "archer", radius = map.singleLayer ? .5f : .18f });
            }
            else
                foreach (NavigationAgentProfile profile in customProfiles)
                {
                    if (profile.radius <= 0 || !float.IsFinite(profile.radius))
                        throw new ArgumentException("Agent radius must be finite and positive.");
                    profiles.Add(profile.profileId, profile);
                }

            if (map.singleLayer)
                foreach (var initial in map.initialGates)
                    if (!State.gates.ContainsKey(initial.gateId))
                        State.gates.Add(initial.gateId, JsonUtility.FromJson<GateState>(JsonUtility.ToJson(initial)));
            foreach (ModuleInstance module in map.moduleInstances)
                if (module.kind == ModuleKind.Gate && !State.gates.ContainsKey(module.instanceId))
                    State.gates.Add(module.instanceId, new GateState { gateId = module.instanceId, status = GateStatus.Closed });
            Domain = new NavigationDomain(map, State, () => topologyCache.geometryScope?.Batch);
        }

        public static SurfaceNavigator FromSource(MapAuthoring source, MapDefinition map, MapState state = null)
        {
            if (!ContractValidation.IsCurrent(source, map))
                throw new InvalidOperationException("STALE_NAV: rebuild the edited source before running.");
            return new SurfaceNavigator(map, state);
        }

        public bool IsWalkable(Vector3 position, string surfaceId, string profileId = "infantry") => HasCurrentDefinition && profiles.TryGetValue(profileId, out var profile) && EndpointStatus(position, surfaceId, profile) == PathStatus.Success;
        internal SurfaceNavigator ForPlanning(SquadState squad)
        {
            var snapshot = new MapState
            {
                navRevision = State.navRevision,
                permissionRevision = State.permissionRevision,
                tick = State.tick
            };
            foreach (var gate in State.gates)
                snapshot.gates.Add(gate.Key, JsonUtility.FromJson<GateState>(JsonUtility.ToJson(gate.Value)));
            snapshot.squads.Add(squad.squadId, squad);
            // Completed topology is immutable. Query endpoints/edges remain
            // private, while planning snapshots reuse the same topology instead
            // of rebuilding the whole city on every pointer sample.
            var planning = new SurfaceNavigator(Map, snapshot, GridStep, profiles.Values, topologyCache.bakes);
            planning.topologyCache = topologyCache;
            planning.squadTraffic = squadTraffic;
            return planning;
        }

        public void PrepareForQueries(string profileId = "infantry", bool prepareTraffic = false)
        {
            if (!HasCurrentDefinition || !profiles.TryGetValue(profileId, out var profile))
                throw new InvalidOperationException("Cannot prepare stale navigation or an unknown agent profile");
            NativeWorld(profile);
        }

        public bool PrepareGateDestruction(string gateId, string profileId = "infantry", bool prepareTraffic = false)
        {
            if (!HasCurrentDefinition || !profiles.TryGetValue(profileId, out var profile) || !State.gates.TryGetValue(gateId ?? "", out var gate) || gate.status == GateStatus.Destroyed) return false;
            // Gate links are enabled per query, so destruction needs no second bake.
            NativeWorld(profile);
            return true;
        }

        internal SurfaceNavigator WithFootprint(NavigationAgentProfile profile)
        {
            return new SurfaceNavigator(this, new[] { profile });
        }

        internal SurfaceNavigator ForTrafficDetour()
        {
            var detour = new SurfaceNavigator(this, profiles.Values);
            detour.squadTraffic = () =>
            {
                SquadRoutingObstacles captured = CaptureSquadTraffic();
                return captured == null ? null : new SquadRoutingObstacles(captured.Bodies.ToList());
            };
            return detour;
        }

        public bool CanSweep(string surfaceId, Vector3 from, Vector3 to, string profileId = "infantry") => HasCurrentDefinition && profiles.TryGetValue(profileId, out var profile) && Domain.TrySurface(surfaceId, out NavigationSurface surface) && Mathf.Abs(surface.heightModel.At(from) - from.z) < 0.02f && Mathf.Abs(surface.heightModel.At(to) - to.z) < 0.02f && Domain.CanSweep(surfaceId, from, to, profile);

        internal bool CanReachAcrossPortal(Vector3 from, string fromSurface, Vector3 to, string toSurface, string profileId, float reach)
        {
            if (!HasCurrentDefinition || !profiles.TryGetValue(profileId, out var profile))
                return false;

            foreach (var connector in Map.connectors)
            {
                bool forward = connector.fromSurfaceId == fromSurface && connector.toSurfaceId == toSurface;
                bool reverse = connector.bidirectional && connector.toSurfaceId == fromSurface && connector.fromSurfaceId == toSurface;
                if (!forward && !reverse)
                    continue;

                Vector3 entry = forward ? connector.entryUVH : connector.exitUVH;
                Vector3 exit = forward ? connector.exitUVH : connector.entryUVH;
                float gap = Vector3.Distance(entry, exit);
                if (gap > .02f || Vector3.Distance(from, entry) + gap + Vector3.Distance(exit, to) > reach)
                    continue;

                if (Domain.ConnectorOpen(connector, profile) && CanSweep(fromSurface, from, entry, profileId) && CanSweep(toSurface, exit, to, profileId))
                    return true;
            }

            return false;
        }

        private PathStatus EndpointStatus(Vector3 position, string surfaceId, NavigationAgentProfile profile)
        {
            if (!ObliqueProjection.IsFinite(position))
                return PathStatus.BLOCKED;
            if (!Domain.TrySurface(surfaceId, out NavigationSurface surface))
                return PathStatus.INVALID_SURFACE;
            if (!Domain.IsAuthored(position))
                return PathStatus.OUTSIDE_MAP;
            if (Mathf.Abs(surface.heightModel.At(position) - position.z) > 0.02f || !NavGeometry.Contains(surface.walkPolygonUV, position))
                return PathStatus.INVALID_SURFACE;
            return Domain.CanWalk(surfaceId, position, profile) ? PathStatus.Success : PathStatus.BLOCKED;
        }

        public PathResult FindPath(Vector3 start, string startSurfaceId, Vector3 goal, string goalSurfaceId, string profileId, int navRevision)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            using var geometryQueries = BeginGeometryQueries();
            try
            {
                var result = FindPathCore(start, startSurfaceId, goal, goalSurfaceId, profileId, navRevision);
                topologyCache.queryTimingObserver?.Invoke("unity-navmesh-query", (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                return result;
            }
            finally
            {
                topologyCache.queryTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            }
        }

        private PathResult FindPathCore(Vector3 start, string startSurfaceId, Vector3 goal, string goalSurfaceId, string profileId, int navRevision)
        {
            PathQueryCount++;
            topologyCache.queries++;
            var result = new PathResult
            {
                mapId = mapId,
                sourceHash = sourceHash,
                worldRevision = worldRevision,
                navRevision = NavRevision
            };
            if (!ReadyForOrder)
                return Fail(result, PathStatus.STALE_NAV, "Compiled definition was replaced; reload navigation before querying.");
            if (navRevision != NavRevision)
                return Fail(result, PathStatus.STALE_NAV, "Navigation state changed; stop and replan.");
            if (!profiles.TryGetValue(profileId, out NavigationAgentProfile profile))
                return Fail(result, PathStatus.PROFILE_DENIED, "Unknown agent profile.");
            PathStatus status = EndpointStatus(start, startSurfaceId, profile);
            if (status != PathStatus.Success)
                return Fail(result, status, "Invalid start on the requested surface.");
            status = EndpointStatus(goal, goalSurfaceId, profile);
            if (status != PathStatus.Success)
                return Fail(result, status, "Invalid goal on the requested surface.");
            var traffic = CaptureSquadTraffic();
            if (traffic != null && (!traffic.CanSweep(start, start, profile.radius) || !traffic.CanSweep(goal, goal, profile.radius)))
                return Fail(result, PathStatus.BLOCKED, "Regiment route endpoint is occupied by another regiment.");
            var routingTraffic = traffic?.RoutingObstacles;
            var nativeRoute = NativeWorld(profile).FindRoute(start, startSurfaceId, goal, goalSurfaceId, State, Domain, profile);
            if (nativeRoute.status == PathStatus.Success && routingTraffic != null)
                for (int i = 1; i < nativeRoute.waypoints.Count; i++)
                    if (!routingTraffic.CanSweep(nativeRoute.waypoints[i - 1].uvh, nativeRoute.waypoints[i].uvh, profile.radius))
                    {
                        var nearby=Map.worldGrid==null ? routingTraffic : routingTraffic.NearRoute(nativeRoute,profile.radius);
                        nativeRoute = NativeWorld(profile, nearby).FindRoute(start, startSurfaceId, goal, goalSurfaceId, State, Domain, profile);
                        if(nearby!=routingTraffic && nativeRoute.status==PathStatus.Success)
                            for(int j=1;j<nativeRoute.waypoints.Count;j++)
                                if(!routingTraffic.CanSweep(nativeRoute.waypoints[j-1].uvh,nativeRoute.waypoints[j].uvh,profile.radius))
                                {
                                    nativeRoute=NativeWorld(profile,routingTraffic).FindRoute(start,startSurfaceId,goal,goalSurfaceId,State,Domain,profile);
                                    break;
                                }
                        for (int step = 1; nativeRoute.status == PathStatus.Success && step < nativeRoute.waypoints.Count; step++)
                            if (!routingTraffic.CanSweep(nativeRoute.waypoints[step - 1].uvh, nativeRoute.waypoints[step].uvh, profile.radius))
                                return Fail(result, PathStatus.UNREACHABLE, "No Unity NavMesh route clear of other regiment bodies.");
                        break;
                    }
            return nativeRoute;
        }

        private static PathResult Fail(PathResult result, PathStatus status, string reason)
        {
            result.status = status;
            result.reason = reason;
            return result;
        }

        private UnityNavMeshWorld NativeWorld(NavigationAgentProfile profile, SquadRoutingObstacles traffic = null)
        {
            var world = topologyCache.bakes.Get(Map, profile, traffic, topologyCache.queryTimingObserver);
            world.QueryTimingObserver = topologyCache.queryTimingObserver;
            var report = topologyCache.bakes.LastReport;
            if (report.builtWorlds > 0 || report.rebuiltRegionIds.Count > 0)
            {
                topologyCache.builds++;
                topologyCache.buildTicks += (long)(report.bakeMilliseconds * System.Diagnostics.Stopwatch.Frequency / 1000);
                topologyCache.queryTimingObserver?.Invoke("unity-navmesh-bake", report.bakeMilliseconds);
            }
            return world;
        }

        public void ReleaseNativeNavigation() => topologyCache.bakes.Dispose();

        public List<PathWaypoint> GetWalkablePoints(string profileId = "infantry") =>
            HasCurrentDefinition && profiles.TryGetValue(profileId, out var profile) ? NativeWorld(profile).WalkablePoints(Domain, profile) : new List<PathWaypoint>();

        public HashSet<string> GetReachablePointKeys(Vector3 start, string surfaceId, string profileId = "infantry")
        {
            var result = new HashSet<string>();
            if (!HasCurrentDefinition || !profiles.TryGetValue(profileId, out var profile) || EndpointStatus(start, surfaceId, profile) != PathStatus.Success) return result;
            var world = NativeWorld(profile);
            foreach (var point in world.WalkablePoints(Domain, profile))
                if (world.FindCorners(start, point.uvh, State, surfaceId, point.surfaceId, profileId).Length > 0) result.Add(PointKey(point.uvh, point.surfaceId));
            return result;
        }

        public static string PointKey(Vector3 position, string surface) => surface + ":" + position.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + position.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

#if UNITY_EDITOR
        public bool SetRampAccess(string rampId, bool enabled, int expectedRevision)
        {
            if (expectedRevision != NavRevision || !Map.singleLayer ||
                !Map.moduleInstances.Exists(m => m.instanceId == rampId && m.moduleId == "single-layer-ramp"))
                return false;
            return RequestGateStatus(rampId, enabled ? GateStatus.Open : GateStatus.Closed);
        }
#endif

        public bool RequestGateStatus(string gateId, GateStatus status)
        {
            if (!State.gates.TryGetValue(gateId, out GateState gate) || gate.status == GateStatus.Destroyed)
                return false;
            if (status == GateStatus.Closed && GateOccupied(gateId))
            {
                if (!gate.pendingClose)
                {
                    if (Map.singleLayer) InvalidatePassage();
                    gate.closingOccupants.Clear();
                    foreach (var squad in State.squads.Values)
                        if (squad.movementFootprintRadius > 0 && squad.state != SquadStatus.Dead && squad.hp > 0 &&
                            GateTouches(gateId, squad.anchorUVH, squad.anchorSurfaceId, squad.movementFootprintRadius))
                            gate.closingOccupants.Add(squad.squadId);
                }
                gate.pendingClose = true;
                return false;
            }

            if (Map.singleLayer && gate.pendingClose && gate.status == status) InvalidatePassage();
            gate.pendingClose = false;
            gate.closingOccupants.Clear();
            if (gate.status == status)
                return true;
            gate.status = status;
            if (status == GateStatus.Destroyed)
                gate.hp = 0;
            InvalidatePassage();
            return true;
        }

        public void UpdatePendingGates()
        {
            foreach (GateState gate in State.gates.Values)
            {
                if (!gate.pendingClose) continue;
                if (Map.singleLayer && gate.closingOccupants.RemoveAll(id =>
                    !State.squads.TryGetValue(id, out var squad) || squad.state == SquadStatus.Dead ||
                    squad.hp <= 0 || !GateTouches(gate.gateId, squad.anchorUVH, squad.anchorSurfaceId,
                        squad.movementFootprintRadius)) > 0)
                    InvalidatePassage();
                if (!GateOccupied(gate.gateId)) RequestGateStatus(gate.gateId, GateStatus.Closed);
            }
        }

        internal bool GateTouches(string gateId, Vector3 position, string surfaceId, float radius)
        {
            var module = Map.moduleInstances.Find(x => x.instanceId == gateId);
            if (module == null || !Domain.TrySurface(surfaceId, out var surface) ||
                (surface.role != SurfaceRole.Ground && surface.role != SurfaceRole.GatePassage &&
                 !(Map.singleLayer && surface.surfaceId == gateId)))
                return false;
            if (Map.singleLayer)
            {
                if (!Domain.TrySurface(module.moduleId == "single-layer-ramp" ? gateId : gateId + ":passage", out var passage)) return false;
                var polygon = passage.walkPolygonUV;
                if (NavGeometry.Contains(polygon, position)) return true;
                for (int i = 0; i < polygon.Count; i++)
                    if (NavGeometry.PointSegmentDistance(position, polygon[i], polygon[(i+1)%polygon.Count])
                        <= radius + NavGeometry.Epsilon) return true;
                return false;
            }
            var bounds = MapCompiler.Bounds(module);
            return new Rect(bounds.min - Vector2.one * radius, bounds.size + Vector2.one * radius * 2).Contains(position);
        }

        private bool GateOccupied(string id)
        {
            bool Inside(Vector3 p, string surfaceId, float radius) => GateTouches(id, p, surfaceId, radius);

            foreach (SquadState squad in State.squads.Values)
            {
                if (squad.state == SquadStatus.Dead || squad.hp <= 0)
                    continue;
                if (squad.movementFootprintRadius > 0)
                {
                    if (Inside(squad.anchorUVH, squad.anchorSurfaceId, squad.movementFootprintRadius))
                        return true;
                    continue;
                }
                float radius = profiles.TryGetValue(squad.agentProfileId ?? "", out var profile) ? profile.radius : 0.18f;
                if (squad.members.Count == 0 && Inside(squad.anchorUVH, squad.anchorSurfaceId, radius))
                    return true;
                foreach (MemberState member in squad.members)
                    if (member.localState != SquadStatus.Dead && Inside(member.positionUVH, member.surfaceId, radius))
                        return true;
            }

            return false;
        }

    }
}
