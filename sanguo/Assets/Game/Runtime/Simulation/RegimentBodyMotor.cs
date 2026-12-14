using System;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Simulation
{
    // Only this body follows a path. Visible members are a rigid projection,
    // not navigation agents, and can overlap terrain outside the body footprint.
    public sealed class RegimentBodyMotor
    {
        public const float Radius = .5f;
        public SquadState State { get; }
        public FormationLayout Layout { get; }
        public string LastReason { get; private set; } = "";
        internal bool Reserved => lease?.Reserved == true;
        public bool Moving => route != null && !NeedsReplan;
        public PathResult CurrentRoute => Moving ? route : null;
        public bool NeedsReplan { get; private set; }
        public bool InPassage => navigator.Domain.TrySurface(State.anchorSurfaceId, out var surface) &&
            (surface.role == SurfaceRole.Stair || surface.role == SurfaceRole.GatePassage);
        private readonly SurfaceNavigator navigator;
        private readonly PassageCoordinator passages;
        private readonly MemberState body;
        private readonly float speed;
        private PathResult route;
        private readonly RegimentRouteLease lease;
        private int next;

        internal RegimentBodyMotor(SurfaceNavigator source, PassageCoordinator passages, SquadState state,
            FormationLayout layout, float speed, bool register, bool eliminated = false)
        {
            if (source == null || passages == null || state == null || layout == null || !float.IsFinite(speed) || speed <= 0)
                throw new ArgumentException("Invalid regiment body dependencies");
            State = state;
            Layout = layout;
            this.speed = speed;
            this.passages = passages;
            navigator = source.WithFootprint(new NavigationAgentProfile { profileId = state.agentProfileId, radius = Radius });
            if (!eliminated && !navigator.IsWalkable(state.anchorUVH, state.anchorSurfaceId, state.agentProfileId))
                throw new ArgumentException("Illegal one-cell regiment anchor");
            if (register && !passages.CaptureOtherSquads(state.squadId).CanSweep(state.anchorUVH, state.anchorUVH, Radius))
                throw new ArgumentException("One-cell regiment spawn overlaps another body");
            state.movementFootprintRadius = Radius;
            body = new MemberState { memberId = state.squadId + ":regiment-body", positionUVH = state.anchorUVH,
                surfaceId = state.anchorSurfaceId, headingUV = state.headingUV };
            if (register)
                passages.Register(body, Radius, state.squadId);
            lease = register ? new RegimentRouteLease(navigator, passages, state.squadId, state.agentProfileId) : null;
            ProjectMembers();
        }

        public void PrepareNavigation(string gate)
        {
            navigator.PrepareForQueries(State.agentProfileId, prepareTraffic: true);
            if (gate != null)
                navigator.PrepareGateDestruction(gate, State.agentProfileId, prepareTraffic: true);
        }

        public PathResult Plan(Vector3 target, string surface)
        {
            SurfaceNavigator planning = NeedsReplan && LastReason == "REGIMENT_BODY_BLOCKED" ? navigator.ForTrafficDetour() : navigator;
            bool gateSnapshot = false;
            foreach (var gate in navigator.State.gates.Values)
            {
                if (!gate.pendingClose || gate.closingOccupants.Contains(State.squadId))
                    continue;
                if (!gateSnapshot)
                {
                    planning = planning.ForPlanning(State);
                    gateSnapshot = true;
                }
                // Non-occupants plan around a closing gate. The live gate stays
                // open until its original occupying regiment has left.
                planning.State.gates[gate.gateId].status = GateStatus.Closed;
                planning.State.gates[gate.gateId].pendingClose = false;
            }
            return planning.FindPath(State.anchorUVH, State.anchorSurfaceId, target, surface,
                State.agentProfileId, navigator.NavRevision);
        }

        internal bool CanRepeatGroundLeg(PathResult leg, Vector3 target)
        {
            if (NeedsReplan || Moving || !navigator.HasCurrentDefinition || navigator.State.gates.Count != 0 ||
                leg.navRevision != navigator.NavRevision || leg.waypoints.Count < 2 ||
                body.surfaceId != "ground" || !leg.waypoints[0].uvh.Equals(body.positionUVH) ||
                !leg.waypoints[leg.waypoints.Count - 1].uvh.Equals(target)) return false;
            for (int i = 1; i < leg.waypoints.Count; i++)
            {
                var a = leg.waypoints[i - 1];
                var b = leg.waypoints[i];
                if (a.surfaceId != "ground" || b.surfaceId != "ground" ||
                    !passages.CanMove(body.memberId, a.uvh, b.uvh, State.squadId)) return false;
            }
            return true;
        }

        public void Assign(PathResult planned, bool localRepeat = false)
        {
            if (planned == null || planned.status != PathStatus.Success || planned.navRevision != navigator.NavRevision)
                throw new ArgumentException("A current successful body route is required");
            lease?.Assign(planned, body.positionUVH, body.surfaceId, localRepeat);
            route = planned;
            next = 1;
            NeedsReplan = false;
            LastReason = "";
            State.state = SquadStatus.Moving;
            body.localState = SquadStatus.Moving;
            passages.UpdateRoute(body.memberId, route);
            ProjectMembers();
        }

        public void Stop()
        {
            lease?.Hold(body.positionUVH, body.surfaceId);
            route = null;
            NeedsReplan = false;
            LastReason = "";
            body.localState = SquadStatus.Idle;
            passages.UpdateRoute(body.memberId, null);
            passages.CancelOwner(State.squadId);
            if (State.state != SquadStatus.Dead)
                State.state = SquadStatus.Idle;
            ProjectMembers();
        }

        public void Kill()
        {
            Stop();
            lease?.Remove();
            passages.Unregister(body.memberId);
            body.localState = SquadStatus.Dead;
            State.state = SquadStatus.Dead;
        }

        public void Advance(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds < 0 || seconds > 1)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (route == null || NeedsReplan)
                return;
            if (!navigator.HasCurrentDefinition || route.navRevision != navigator.NavRevision)
            {
                Block("STALE_NAV");
                return;
            }
            if (lease != null && !lease.TryAcquire(seconds))
            {
                LastReason = "REGIMENT_TRAFFIC_WAIT";
                State.state = body.localState = SquadStatus.Waiting;
                ProjectMembers();
                return;
            }
            LastReason = "";
            float budget = speed * seconds;
            // Route segments and their portal clearances were validated once
            // by the one-cell planner. A navigation revision invalidates them
            // before execution; only live regiment-body traffic is checked here.
            while (next < route.waypoints.Count)
            {
                var target = route.waypoints[next];
                if (target.surfaceId != body.surfaceId)
                {
                    var connector = FindConnector(target.connectorId);
                    bool linked = connector != null &&
                        (connector.fromSurfaceId == body.surfaceId && connector.toSurfaceId == target.surfaceId ||
                         connector.bidirectional && connector.toSurfaceId == body.surfaceId && connector.fromSurfaceId == target.surfaceId);
                    if (!linked || Vector3.Distance(body.positionUVH, target.uvh) > .02f)
                    {
                        Block("INVALID_REGIMENT_PORTAL");
                        return;
                    }
                    if (navigator.Domain.TrySurface(target.surfaceId, out var destination) && destination.role == SurfaceRole.GatePassage)
                    {
                        var gate = navigator.State.gates.TryGetValue(destination.surfaceId.EndsWith(":passage", StringComparison.Ordinal) ? destination.surfaceId.Substring(0, destination.surfaceId.Length - 8) : "", out var value) ? value : null;
                        if (gate != null && (gate.status == GateStatus.Closed || gate.pendingClose && !gate.closingOccupants.Contains(State.squadId)))
                        {
                            Block("GATE_CLOSING");
                            return;
                        }
                    }
                    body.surfaceId = target.surfaceId;
                    bool onTransition = navigator.Domain.TrySurface(target.surfaceId, out var entered) &&
                        (entered.role == SurfaceRole.Stair || entered.role == SurfaceRole.GatePassage);
                    body.transitionConnectorId = onTransition ? target.connectorId : null;
                    body.transitionProgress = onTransition ? 1 : 0;
                    next++;
                    continue;
                }
                float distance = Vector3.Distance(body.positionUVH, target.uvh);
                if (distance < .00001f)
                {
                    next++;
                    continue;
                }
                if (budget <= .000001f)
                    break;
                Vector3 to = Vector3.MoveTowards(body.positionUVH, target.uvh, budget);
                float moved = Vector3.Distance(body.positionUVH, to);
                // At a sloped waypoint a residual budget can be smaller than
                // one float ULP at world coordinates. Do not spin forever when
                // MoveTowards rounds back to the same position.
                if (moved <= .000001f)
                    break;
                foreach (var gate in navigator.State.gates.Values)
                    if (gate.pendingClose && !gate.closingOccupants.Contains(State.squadId) &&
                        navigator.GateTouches(gate.gateId, to, body.surfaceId, Radius))
                    {
                        Block("GATE_CLOSING");
                        return;
                    }
                if (!passages.CanMove(body.memberId, body.positionUVH, to, State.squadId))
                {
                    Block("REGIMENT_BODY_BLOCKED");
                    return;
                }
                Vector2 heading = (Vector2)(to - body.positionUVH);
                if (heading.sqrMagnitude > .000001f)
                    body.headingUV = heading.normalized;
                budget -= moved;
                body.positionUVH = to;
                lease?.Advance(moved);
                if (Vector3.Distance(to, target.uvh) < .00001f)
                    next++;
            }
            State.anchorUVH = body.positionUVH;
            State.anchorSurfaceId = body.surfaceId;
            State.headingUV = body.headingUV;
            if (next >= route.waypoints.Count)
            {
                Stop();
                return;
            }
            State.state = SquadStatus.Moving;
            body.localState = SquadStatus.Moving;
            ProjectMembers();
        }

        private ConnectorDefinition FindConnector(string id)
        {
            foreach (var connector in navigator.Map.connectors)
                if (connector.connectorId == id) return connector;
            return null;
        }

        private void Block(string reason)
        {
            lease?.Hold(body.positionUVH, body.surfaceId);
            // Project any progress made earlier in this same step before
            // reporting a blocked body; members must never lag the anchor.
            State.anchorUVH = body.positionUVH;
            State.anchorSurfaceId = body.surfaceId;
            State.headingUV = body.headingUV;
            LastReason = reason;
            NeedsReplan = true;
            passages.UpdateRoute(body.memberId, null);
            State.state = SquadStatus.Waiting;
            body.localState = SquadStatus.Waiting;
            ProjectMembers();
        }

        internal void ProjectMembers()
        {
            Vector2 direction = FormationLayout.NormalizeHeading(State.headingUV);
            foreach (var member in State.members)
            {
                if (member.localState == SquadStatus.Dead)
                    continue;
                member.positionUVH = State.anchorUVH + (Vector3)Layout.OffsetNormalized(member.slotIndex, direction);
                member.surfaceId = State.anchorSurfaceId;
                member.headingUV = State.headingUV;
                member.transitionConnectorId = body.transitionConnectorId;
                member.transitionProgress = body.transitionProgress;
                member.localState = State.state;
            }
        }
    }
}
