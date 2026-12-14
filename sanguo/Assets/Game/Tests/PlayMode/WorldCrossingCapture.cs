#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit("Foreground P5")]
        public IEnumerator SeamCamera() => Crossing(false,false);
        [UnityTest, Explicit("Foreground P5")]
        public IEnumerator SeamMarch() => Crossing(true,false);
        [UnityTest, Explicit("Foreground P5 long"), Timeout(900000)]
        public IEnumerator CircuitCamera() => Crossing(false,true);
        [UnityTest, Explicit("Foreground P5 long"), Timeout(900000)]
        public IEnumerator CircuitMarch() => Crossing(true,true);

        [UnityTest, Explicit("Foreground parked regiment")]
        public IEnumerator SeamDetour() => Crossing(true,false,true);

        [UnityTest, Explicit("Functional crossing only"), Timeout(180000)]
        public IEnumerator DiagnosticDetour() => Crossing(true,false,true,true);

        private IEnumerator Crossing(bool march,bool circuit,bool detour=false,bool diagnostic=false)
        {
            var folder=Output(diagnostic ? "background-p5-detour" : detour ? "p5-detour" : "p5-"+(circuit?"long":"short")+(march?"-march":"-camera"));
            var game=EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();
            bool Focused()=>Application.isFocused && EditorWindow.focusedWindow==game &&
                UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            using var process=System.Diagnostics.Process.GetCurrentProcess();
            var session=troops.Session;
            var origin=troops.Arena.grid.Origin;
            var u=session.units[0];
            // Keep the short unimpeded crossing outside the expanded south wall.
            Vector2 a=circuit ? new(264,470) : new(325,473);
            Vector2 b=circuit ? new(396,470) : new(335,473);
            if (detour)
            {
                a = new Vector2(319,470);
                b = new Vector2(341,470);
                var park = new Vector2(330,470)-origin;
                Assert.IsTrue(session.Order(1,park,"ground"));
                for (int i=0;i<750 && !session.units[1].motor.Arrived;i++) session.Step();
                Assert.Less(Vector2.Distance(session.units[1].position,park),.05f);
            }
            if(march)
            {
                Assert.IsTrue(session.Order(0,a-origin,"ground"));
                for(int i=0;i<2000 && !u.motor.Arrived;i++) session.Step();
                Assert.Less(Vector2.Distance(u.position,a-origin),.05f);
            }
            else troops.enabled=false;
            world.FlyTo(new Vector3(a.x,0,a.y),16,Sanguo.Streaming.BiomeWorldStreaming.FocusTarget.SystemCity);
            yield return FocusReady(game,diagnostic);
            Assert.IsTrue((diagnostic || Focused()) && world.ViewReady);
            var trace=new List<string>(32000);
            trace.Add("time,ms,focus,x,z,unitX,unitZ,tick,visible,loads,releases,requests,prepared,retrying,leases,failures,nav,regions,resident,allocated,lap");
            double begin=Now, previous=begin, drained=-1, waiting=-1;
            int lap=0;
            bool forward=true,issued=false;
            Vector2 point=a;
            long memory=0,allocated=0;
            var markers=new List<string>();
            long rebuilds = session.nav.TopologyGraphBuildCount;
            int crossings = 0;
            try
            {
                while(circuit ? lap<3 : previous-begin<75)
                {
                    double elapsed=previous-begin;
                    if(elapsed>852) Assert.Fail("Circuit timeout");
                    if(elapsed>=15)
                    {
                        Vector2 goal=forward ? b : a;
                        if(!issued)
                        {
                            if(march) Assert.IsTrue(session.Order(0,goal-origin,"ground"),u.motor.LastReason);
                            if (detour)
                                markers.Add($"time={elapsed:F4} target={goal.x} builds={session.nav.TopologyGraphBuildCount-rebuilds} regions={string.Join(",",session.nav.LastBakeReport.rebuiltRegionIds)}");
                            issued=true;
                        }
                        point=Vector2.MoveTowards(point,goal,Time.deltaTime*2);
                        if(point==goal && (!march || u.motor.Arrived))
                        {
                            if(march) Assert.Less(Vector2.Distance(u.position,goal-origin),.05f);
                            crossings++;
                            if(!forward && circuit)
                            {
                                if(waiting<0) waiting=Now;
                                bool clear=world.ViewReady && world.Requests+world.Prepared+world.Retrying==0;
                                if(!clear) drained=-1;
                                else if(drained<0) drained=Now;
                                if(Now-waiting>15) Assert.Fail("Queue timeout");
                                if(drained>=0 && Now-drained>Sanguo.Streaming.BiomeWorldStreaming.KeepSeconds+.1f)
                                {
                                    markers.Add($"lap={++lap} elapsed={elapsed:F3} tiles={world.LoadedTiles} leases={world.Leases} nav={session.nav.CachedTopologyGraphCount} resident={Resident(process.Handle)} allocated={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
                                    waiting=drained=-1;
                                    forward=true;
                                    issued=false;
                                }
                            }
                            else { forward=!forward; issued=false; }
                        }
                        var focus=world.Focus;
                        view.transform.position+=new Vector3(point.x-focus.x,0,point.y-focus.z);
                    }
                    yield return null;
                    double now=Now;
                    if(trace.Count%60==1)
                    {
                        memory=Resident(process.Handle);
                        allocated=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                    }
                    var actual=world.Focus;
                    var pos=origin+(Vector2)u.position;
                    trace.Add(System.FormattableString.Invariant($"{now-begin:F6},{(now-previous)*1000:F4},{(Focused()?1:0)},{actual.x:F3},{actual.z:F3},{pos.x:F3},{pos.y:F3},{session.Tick},{world.LoadedTiles},{world.Installed},{world.Released},{world.Requests},{world.Prepared},{world.Retrying},{world.Leases},{world.Failures},{session.nav.CachedTopologyGraphCount},{session.nav.LastBakeReport.rebuiltRegionIds.Count},{memory},{allocated},{lap}"));
                    previous=now;
                }
            }
            finally
            {
                File.WriteAllLines(Path.Combine(folder,"crossing.csv"),trace);
                File.WriteAllLines(Path.Combine(folder,"laps.txt"),markers);
            }
            if (!diagnostic && detour) Assert.IsFalse(trace.Exists(row=>row.Split(',')[2]=="0"),"Lost foreground");
            var scene=world.gameObject.scene;
            if (detour)
            {
                Assert.Greater(session.nav.TopologyGraphBuildCount,rebuilds);
                Assert.GreaterOrEqual(crossings,4);
            }
            var empty=SceneManager.CreateScene("PostJourney");
            SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            Assert.Zero(world.Requests+world.Prepared+world.Leases+world.Retrying);
            Assert.Zero(session.nav.CachedTopologyGraphCount);
            Assert.AreEqual(world.Installed,world.Released);
            File.AppendAllText(Path.Combine(folder,"laps.txt"),$"released={world.Released} requests={world.Requests} leases={world.Leases} nav={session.nav.CachedTopologyGraphCount}\n");
        }
    }
}
#endif
