#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit("P4 motion")]
        public IEnumerator FieldMotion() => Sample("motion");

        [UnityTest, Explicit("P4 diagnostic")]
        public IEnumerator MemoryFieldMotion() => Sample("motion",true);

        [UnityTest, Explicit("P4 casualties")]
        public IEnumerator Attrition() => Sample("attrition");

        private sealed class FieldCapture
        {
            private readonly CityBaselineTests test;
            private readonly LocalBattleSession session;
            private readonly bool fighting;
            private int start=-1,firstHit=-1,peak,firstDeath=-1,peakCorpses;
            private int left,right,previous=162;
            private bool wall,passage,up,down;
            private readonly List<string> rows=new(5000);
            private readonly Vector3 wallGoal;
            private readonly int[] pursue={2,3};
            private readonly int[] retry=new int[2];

            public FieldCapture(CityBaselineTests test,bool fighting)
            {
                this.test=test;
                this.fighting=fighting;
                session=test.troops.Session;
                rows.Add("seconds,ms,tick,start,alive,moving,attacking,visible,drawn,flags,corpses,pairs,filtered,sweeps,replans,stepTicks,casualties,outcome,region0,region1,queries,bakes");
                var area=session.nav.Map.surfaces.Single(s=>s.surfaceId=="frontier:wall-2");
                Vector2 center=Vector2.zero;
                foreach(var p in area.walkPolygonUV) center+=p/area.walkPolygonUV.Count;
                wallGoal=new Vector3(center.x,center.y,4);
                session.nav.PrepareForQueries();
                if(fighting)
                {
                    for(int i=0;i<2;i++)
                    {
                        var enemy=session.units[2+i];
                        Move(i,enemy.position+Vector3.up*5.8f);
                    }
                    test.world.FlyTo(test.troops.WorldPoint(new Vector3(32,16)),30);
                }
                else
                {
                    Move(0,new Vector3(49,30));
                    Move(1,new Vector3(18,21));
                    test.world.FlyTo(test.troops.WorldPoint(new Vector3(32,37)),44);
                }
            }

            private void Move(int id,Vector3 point,string region="ground")
            {
                Assert.IsTrue(session.Order(id,point,region),$"squad {id} {point} {region} {session.units[id].motor.LastReason}");
            }

            public void Advance(double time)
            {
                if(time<15 || session.Result!=LocalBattleSession.Outcome.Running) return;
                if(start<0)
                {
                    start=session.Tick;
                    foreach(var unit in session.units)
                    {
                        Assert.IsTrue(unit.motor.Arrived);
                        Assert.AreEqual(unit.team==1 ? 36 : 18,unit.count);
                    }
                    if(fighting)
                    {
                        for(int i=0;i<2;i++) Move(i,session.units[2+i].position+Vector3.up*2);
                        return;
                    }
                }
                if(fighting)
                {
                    for(int i=0;i<2;i++)
                    {
                        var u=session.units[i];
                        if(u.count<=0 || !u.motor.Arrived || u.action==2 || session.Tick<retry[i]) continue;
                        if(session.units[pursue[i]].count==0)
                        {
                            int nearest=-1;
                            float best=float.MaxValue;
                            for(int j=2;j<session.units.Length;j++)
                            {
                                var enemy=session.units[j];
                                float d=(enemy.position-u.position).sqrMagnitude;
                                if(enemy.count<=0 || d>=best) continue;
                                nearest=j;
                                best=d;
                            }
                            if(nearest<0) continue;
                            pursue[i]=nearest;
                        }
                        int id=pursue[i];
                        var orders=new HexOrderPreview(session,new Vector2(test.troops.Arena.OriginX,test.troops.Arena.OriginZ));
                        var plan=orders.Plan(i,default,id);
                        orders.Submit(i,plan);
                        retry[i]=session.Tick+30;
                    }
                    return;
                }
                var a=session.units[0];
                var b=session.units[1];
                if(a.motor.Arrived)
                {
                    switch(left++%4)
                    {
                        case 0: Move(0,new Vector3(49,39));break;
                        case 1: Move(0,new Vector3(48.5f,46));break;
                        case 2: Move(0,wallGoal,"frontier:wall-2");break;
                        case 3: Move(0,new Vector3(48.5f,46));left=0;break;
                    }
                }
                if(b.motor.Arrived)
                {
                    switch(right++%4)
                    {
                        case 0: case 2: Move(1,new Vector3(15,32,3),"ridge:top");break;
                        case 1: Move(1,new Vector3(9,43));break;
                        case 3: Move(1,new Vector3(18,21));break;
                    }
                }
            }

            public void Record(double elapsed,double interval)
            {
                int alive=0,moving=0,replans=0;
                foreach(var u in session.units)
                {
                    alive+=u.count;
                    if(!u.motor.Arrived) moving++;
                    replans+=u.motor.AutomaticReplanAttempts;
                }
                int killed=previous-alive;
                previous=alive;
                peak=Mathf.Max(peak,killed);
                if(killed>0 && firstHit<0) firstHit=session.Tick-start;
                var view=test.troops;
                peakCorpses=Mathf.Max(peakCorpses,view.DrawnCorpses);
                if(view.DrawnCorpses>0 && firstDeath<0) firstDeath=session.Tick-start;
                string a=session.units[0].motor.State.anchorSurfaceId;
                string b=session.units[1].motor.State.anchorSurfaceId;
                wall|=a=="frontier:wall-2";
                passage|=a=="frontier:south:passage";
                up|=b=="ridge:south";
                down|=b=="ridge:north";
                rows.Add(System.FormattableString.Invariant($"{elapsed},{interval},{session.Tick},{start},{alive},{moving},{session.Attacking},{view.VisibleSoldiers},{view.DrawnSoldiers},{view.DrawnFlags},{view.DrawnCorpses},{session.ContactPairs},{session.FilteredPairs},{session.ContactSweeps},{replans},{session.StepTicks},{killed},{session.Result},{a},{b},{session.nav.TotalPathQueryCount},{session.nav.TopologyGraphBuildCount}"));
            }

            public void Finish(string folder)
            {
                File.WriteAllLines(Path.Combine(folder,"field.csv"),rows);
                Debug.Log($"P4 start={start} tick={session.Tick} hit={firstHit} death={firstDeath} peak={peak} corpses={peakCorpses} wall={wall} gate={passage} south={up} north={down}");
                if(fighting)
                {
                    Assert.AreEqual(20,firstHit);
                    Assert.Positive(firstDeath);
                    Assert.Positive(peak);
                    Assert.Positive(peakCorpses);
                    if(session.Result==LocalBattleSession.Outcome.Running) Assert.GreaterOrEqual(session.Tick-start,1199);
                }
                else
                {
                    Assert.IsTrue(wall && passage && up && down);
                    Assert.AreEqual(162,previous);
                }
            }
        }
    }
}
#endif
