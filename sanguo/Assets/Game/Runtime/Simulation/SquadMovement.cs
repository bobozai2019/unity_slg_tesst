using System;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Simulation
{
    public enum SquadMovementMode
    {
        NeedsReplan = 3, Stopped = 5, Dead = 6, Regiment = 8
    }

    // Production movement has exactly one body and one path per regiment.
    public sealed class SquadMovement
    {
        public SquadState State { get; }
        public FormationLayout Layout { get; }
        public SquadMovementMode Mode { get; private set; } = SquadMovementMode.Regiment;
        public string LastReason { get; private set; } = "";
        public int GlobalPathQueries { get; private set; }
        public int NavigationRefreshes { get; private set; }
        public int AutomaticReplanAttempts { get; private set; }
        internal bool Reserved => motor.Reserved;
        public bool InTransit => motor.Moving && motor.InPassage;
        public bool Arrived => Mode != SquadMovementMode.NeedsReplan && !motor.Moving;
        public PathResult CurrentRoute => motor.CurrentRoute;
        private readonly SurfaceNavigator nav;
        private readonly RegimentBodyMotor motor;
        private bool hasCommand;
        private Vector3 commandTarget;
        private string commandSurface;
        private float replanDelay;
        private int replanRevision = -1;

        public SquadMovement(SurfaceNavigator nav, PassageCoordinator passages, string squadId,
            Vector3 anchor, string surface, Vector2 heading, FormationLayout layout = null, float speed = 2)
            : this(nav, passages, squadId, anchor, surface, heading, layout, speed, false) { }

        internal SquadMovement(SurfaceNavigator nav, PassageCoordinator passages, string squadId,
            Vector3 anchor, string surface, Vector2 heading, FormationLayout layout, float speed, bool eliminated)
        {
            if (nav == null || passages == null || string.IsNullOrWhiteSpace(squadId) || nav.State.squads.ContainsKey(squadId))
                throw new ArgumentException("A unique regiment and navigation owner are required");
            Layout = layout ?? new FormationLayout();
            State = new SquadState { squadId = squadId, unitTypeId = "spearman", agentProfileId = "infantry",
                anchorUVH = anchor, anchorSurfaceId = surface, headingUV = FormationLayout.NormalizeHeading(heading),
                formationId = Layout.Columns + "x" + Mathf.CeilToInt((float)Layout.Count / Layout.Columns) };
            for (int i = 0; i < Layout.Count; i++)
                State.members.Add(new MemberState { memberId = squadId + ":member:" + i, slotIndex = i });
            this.nav = nav.ForSquad(squadId, passages);
            motor = new RegimentBodyMotor(this.nav, passages, State, Layout, speed, !eliminated, eliminated);
            nav.State.squads.Add(squadId, State);
        }

        private SquadMovement(SurfaceNavigator nav, SquadState state, FormationLayout layout, float speed)
        {
            State = JsonUtility.FromJson<SquadState>(JsonUtility.ToJson(state));
            Layout = layout;
            this.nav = nav.ForPlanning(State);
            motor = new RegimentBodyMotor(this.nav, new PassageCoordinator(), State, layout, speed, false);
        }

        public void PrepareNavigation(string anticipatedDestroyedGate = null) => motor.PrepareNavigation(anticipatedDestroyedGate);
        // Only the static, gate-free local arena uses this two-leg cache.
        // Retain exact Unity NavMesh segments and recheck live bodies on every order.
        private PathResult previousLeg, returnLeg;

        internal bool MoveLocal(Vector3 target, bool repeat)
        {
            if (Mode == SquadMovementMode.Dead) return false;
            PathResult route = repeat ? returnLeg : null;
            if (route == null || !motor.CanRepeatGroundLeg(route, target))
            {
                long before = nav.TotalPathQueryCount;
                route = motor.Plan(target, "ground");
                GlobalPathQueries += checked((int)(nav.TotalPathQueryCount - before));
                if (route.status != PathStatus.Success)
                {
                    LastReason = route.reason ?? "";
                    return false;
                }
            }
            if (repeat)
            {
                returnLeg = previousLeg;
                previousLeg = route;
            }
            Commit(route, target, "ground", repeat);
            return true;
        }

        public bool Move(Vector3 target, string surface) => MoveIfFeasible(target, surface, out _);
        public bool MoveIfFeasible(Vector3 target, string surface) => MoveIfFeasible(target, surface, out _);
        public bool MoveIfFeasible(Vector3 target, string surface, out string reason)
        {
            long before = nav.TotalPathQueryCount;
            var preview = PreviewMove(target, surface);
            GlobalPathQueries += checked((int)(nav.TotalPathQueryCount - before));
            reason = preview.reason;
            LastReason = reason;
            if (!preview.accepted)
                return false;
            Commit(preview.route, target, surface);
            reason = "";
            return true;
        }

        internal bool SubmitPreview(FormationMovePreview preview, Vector3 target, string surface)
        {
            if (!CanSubmitPreview(preview, target, surface)) return false;
            Commit(preview.route, target, surface);
            return true;
        }

        internal bool CanSubmitPreview(FormationMovePreview preview, Vector3 target, string surface)
        {
            var route=preview?.route;
            if (Mode == SquadMovementMode.Dead || preview?.accepted != true || route == null ||
                route.status != PathStatus.Success || route.navRevision != nav.NavRevision ||
                route.sourceHash != nav.Map.sourceHash || route.mapId != nav.Map.mapId ||
                route.worldRevision != nav.Map.worldRevision || !nav.HasCurrentDefinition ||
                route.waypoints.Count==0) return false;
            var start=route.waypoints[0];
            var end=route.waypoints[^1];
            if (start.surfaceId!=State.anchorSurfaceId || !start.uvh.Equals(State.anchorUVH) ||
                end.surfaceId!=surface || Vector3.Distance(end.uvh,target)>.002f ||
                !nav.IsWalkable(target,surface)) return false;
            var traffic=nav.CaptureSquadTraffic();
            for (int i=1;i<route.waypoints.Count;i++)
            {
                var a=route.waypoints[i-1];
                var b=route.waypoints[i];
                if (traffic!=null && !traffic.CanSweep(a.uvh,b.uvh,.5f)) return false;
                if (a.surfaceId==b.surfaceId)
                {
                    if (!nav.CanSweep(a.surfaceId,a.uvh,b.uvh)) return false;
                    continue;
                }
                var link=nav.Map.connectors.Find(c=>c.connectorId==b.connectorId);
                if (link==null || Vector3.Distance(a.uvh,b.uvh)>.02f ||
                    !(link.fromSurfaceId==a.surfaceId && link.toSurfaceId==b.surfaceId ||
                        link.bidirectional && link.fromSurfaceId==b.surfaceId && link.toSurfaceId==a.surfaceId) ||
                    Vector3.Distance(link.entryUVH,b.uvh) > link.width*.5f + .001f) return false;
                if (!string.IsNullOrEmpty(link.gateId) && (!nav.State.gates.TryGetValue(link.gateId,out var gate) ||
                    gate.status==GateStatus.Closed || gate.pendingClose && !gate.closingOccupants.Contains(State.squadId)))
                    return false;
            }
            return true;
        }

        private void Commit(PathResult route, Vector3 target, string surface, bool repeat = false)
        {
            motor.Assign(route, repeat);
            commandTarget = target;
            commandSurface = surface;
            hasCommand = true;
            replanDelay = 0;
            Mode = SquadMovementMode.Regiment;
            LastReason = "";
        }

        public FormationMovePreview PreviewMove(Vector3 target, string surface)
        {
            var preview = new FormationMovePreview { phase = "Regiment" };
            if (Mode == SquadMovementMode.Dead)
            {
                preview.reason = "Squad is dead";
                return preview;
            }
            preview.route = motor.Plan(target, surface);
            preview.accepted = preview.route.status == PathStatus.Success;
            preview.reason = preview.route.reason ?? "";
            if (!preview.accepted)
                return preview;
            preview.finalLandings = true;
            Vector2 heading = State.headingUV;
            for (int i = preview.route.waypoints.Count - 1; i > 0; i--)
            {
                Vector2 delta = (Vector2)(preview.route.waypoints[i].uvh - preview.route.waypoints[i - 1].uvh);
                if (delta.sqrMagnitude > .000001f)
                {
                    heading = delta.normalized;
                    break;
                }
            }
            foreach (var member in State.members)
                if (member.localState != SquadStatus.Dead)
                    preview.landings.Add(new FormationLanding { memberId = member.memberId, slotIndex = member.slotIndex,
                        surfaceId = surface, positionUVH = target + (Vector3)Layout.Offset(member.slotIndex, heading) });
            return preview;
        }

        internal static FormationMovePreview PreviewFromState(SurfaceNavigator navigator, SquadState state,
            FormationLayout layout, float speed, Vector3 target, string surface, int stages) =>
            new SquadMovement(navigator, state, layout, speed).PreviewMove(target, surface);

        public bool CanStop(out string reason)
        {
            reason = Mode == SquadMovementMode.Dead ? "Squad is dead" : "";
            return Mode != SquadMovementMode.Dead;
        }

        public bool Stop()
        {
            if (!CanStop(out string reason))
            {
                LastReason = reason;
                return false;
            }
            motor.Stop();
            hasCommand = false;
            Mode = SquadMovementMode.Stopped;
            LastReason = "";
            return true;
        }

        public void Advance(float seconds)
        {
            if (Mode == SquadMovementMode.Dead)
                return;
            motor.Advance(seconds);
            nav.UpdatePendingGates();
            if (!motor.NeedsReplan)
            {
                LastReason = motor.LastReason;
                return;
            }
            Mode = SquadMovementMode.NeedsReplan;
            LastReason = motor.LastReason;
            replanDelay -= seconds;
            if (replanRevision != nav.NavRevision)
                replanDelay = 0;
            if (!hasCommand || replanDelay > 0)
                return;
            replanDelay = 1;
            replanRevision = nav.NavRevision;
            AutomaticReplanAttempts++;
            NavigationRefreshes++;
            MoveIfFeasible(commandTarget, commandSurface, out _);
        }

#if UNITY_EDITOR || SANGUO_GM
        internal void RefillLivingSquad()
        {
            if (Mode == SquadMovementMode.Dead) throw new InvalidOperationException("整队已阵亡");
            foreach (var member in State.members) member.localState = State.state;
            State.hp = State.members.Count * 100;
            motor.ProjectMembers();
        }
#endif
        public bool RemoveMember(string memberId)
        {
            var member = State.members.Find(x => x.memberId == memberId);
            if (member == null || member.localState == SquadStatus.Dead)
                return false;
            member.localState = SquadStatus.Dead;
            if (State.members.TrueForAll(x => x.localState == SquadStatus.Dead))
            {
                hasCommand = false;
                motor.Kill();
                State.hp = 0;
                Mode = SquadMovementMode.Dead;
                nav.UpdatePendingGates();
            }
            return true;
        }
    }
}
