using System;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Simulation
{
    public sealed class HexOrderPreview
    {
        private readonly LocalBattleSession session;
        private readonly Vector2 origin;
        private readonly Vector3[] positions;
        private readonly int[] strengths;
        private readonly string[] regions;
        private readonly bool[] stationary;
        private int occupancy, targetRevision;
        private int selected = -1, enemy = -1;
        private MarchVersion version;
        private MarchTarget current;
        private FormationMovePreview preview;
        public int Computations { get; private set; }
        public int Reuses { get; private set; }
        public int AttackAttempts { get; private set; }
        public Vector3 Destination { get; private set; }
        public string Surface { get; private set; }
        public MarchTarget Target => current;

        public HexOrderPreview(LocalBattleSession session, Vector2 origin)
        {
            this.session = session;
            this.origin = origin;
            int n = session.units.Length;
            positions = new Vector3[n];
            strengths = new int[n];
            regions = new string[n];
            stationary = new bool[n];
        }

        private MarchVersion Snapshot(int target)
        {
            for (int i=0;i<positions.Length;i++)
            {
                var unit = session.units[i];
                var state = unit.motor.State;
                if (positions[i].Equals(state.anchorUVH) && strengths[i] == unit.count &&
                    regions[i] == state.anchorSurfaceId && stationary[i] == unit.motor.Arrived) continue;
                positions[i]=state.anchorUVH;
                regions[i]=state.anchorSurfaceId;
                strengths[i]=unit.count;
                stationary[i]=unit.motor.Arrived;
                occupancy++;
                if (target == i) targetRevision++;
            }
            var nav=session.nav;
            return new MarchVersion(session.Epoch,nav.Map.worldRevision,nav.NavRevision,nav.PermissionRevision,occupancy,targetRevision);
        }

        public FormationMovePreview Plan(int squad, MarchTarget point, int target = -1)
        {
            if (session.Result != LocalBattleSession.Outcome.Running ||
                (uint)squad >= LocalBattleSession.PlayerSquads || target >= positions.Length ||
                session.units[squad].count <= 0 || (target>=0 && session.units[target].count<=0)) return null;
            if(!session.nav.ReadyForOrder)
            {
                Reset();
                return null;
            }
            var next=Snapshot(target);
            if (target>=0)
            {
                var state=session.units[target].motor.State;
                point=new MarchTarget(HitKind.Unit,regions[target],state.squadId,
                    origin+(Vector2)state.anchorUVH,state.anchorUVH.z,origin);
            }
            if (point.Kind == HitKind.None || point.Kind == HitKind.Gatehouse) return null;
            if (selected==squad && enemy==target && version.Equals(next) && current.Kind==point.Kind &&
                current.RegionId==point.RegionId && current.ObjectId==point.ObjectId &&
                current.Hex.Cell.Equals(point.Hex.Cell) && current.FineKey==point.FineKey)
            {
                Reuses++;
                return preview;
            }
            Computations++;
            current=point;
            selected=squad;
            enemy=target;
            version=next;
            Surface=point.RegionId;
            var motor=session.units[squad].motor;
            Destination=point.UVH;
            if (target < 0) return preview=CheckedPreview(motor);
            preview=null;
            if (!session.nav.Domain.TrySurface(Surface,out var area)) return null;
            Vector2 approach=((Vector2)(positions[squad]-positions[target])).normalized*3.2f;
            for (int i=0;i<3;i++)
            {
                AttackAttempts++;
                Vector2 p=(Vector2)positions[target]+(Vector2)(Quaternion.AngleAxis(i==0 ? 0 : i==1 ? 38 : -38,Vector3.forward)*(Vector3)approach);
                Destination=new Vector3(p.x,p.y,area.heightModel.At(p));
                if (!session.nav.CanSweep(Surface,Destination,positions[target])) continue;
                preview=CheckedPreview(motor);
                if (preview.accepted) break;
            }
            return preview;
        }

        private FormationMovePreview CheckedPreview(SquadMovement motor)
        {
            var result = motor.PreviewMove(Destination, Surface);
            if (result.accepted && !motor.CanSubmitPreview(result, Destination, Surface))
            {
                result.accepted = false;
                result.reason = "ROUTE_BLOCKED";
            }
            return result;
        }

        public bool Submit(int squad, FormationMovePreview candidate)
        {
            if (!session.nav.ReadyForOrder || selected != squad || candidate == null || !ReferenceEquals(preview,candidate) ||
                !candidate.accepted || !version.Equals(Snapshot(enemy))) return false;
            bool accepted=session.Submit(squad,Destination,Surface,candidate);
            if (accepted) Reset();
            return accepted;
        }

        public void Reset()
        {
            selected=enemy=-1;
            preview=null;
        }
    }
}
