using System;
using System.Linq;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Navigation
{
    public enum PathExecutionStatus
    {
        Idle,
        Moving,
        Waiting,
        Arrived,
        NeedsReplan,
        Blocked,
        Stopped,
        Dead
    }

    public sealed class PathFollower
    {
        public readonly MemberState Member;
        public readonly string OwnerId;
        public bool SquadRouteOnly { get; }
        public PathExecutionStatus Status { get; private set; }
        public PathResult Route { get; private set; }

        public event Action<string> PassageCleared;
        public event Action<PathWaypoint> WaypointReached;
        public bool IsInsidePassage => enteredPassage;
        public string CurrentPassage => occupiedPassage;
        public string ClearanceSurfaceId => exitSurfaceId ?? NarrowPassageSurface()?.surfaceId ?? Member.surfaceId;

        public float Speed = 2;
        internal Vector3? DepartureHoldPoint { get; set; }
        internal Func<bool> CanDepartHoldPoint { get; set; }

        private readonly SurfaceNavigator navigator;
        private readonly PassageCoordinator passages;
        private readonly string profileId;
        private readonly bool completeReservationOnExit;
        private int next;
        private string occupiedPassage;
        private Vector2? exitPoint;
        private string exitSurfaceId;
        private bool stopping;
        private bool enteredPassage;
        private int portalRetryDelay;
        private int clearanceRetryDelay;
        private Vector3? waitingBay;
        public PathFollower(SurfaceNavigator navigator, string ownerId, string memberId, Vector3 start, string surfaceId, PassageCoordinator passages = null, string profileId = "infantry", bool completeReservationOnExit = true, MemberState sharedMember = null, bool squadRouteOnly = false)
        {
            if (!navigator.IsWalkable(start, surfaceId, profileId))
                throw new ArgumentException("Follower must start on a legal footprint.");
            this.navigator = navigator;
            this.passages = passages;
            this.profileId = profileId;
            this.completeReservationOnExit = completeReservationOnExit;
            SquadRouteOnly = squadRouteOnly;
            OwnerId = ownerId;
            if (sharedMember != null && (sharedMember.memberId != memberId || sharedMember.surfaceId != surfaceId || Vector3.Distance(sharedMember.positionUVH, start) > .00001f))
                throw new ArgumentException("Shared member identity and pose must match the follower");
            Member = sharedMember ?? new MemberState
            {
                memberId = memberId,
                positionUVH = start,
                surfaceId = surfaceId,
                localState = SquadStatus.Idle
            };
            passages?.Register(Member, navigator.AgentRadius(profileId), OwnerId);
        }

        public bool Assign(PathResult route)
        {
            if (Status == PathExecutionStatus.Dead || route == null || route.status != PathStatus.Success || route.navRevision != navigator.NavRevision || route.waypoints.Count == 0 || !navigator.HasCurrentDefinition || route.mapId != navigator.Map.mapId || route.sourceHash != navigator.Map.sourceHash || route.worldRevision != navigator.Map.worldRevision)
                return false;
            PathWaypoint first = route.waypoints[0];
            if (first.surfaceId != Member.surfaceId || Vector3.Distance(first.uvh, Member.positionUVH) > 0.02f)
                return false;
            if (!enteredPassage)
            {
                CancelIndependentOwner();
                occupiedPassage = null;
            }

            waitingBay = null;
            DepartureHoldPoint = null;
            CanDepartHoldPoint = null;
            Route = route;
            passages?.UpdateRoute(Member.memberId, route);
            next = 1;
            portalRetryDelay = 0;
            clearanceRetryDelay = 0;
            stopping = false;
            Status = PathExecutionStatus.Moving;
            Member.localState = SquadStatus.Moving;
            return true;
        }

        internal bool CanRefreshNavigation()
        {
            if (!navigator.HasCurrentDefinition || Route == null || !navigator.IsWalkable(Member.positionUVH, Member.surfaceId, profileId))
                return false;
            Vector3 position = Member.positionUVH;
            string surface = Member.surfaceId;
            for (int i = next; i < Route.waypoints.Count; i++)
            {
                var point = Route.waypoints[i];
                if (!navigator.IsWalkable(point.uvh, point.surfaceId, profileId))
                    return false;
                if (surface == point.surfaceId)
                {
                    if (!navigator.CanSweep(surface, position, point.uvh, profileId))
                        return false;
                }
                else
                {
                    var connector = navigator.Map.connectors.Find(x => x.connectorId == point.connectorId);
                    var profile = new NavigationAgentProfile
                    {
                        profileId = profileId,
                        radius = navigator.AgentRadius(profileId)
                    };
                    if (connector == null || !navigator.Domain.ConnectorOpen(connector, profile) || Vector3.Distance(position, point.uvh) > .02f || !(connector.fromSurfaceId == surface && connector.toSurfaceId == point.surfaceId || connector.bidirectional && connector.toSurfaceId == surface && connector.fromSurfaceId == point.surfaceId))
                        return false;
                }

                position = point.uvh;
                surface = point.surfaceId;
            }

            return true;
        }

        internal void AcceptCurrentNavigation()
        {
            // Preserve the cursor, waiting bay, entered foot and exit-clearance
            // state. Reassigning a new follower could orphan a half-cleared foot.
            Route.navRevision = navigator.NavRevision;
            if (Status == PathExecutionStatus.NeedsReplan)
            {
                Status = PathExecutionStatus.Moving;
                Member.localState = SquadStatus.Moving;
            }
        }

        internal void InheritOccupiedPassage(PathFollower previous)
        {
            if (previous == null || !ReferenceEquals(Member, previous.Member) || OwnerId != previous.OwnerId)
                throw new ArgumentException("Passage handoff requires the same physical member and owner");
            if (!previous.enteredPassage)
                return;
            occupiedPassage = previous.occupiedPassage;
            enteredPassage = true;
            exitPoint = previous.exitPoint;
            exitSurfaceId = previous.exitSurfaceId;
        }

        public void Advance(float seconds)
        {
            if (seconds < 0 || !float.IsFinite(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (Status != PathExecutionStatus.Moving && Status != PathExecutionStatus.Waiting)
                return;
            if (Route.navRevision != navigator.NavRevision || !navigator.HasCurrentDefinition || Route.sourceHash != navigator.Map.sourceHash)
            {
                Status = PathExecutionStatus.NeedsReplan;
                Member.localState = SquadStatus.Waiting;
                if (!enteredPassage)
                {
                    CancelIndependentOwner();
                    occupiedPassage = null;
                }

                return;
            }

            float budget = Mathf.Max(0, Speed) * seconds;
            bool detourAttempted = false;
            if (passages != null && !enteredPassage && !PrepareEntry(ref budget))
                return;
            while (next < Route.waypoints.Count)
            {
                if (DepartureHoldPoint.HasValue && Vector3.Distance(Member.positionUVH, DepartureHoldPoint.Value) < .00001f && CanDepartHoldPoint != null && !CanDepartHoldPoint())
                {
                    Status = PathExecutionStatus.Waiting;
                    Member.localState = SquadStatus.Waiting;
                    return;
                }

                PathWaypoint target = Route.waypoints[next];
                if (target.surfaceId != Member.surfaceId)
                {
                    ConnectorDefinition connector = navigator.Map.connectors.Find(x => x.connectorId == target.connectorId);
                    bool forward = connector != null && connector.fromSurfaceId == Member.surfaceId && connector.toSurfaceId == target.surfaceId;
                    bool backward = connector != null && connector.bidirectional && connector.toSurfaceId == Member.surfaceId && connector.fromSurfaceId == target.surfaceId;
                    if ((!forward && !backward) || Vector3.Distance(Member.positionUVH, target.uvh) > 0.02f || !navigator.IsWalkable(target.uvh, target.surfaceId, profileId))
                    {
                        Status = PathExecutionStatus.Blocked;
                        return;
                    }

                    string passage = PassageKey(navigator.Map, connector);
                    if (passages != null && occupiedPassage != passage)
                    {
                        if (occupiedPassage != null)
                        {
                            Status = PathExecutionStatus.Waiting;
                            return;
                        }

                        if (!passages.TryAcquire(passage, OwnerId))
                        {
                            Status = PathExecutionStatus.Waiting;
                            Member.localState = SquadStatus.Waiting;
                            return;
                        }

                        passages.EnterMember(passage, OwnerId, Member.memberId);
                        occupiedPassage = passage;
                    }

                    if (passages != null && occupiedPassage == passage && !enteredPassage)
                    {
                        passages.EnterMember(passage, OwnerId, Member.memberId);
                        enteredPassage = true;
                    }

                    navigator.Domain.TrySurface(target.surfaceId, out NavigationSurface destination);
                    string previousSurface = Member.surfaceId;
                    Member.surfaceId = target.surfaceId;
                    Member.transitionConnectorId = connector.connectorId;
                    Member.transitionProgress = 1;
                    if (occupiedPassage == passage && destination.role != SurfaceRole.Stair && destination.role != SurfaceRole.GatePassage)
                    {
                        exitPoint = target.uvh;
                        exitSurfaceId = previousSurface;
                    }

                    next++;
                    WaypointReached?.Invoke(target);
                    continue;
                }

                float remaining = Vector3.Distance(Member.positionUVH, target.uvh);
                if (remaining < 0.00001f)
                {
                    next++;
                    WaypointReached?.Invoke(target);
                    continue;
                }

                if (budget <= 0)
                    return;
                Vector3 position = Vector3.MoveTowards(Member.positionUVH, target.uvh, budget);
                if (passages != null && !passages.CanMove(Member.memberId, Member.positionUVH, position))
                {
                    // Full-leg and substep geometry checks can differ near
                    // tolerance boundaries. Never rebuild a route indefinitely
                    // without spending budget; retry on the next simulation tick.
                    if (!SquadRouteOnly && !detourAttempted)
                    {
                        detourAttempted = true;
                        if (TryPortalApproach() || TryLocalDetour())
                            continue;
                    }

                    Status = PathExecutionStatus.Waiting;
                    Member.localState = SquadStatus.Waiting;
                    return;
                }

                if (!navigator.CanSweep(Member.surfaceId, Member.positionUVH, position, profileId))
                {
                    Status = PathExecutionStatus.Blocked;
                    return;
                }

                budget -= Vector3.Distance(Member.positionUVH, position);
                SetPosition(position);
                MarkFootEnteredPassage();
                Status = PathExecutionStatus.Moving;
                Member.localState = SquadStatus.Moving;
                var narrow = NarrowPassageSurface();
                // A new route may withdraw an intruding foot before the centre
                // ever changes surfaces. It must still release its occupancy
                // after the whole footprint has moved clear.
                bool withdrawn = enteredPassage && narrow != null && Member.surfaceId != narrow.surfaceId && FootCleared(position, narrow.surfaceId);
                if (withdrawn || exitPoint.HasValue && FootCleared(position, exitSurfaceId))
                    ReleasePassage();
                if (stopping && occupiedPassage == null)
                {
                    StopImmediately();
                    return;
                }

                if (remaining <= Vector3.Distance(position, target.uvh) + 0.000001f)
                    return;
                if (Vector3.Distance(position, target.uvh) < 0.00001f)
                {
                    next++;
                    WaypointReached?.Invoke(target);
                }
            }

            Status = stopping ? PathExecutionStatus.Stopped : PathExecutionStatus.Arrived;
            Member.localState = SquadStatus.Idle;
        }

        public static string PassageKey(MapDefinition map, ConnectorDefinition connector)
        {
            if (!string.IsNullOrEmpty(connector.gateId))
                return connector.gateId;
            NavigationSurface from = map.surfaces.Find(x => x.surfaceId == connector.fromSurfaceId);
            NavigationSurface to = map.surfaces.Find(x => x.surfaceId == connector.toSurfaceId);
            if (from.role == SurfaceRole.Stair)
                return from.surfaceId;
            if (to.role == SurfaceRole.Stair)
                return to.surfaceId;
            return connector.connectorId;
        }

        private bool PrepareEntry(ref float budget)
        {
            // Finish clearing the lane even if its previous owner has just released the portal.
            // Acquiring halfway to the bay would freeze a slow waiter in the outgoing route.
            if (waitingBay.HasValue && Vector3.Distance(Member.positionUVH, waitingBay.Value) > 0.0001f)
            {
                Vector3 position = Vector3.MoveTowards(Member.positionUVH, waitingBay.Value, budget);
                if (navigator.CanSweep(Member.surfaceId, Member.positionUVH, position, profileId) && passages.CanMove(Member.memberId, Member.positionUVH, position))
                    SetPosition(position);
                Status = PathExecutionStatus.Waiting;
                Member.localState = SquadStatus.Waiting;
                return false;
            }

            // Reserve before reaching the portal so an opposing waiter can clear its exit lane.
            float distance = 0;
            Vector3 previous = Member.positionUVH;
            for (int i = next; i < Route.waypoints.Count; i++)
            {
                PathWaypoint target = Route.waypoints[i];
                distance += Vector3.Distance(previous, target.uvh);
                if (distance > 1.5f && !waitingBay.HasValue)
                    return true;
                if (target.surfaceId != Member.surfaceId)
                {
                    ConnectorDefinition connector = navigator.Map.connectors.Find(x => x.connectorId == target.connectorId);
                    if (connector == null)
                        return true;
                    string key = PassageKey(navigator.Map, connector);
                    if (passages.TryAcquire(key, OwnerId))
                    {
                        occupiedPassage = key;
                        if (waitingBay.HasValue && !SquadRouteOnly)
                        {
                            PathWaypoint goal = Route.waypoints[Route.waypoints.Count - 1];
                            PathResult replacement = navigator.FindPath(Member.positionUVH, Member.surfaceId, goal.uvh, goal.surfaceId, profileId, navigator.NavRevision);
                            if (replacement.status != PathStatus.Success)
                            {
                                CancelIndependentOwner();
                                occupiedPassage = null;
                                Status = PathExecutionStatus.Blocked;
                                return false;
                            }

                            Vector3 approach = Member.positionUVH;
                            foreach (PathWaypoint waypoint in replacement.waypoints)
                            {
                                if (waypoint.surfaceId != Member.surfaceId)
                                    break;
                                if (!passages.CanMove(Member.memberId, approach, waypoint.uvh))
                                {
                                    Status = PathExecutionStatus.Waiting;
                                    Member.localState = SquadStatus.Waiting;
                                    return false;
                                }

                                approach = waypoint.uvh;
                            }

                            Route = replacement;
                            passages.UpdateRoute(Member.memberId, replacement);
                            next = 1;
                            waitingBay = null;
                        }

                        return true;
                    }

                    if (!SquadRouteOnly && !waitingBay.HasValue)
                        waitingBay = FindWaitingBay(target.uvh, key);
                    Status = PathExecutionStatus.Waiting;
                    Member.localState = SquadStatus.Waiting;
                    if (waitingBay.HasValue)
                    {
                        Vector3 position = Vector3.MoveTowards(Member.positionUVH, waitingBay.Value, budget);
                        if (navigator.CanSweep(Member.surfaceId, Member.positionUVH, position, profileId) && passages.CanMove(Member.memberId, Member.positionUVH, position))
                            SetPosition(position);
                    }

                    return false;
                }

                previous = target.uvh;
            }

            return true;
        }

        private Vector3? FindWaitingBay(Vector3 portal, string passage)
        {
            Vector2 direction = ((Vector2)portal - (Vector2)Member.positionUVH).normalized;
            Vector2 tangent = new Vector2(-direction.y, direction.x);
            navigator.Domain.TrySurface(Member.surfaceId, out NavigationSurface surface);
            Vector3? best = null;
            float bestDistance = float.PositiveInfinity;
            bool bestClearsRoute = false;
            foreach (float side in new[]
            {
                1f,
                -1f
            }

            )
            {
                foreach (float offset in new[]
                {
                    0.25f,
                    0.3f,
                    0.4f,
                    0.65f,
                    1f,
                    1.5f
                }

                )
                {
                    Vector2 uv = (Vector2)portal - direction * 0.9f + tangent * side * offset;
                    Vector3 candidate = new Vector3(uv.x, uv.y, surface.heightModel.At(uv));
                    float distance = Vector3.Distance(Member.positionUVH, candidate);
                    bool clearsRoute = passages.ClearsOwnerRoute(passage, Member.memberId, candidate);
                    if ((clearsRoute && !bestClearsRoute || clearsRoute == bestClearsRoute && distance < bestDistance) && navigator.CanSweep(Member.surfaceId, Member.positionUVH, candidate, profileId) && passages.CanMove(Member.memberId, Member.positionUVH, candidate))
                    {
                        best = candidate;
                        bestDistance = distance;
                        bestClearsRoute = clearsRoute;
                    }
                }
            }

            return best;
        }

        public bool TryPlanLocalClearance()
        {
            if (SquadRouteOnly)
                return false;
            // A draining foot may already have crossed the portal while its
            // inflated footprint still touches it. Its old parking route can
            // be blocked by an escort that has finished a local detour.
            var narrow = NarrowPassageSurface();
            if (!enteredPassage || narrow == null || Status != PathExecutionStatus.Waiting || !navigator.Domain.TrySurface(Member.surfaceId, out var surface))
                return false;
            if (Member.surfaceId == narrow.surfaceId)
                return TryPlanInsideClearance(narrow);
            foreach (float distance in new[]
            {
                .25f,
                .5f,
                .75f,
                1f
            }

            )
            {
                for (int direction = 0; direction < 16; direction++)
                {
                    float angle = direction * Mathf.PI / 8;
                    Vector2 uv = (Vector2)Member.positionUVH + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                    Vector3 candidate = new Vector3(uv.x, uv.y, surface.heightModel.At(uv));
                    if (!FootCleared(candidate, narrow.surfaceId) || !navigator.IsWalkable(candidate, Member.surfaceId, profileId) || !navigator.CanSweep(Member.surfaceId, Member.positionUVH, candidate, profileId) || !passages.CanMove(Member.memberId, Member.positionUVH, candidate))
                        continue;
                    var replacement = new PathResult
                    {
                        mapId = navigator.Map.mapId,
                        sourceHash = navigator.Map.sourceHash,
                        worldRevision = navigator.Map.worldRevision,
                        navRevision = navigator.NavRevision,
                        status = PathStatus.Success
                    };
                    replacement.waypoints.Add(new PathWaypoint { uvh = Member.positionUVH, surfaceId = Member.surfaceId });
                    replacement.waypoints.Add(new PathWaypoint { uvh = candidate, surfaceId = Member.surfaceId });
                    bool draining = stopping;
                    bool assigned = Assign(replacement);
                    stopping = draining;
                    return assigned;
                }
            }

            return false;
        }

        private bool TryPlanInsideClearance(NavigationSurface narrow)
        {
            if (clearanceRetryDelay > 0)
            {
                clearanceRetryDelay--;
                return false;
            }

            var profile = new NavigationAgentProfile
            {
                profileId = profileId,
                radius = navigator.AgentRadius(profileId)
            };
            Vector2 interior = Vector2.zero;
            foreach (var vertex in narrow.walkPolygonUV)
                interior += vertex;
            interior /= narrow.walkPolygonUV.Count;
            foreach (var connector in navigator.Map.connectors.OrderBy(c => Vector2.Distance(Member.positionUVH, c.entryUVH)))
            {
                bool forward = connector.fromSurfaceId == narrow.surfaceId;
                if (!forward && !(connector.bidirectional && connector.toSurfaceId == narrow.surfaceId))
                    continue;
                string destinationId = forward ? connector.toSurfaceId : connector.fromSurfaceId;
                if (!navigator.Domain.ConnectorOpen(connector, profile) || !navigator.Domain.TrySurface(destinationId, out var destination) || destination.role == SurfaceRole.Stair || destination.role == SurfaceRole.GatePassage)
                    continue;
                Vector2 centre = forward ? connector.entryUVH : connector.exitUVH;
                Vector2 tangent = PortalTangent(narrow, destination, centre);
                float half = connector.width * .5f - profile.radius - .02f;
                if (half <= 0 || tangent.sqrMagnitude < .5f)
                    continue;
                Vector2 outward = new Vector2(-tangent.y, tangent.x);
                if (Vector2.Dot(outward, centre - interior) < 0)
                    outward = -outward;
                float lateral = Mathf.Clamp(Vector2.Dot((Vector2)Member.positionUVH - centre, tangent), -half, half);
                foreach (float offset in new[]
                {
                    lateral,
                    0,
                    .4f,
                    -.4f,
                    .8f,
                    -.8f,
                    1.2f,
                    -1.2f,
                    half,
                    -half
                }

                )
                {
                    Vector2 uv = centre + tangent * Mathf.Clamp(offset, -half, half);
                    Vector3 entry = new Vector3(uv.x, uv.y, narrow.heightModel.At(uv));
                    Vector3 exit = new Vector3(uv.x, uv.y, destination.heightModel.At(uv));
                    Vector2 goalUV = uv + outward * (profile.radius + .1f);
                    Vector3 goal = new Vector3(goalUV.x, goalUV.y, destination.heightModel.At(goalUV));
                    if (Mathf.Abs(entry.z - exit.z) > .02f || !FootCleared(goal, narrow.surfaceId) || !navigator.IsWalkable(exit, destinationId, profileId) || !navigator.IsWalkable(goal, destinationId, profileId) || !navigator.CanSweep(destinationId, exit, goal, profileId) || !passages.CanMove(Member.memberId, exit, goal) || !LocalApproachPlanner.TryPlan(navigator, passages, Member.memberId, narrow.surfaceId, profileId, Member.positionUVH, entry, null, out var approach))
                        continue;
                    // A stopped foot needs a free exit, rather than a return to
                    // its old landing point. Keep the lease until real movement
                    // clears the entire footprint, including the exit substep.
                    var replacement = new PathResult
                    {
                        mapId = navigator.Map.mapId,
                        sourceHash = navigator.Map.sourceHash,
                        worldRevision = navigator.Map.worldRevision,
                        navRevision = navigator.NavRevision,
                        status = PathStatus.Success
                    };
                    foreach (var point in approach)
                        replacement.waypoints.Add(new PathWaypoint { uvh = point, surfaceId = narrow.surfaceId });
                    replacement.waypoints.Add(new PathWaypoint { uvh = exit, surfaceId = destinationId, connectorId = connector.connectorId });
                    replacement.waypoints.Add(new PathWaypoint { uvh = goal, surfaceId = destinationId });
                    bool draining = stopping;
                    bool assigned = Assign(replacement);
                    stopping = draining;
                    return assigned;
                }
            }

            clearanceRetryDelay = 9;
            return false;
        }

        public bool TryPrepareApproach()
        {
            if (Route == null || enteredPassage || Status == PathExecutionStatus.Dead)
                return false;
            bool clear = true;
            Vector3 previous = Member.positionUVH;
            for (int i = next; i < Route.waypoints.Count; i++)
            {
                var point = Route.waypoints[i];
                if (point.surfaceId != Member.surfaceId)
                    break;
                // Do not overtake another moving/queued formation to acquire
                // the portal it needs. Idle physical bodies may be routed around.
                if (!passages.CanMove(Member.memberId, previous, point.uvh, OwnerId, movingBodiesOnly: true))
                    return false;
                clear &= passages.CanMove(Member.memberId, previous, point.uvh, OwnerId);
                previous = point.uvh;
            }

            // A shortcut is traversed before later members are dispatched. It
            // must therefore clear those real bodies too; ignoring this owner
            // can cut across its own front row and hold a portal forever.
            return clear || !SquadRouteOnly && TryPortalApproach(null, 6);
        }

        private bool TryPortalApproach(string ignoreOwner = null, float range = 2)
        {
            if (SquadRouteOnly)
                return false;
            if (portalRetryDelay > 0)
            {
                portalRetryDelay--;
                return false;
            }

            int transition = next;
            while (transition < Route.waypoints.Count && Route.waypoints[transition].surfaceId == Member.surfaceId)
                transition++;
            if (transition >= Route.waypoints.Count - 1)
                return false;
            var portal = Route.waypoints[transition];
            var connector = navigator.Map.connectors.Find(x => x.connectorId == portal.connectorId);
            var profile = new NavigationAgentProfile
            {
                profileId = profileId,
                radius = navigator.AgentRadius(profileId)
            };
            if (connector == null || !navigator.Domain.ConnectorOpen(connector, profile) || occupiedPassage != null && occupiedPassage != PassageKey(navigator.Map, connector) || !navigator.Domain.TrySurface(Member.surfaceId, out var from) || !navigator.Domain.TrySurface(portal.surfaceId, out var to))
                return false;
            bool forward = connector.fromSurfaceId == Member.surfaceId && connector.toSurfaceId == portal.surfaceId;
            if (!forward && !(connector.bidirectional && connector.toSurfaceId == Member.surfaceId && connector.fromSurfaceId == portal.surfaceId))
                return false;
            Vector3 centre = forward ? connector.entryUVH : connector.exitUVH;
            if (Vector2.Distance(Member.positionUVH, centre) > range)
                return false;
            Vector2 tangent = PortalTangent(from, to, centre);
            float half = connector.width * .5f - profile.radius - .02f;
            if (half <= 0 || tangent.sqrMagnitude < .5f)
                return false;
            float lateral = Mathf.Clamp(Vector2.Dot((Vector2)(Member.positionUVH - centre), tangent), -half, half);
            var rejoin = Route.waypoints[transition + 1];
            foreach (float offset in new[]
            {
                lateral,
                0,
                .4f,
                -.4f,
                .8f,
                -.8f,
                1.2f,
                -1.2f,
                half,
                -half
            }

            )
            {
                Vector2 uv = (Vector2)centre + tangent * Mathf.Clamp(offset, -half, half);
                Vector3 entry = new(uv.x, uv.y, from.heightModel.At(uv));
                Vector3 exit = new(uv.x, uv.y, to.heightModel.At(uv));
                if (Mathf.Abs(entry.z - exit.z) > .02f || rejoin.surfaceId != portal.surfaceId || !navigator.IsWalkable(entry, Member.surfaceId, profileId) || !navigator.IsWalkable(exit, portal.surfaceId, profileId) || !passages.CanMove(Member.memberId, exit, rejoin.uvh, ignoreOwner) || !navigator.CanSweep(portal.surfaceId, exit, rejoin.uvh, profileId) || !LocalApproachPlanner.TryPlan(navigator, passages, Member.memberId, Member.surfaceId, profileId, Member.positionUVH, entry, ignoreOwner, out var approach))
                    continue;
                var replacement = new PathResult
                {
                    mapId = Route.mapId,
                    sourceHash = Route.sourceHash,
                    worldRevision = Route.worldRevision,
                    navRevision = Route.navRevision,
                    status = PathStatus.Success
                };
                foreach (var point in approach)
                    replacement.waypoints.Add(new PathWaypoint { uvh = point, surfaceId = Member.surfaceId });
                replacement.waypoints.Add(new PathWaypoint { uvh = exit, surfaceId = portal.surfaceId, connectorId = portal.connectorId });
                for (int i = transition + 1; i < Route.waypoints.Count; i++)
                    replacement.waypoints.Add(Route.waypoints[i]);
                Route = replacement;
                passages.UpdateRoute(Member.memberId, replacement);
                next = 1;
                return true;
            }

            portalRetryDelay = 9;
            return false;
        }

        private static Vector2 PortalTangent(NavigationSurface from, NavigationSurface to, Vector2 centre)
        {
            float distance = float.PositiveInfinity;
            Vector2 tangent = Vector2.zero;
            foreach (var surface in new[]
            {
                from,
                to
            }

            )
                for (int i = 0; i < surface.walkPolygonUV.Count; i++)
                {
                    Vector2 a = surface.walkPolygonUV[i], b = surface.walkPolygonUV[(i + 1) % surface.walkPolygonUV.Count];
                    float candidate = NavGeometry.PointSegmentDistance(centre, a, b);
                    if (candidate < distance)
                    {
                        distance = candidate;
                        tangent = (b - a).normalized;
                    }
                }

            return distance <= .02f ? tangent : Vector2.zero;
        }

        private bool TryLocalDetour()
        {
            if (SquadRouteOnly)
                return false;
            if (DepartureHoldPoint.HasValue && CanDepartHoldPoint != null && !CanDepartHoldPoint())
                return false;
            // Stay on this surface; every leg must clear terrain and current physical bodies.
            // A narrow wall top may need both the waiter and the outgoing unit to use its sides.
            navigator.Domain.TrySurface(Member.surfaceId, out NavigationSurface surface);
            int last = next;
            while (last + 1 < Route.waypoints.Count && Route.waypoints[last + 1].surfaceId == Member.surfaceId && Vector3.Distance(Member.positionUVH, Route.waypoints[last + 1].uvh) <= 2)
                last++;
            for (int rejoin = last; rejoin >= next; rejoin--)
            {
                Vector3 goal = Route.waypoints[rejoin].uvh;
                Vector2 direction = ((Vector2)goal - (Vector2)Member.positionUVH).normalized;
                Vector2 tangent = new Vector2(-direction.y, direction.x);
                foreach (float offset in new[]
                {
                    0.25f,
                    -0.25f,
                    0.3f,
                    -0.3f,
                    0.5f,
                    -0.5f,
                    0.75f,
                    -0.75f
                }

                )
                {
                    Vector2 a = (Vector2)Member.positionUVH + tangent * offset;
                    Vector2 b = (Vector2)goal + tangent * offset;
                    Vector3 first = new Vector3(a.x, a.y, surface.heightModel.At(a));
                    Vector3 second = new Vector3(b.x, b.y, surface.heightModel.At(b));
                    if (!ClearLeg(Member.positionUVH, first) || !ClearLeg(first, second) || !ClearLeg(second, goal))
                        continue;
                    var replacement = new PathResult
                    {
                        mapId = Route.mapId,
                        sourceHash = Route.sourceHash,
                        worldRevision = Route.worldRevision,
                        navRevision = Route.navRevision,
                        status = PathStatus.Success
                    };
                    replacement.waypoints.Add(new PathWaypoint { uvh = Member.positionUVH, surfaceId = Member.surfaceId });
                    replacement.waypoints.Add(new PathWaypoint { uvh = first, surfaceId = Member.surfaceId });
                    replacement.waypoints.Add(new PathWaypoint { uvh = second, surfaceId = Member.surfaceId });
                    for (int i = rejoin; i < Route.waypoints.Count; i++)
                        replacement.waypoints.Add(Route.waypoints[i]);
                    Route = replacement;
                    passages.UpdateRoute(Member.memberId, replacement);
                    next = 1;
                    return true;
                }
            }

            return false;
        }

        private bool ClearLeg(Vector3 from, Vector3 to) => navigator.CanSweep(Member.surfaceId, from, to, profileId) && passages.CanMove(Member.memberId, from, to);
        public void Stop()
        {
            DepartureHoldPoint = null;
            CanDepartHoldPoint = null;
            if (Status == PathExecutionStatus.Dead)
                return;
            if (!enteredPassage)
            {
                CancelIndependentOwner();
                occupiedPassage = null;
                waitingBay = null;
                StopImmediately();
                return;
            }

            // A stop inside a passage drains to a legal exit instead of leaving an invisible reservation or releasing under another unit.
            stopping = true;
            for (int i = next; Route != null && i < Route.waypoints.Count; i++)
            {
                navigator.Domain.TrySurface(Route.waypoints[i].surfaceId, out NavigationSurface surface);
                if (surface.role != SurfaceRole.Stair && surface.role != SurfaceRole.GatePassage && Vector3.Distance(Route.waypoints[i].uvh, Member.positionUVH) > 0.5f)
                    return;
            }

            if (SquadRouteOnly)
            {
                // The regiment owns clearing/replanning. A member may only
                // execute an assigned leg, never search for an exit itself.
                Status = PathExecutionStatus.NeedsReplan;
                return;
            }

            foreach (NavigationSurface surface in navigator.Map.surfaces)
            {
                if (surface.role == SurfaceRole.Stair || surface.role == SurfaceRole.GatePassage)
                    continue;
                foreach (ConnectorDefinition connector in navigator.Map.connectors)
                {
                    if (PassageKey(navigator.Map, connector) != occupiedPassage)
                        continue;
                    Vector2 centre = connector.fromSurfaceId == surface.surfaceId ? connector.entryUVH : connector.exitUVH;
                    if (connector.fromSurfaceId != surface.surfaceId && connector.toSurfaceId != surface.surfaceId)
                        continue;
                    foreach (Vector2 direction in new[]
                    {
                        Vector2.right,
                        Vector2.left,
                        Vector2.up,
                        Vector2.down
                    }

                    )
                    {
                        Vector2 uv = centre + direction * 0.75f;
                        Vector3 goal = new Vector3(uv.x, uv.y, surface.heightModel.At(uv));
                        if (!FootCleared(goal, exitSurfaceId ?? Member.surfaceId))
                            continue;
                        PathResult route = navigator.FindPath(Member.positionUVH, Member.surfaceId, goal, surface.surfaceId, profileId, navigator.NavRevision);
                        if (route.status != PathStatus.Success)
                            continue;
                        Route = route;
                        passages?.UpdateRoute(Member.memberId, route);
                        next = 1;
                        Status = PathExecutionStatus.Moving;
                        return;
                    }
                }
            }

            Status = PathExecutionStatus.Waiting;
        }

        private void StopImmediately()
        {
            Route = null;
            passages?.UpdateRoute(Member.memberId, null);
            Status = PathExecutionStatus.Stopped;
            Member.localState = SquadStatus.Idle;
        }

        private void ReleasePassage()
        {
            string cleared = occupiedPassage;
            passages.LeaveMember(occupiedPassage, Member.memberId);
            if (completeReservationOnExit)
                passages.CompleteOwner(occupiedPassage, OwnerId);
            occupiedPassage = null;
            enteredPassage = false;
            exitPoint = null;
            exitSurfaceId = null;
            Member.transitionConnectorId = null;
            PassageCleared?.Invoke(cleared);
        }

        private void CancelIndependentOwner()
        {
            // Cooperative squad reservations belong to the squad controller,
            // not to an individual member that receives a route or dies.
            if (completeReservationOnExit)
                passages?.CancelOwner(OwnerId);
        }

        private void SetPosition(Vector3 position)
        {
            Vector2 direction = (Vector2)(position - Member.positionUVH);
            if (direction.sqrMagnitude > .00000001f)
                Member.headingUV = direction.normalized;
            Member.positionUVH = position;
        }

        private NavigationSurface NarrowPassageSurface()
        {
            if (occupiedPassage == null)
                return null;
            if (navigator.Domain.TrySurface(occupiedPassage, out var direct) && direct.role == SurfaceRole.Stair)
                return direct;
            return navigator.Domain.TrySurface(occupiedPassage + ":passage", out var gate) && gate.role == SurfaceRole.GatePassage ? gate : null;
        }

        private void MarkFootEnteredPassage()
        {
            if (passages == null || enteredPassage || occupiedPassage == null)
                return;
            var surface = NarrowPassageSurface();
            if (surface != null && Mathf.Abs(surface.heightModel.At(Member.positionUVH) - Member.positionUVH.z) < navigator.AgentRadius(profileId) * surface.heightModel.slopeUV.magnitude + .02f && NavGeometry.CapsuleIntersectsPolygon(Member.positionUVH, Member.positionUVH, navigator.AgentRadius(profileId) + .001f, surface.walkPolygonUV) && passages.EnterMember(occupiedPassage, OwnerId, Member.memberId))
                enteredPassage = true;
        }

        public void RemoveDead()
        {
            passages?.RemoveDeadMember(Member.memberId);
            CancelIndependentOwner();
            passages?.Unregister(Member.memberId);
            occupiedPassage = null;
            enteredPassage = false;
            exitPoint = null;
            exitSurfaceId = null;
            Member.localState = SquadStatus.Dead;
            Route = null;
            Status = PathExecutionStatus.Dead;
        }

        private bool FootCleared(Vector3 position, string surfaceId)
        {
            return navigator.Domain.TrySurface(surfaceId, out NavigationSurface surface) && !NavGeometry.CapsuleIntersectsPolygon(position, position, navigator.AgentRadius(profileId) + 0.01f, surface.walkPolygonUV);
        }
    }
}
