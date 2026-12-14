using System;
using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Simulation
{
    public sealed class WorldSessionState : IDisposable
    {
        internal sealed class Regiment
        {
            public string id, surface, targetId, goalSurface;
            public Vector3 sourceOrigin, anchor, goal;
            public Vector3 World => sourceOrigin + anchor;
            public Vector2 heading;
            public int count, nextStrike, lastHit;
            public int[] deaths;
            public Vector3[] frozen;
            public string[] deathSurfaces;
            public bool marching;
        }

        internal sealed class Snapshot
        {
            public int tick, revision, permission;
            public readonly Dictionary<string,Regiment> roster = new();
            public readonly Dictionary<string,GateState> gates = new();

            public Snapshot Copy()
            {
                var copy = new Snapshot { tick=tick, revision=revision, permission=permission };
                foreach (var entry in roster) copy.roster.Add(entry.Key,entry.Value);
                foreach (var entry in gates) copy.gates.Add(entry.Key,entry.Value);
                return copy;
            }

            public static string Identity(int id) => id<2 ? "player:"+id : "frontier:guard:"+(id-2);

            public static Vector3 Origin(LocalBattleArena arena) => new(arena.OriginX,arena.OriginZ,0);

            public void Capture(LocalBattleSession field,LocalBattleArena arena)
            {
                tick=field.Tick;
                revision=field.nav.NavRevision;
                permission=field.nav.PermissionRevision;
                foreach(var item in field.nav.State.gates)
                    gates[item.Key]=JsonUtility.FromJson<GateState>(JsonUtility.ToJson(item.Value));
                Vector3 origin=Origin(arena);
                foreach (var unit in field.units)
                {
                    var state=unit.motor.State;
                    var route=unit.motor.CurrentRoute;
                    var record=new Regiment
                    {
                        id=state.squadId, surface=state.anchorSurfaceId,
                        sourceOrigin=origin, anchor=state.anchorUVH, heading=state.headingUV,
                        count=unit.count, nextStrike=unit.nextStrike, lastHit=unit.lastHit,
                        deaths=(int[])unit.deaths.Clone(), frozen=new Vector3[unit.deaths.Length],
                        deathSurfaces=new string[unit.deaths.Length],
                        targetId=unit.target>=0 ? field.units[unit.target].motor.State.squadId : null,
                        marching=!unit.motor.Arrived && route!=null && route.waypoints.Count>0
                    };
                    if (record.marching)
                    {
                        var end=route.waypoints[^1];
                        record.goal=end.uvh;
                        record.goalSurface=end.surfaceId;
                    }
                    foreach(var member in state.members)
                    {
                        if(member.localState!=SquadStatus.Dead) continue;
                        record.frozen[member.slotIndex]=member.positionUVH;
                        record.deathSurfaces[member.slotIndex]=member.surfaceId;
                    }
                    roster[record.id]=record;
                }
            }
        }

        private Snapshot saved = new();
        public LocalBattleSession Active { get; private set; }
        public LocalBattleArena Arena { get; private set; }
        public int Epoch => Active?.Epoch ?? 0;
        public string LastError { get; private set; }
        private bool switching;

        public bool Switch(Func<LocalBattleArena> build, bool guards, Func<bool> commit,
            int expectedEpoch, bool relocating=true)
        {
            if (switching || Epoch!=expectedEpoch) return Fail("STALE_SESSION");
            var old=Active;
            if (old!=null && relocating && !old.CanRelocate) return Fail("PASSAGE_OCCUPIED");
            switching=true;
            LocalBattleSession candidate=null;
            try
            {
                var copy=saved.Copy();
                if (old!=null) copy.Capture(old,Arena);
                var arena=build();
                if (arena==null) return Fail("MISSING_ARENA");
                candidate=LocalBattleSession.Resume(arena,copy,guards,relocating);
                if (Active!=old || Epoch!=expectedEpoch || old!=null &&
                    (old.Tick!=copy.tick || old.nav.NavRevision!=copy.revision || old.nav.PermissionRevision!=copy.permission ||
                    relocating && !old.CanRelocate)) return Fail("STALE_SESSION");
                if (!commit()) return Fail("SAVE_FAILED");
                Active=candidate;
                candidate=null;
                Arena=arena;
                saved=copy;
                LastError=null;
                old?.Dispose();
                return true;
            }
            catch (Exception e)
            {
                if (Active!=old) throw;
                return Fail(e.Message);
            }
            finally
            {
                candidate?.Dispose();
                switching=false;
            }
        }

        private bool Fail(string reason)
        {
            LastError=reason;
            return false;
        }

        public void Dispose()
        {
            Active?.Dispose();
            Active=null;
            Arena=null;
            saved=new Snapshot();
        }
    }
}
