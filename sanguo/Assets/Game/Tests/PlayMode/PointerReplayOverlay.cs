#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Simulation;
using Sanguo.Navigation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class PointerReplayOverlay : MonoBehaviour
    {
        public int request = -1;
        public double shown;
        public Camera view;
        public LocalBattleArena arena;
        public PathResult path;

        private void OnGUI()
        {
            if (request<0 || Event.current.type != EventType.Repaint || path == null || shown>0) return;
            var color=GUI.color;
            var matrix=GUI.matrix;
            GUI.color=Color.cyan;
            Vector2 ScreenAt(Vector3 p)
            {
                Vector3 q=view.WorldToScreenPoint(arena.World(p));
                return new Vector2(q.x,Screen.height-q.y);
            }
            for(int i=1;i<path.waypoints.Count;i++)
            {
                Vector2 a=ScreenAt(path.waypoints[i-1].uvh);
                Vector2 delta=ScreenAt(path.waypoints[i].uvh)-a;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg,a);
                GUI.DrawTexture(new Rect(a.x,a.y,delta.magnitude,3),Texture2D.whiteTexture);
                GUI.matrix=matrix;
            }
            GUI.color=color;
            shown=Time.realtimeSinceStartupAsDouble;
        }
    }

    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit]
        public IEnumerator PointerReplay() => Sample("pointer");

        // A controlled C4 endpoint, independent of the scene's combat clock.
        private sealed class PointerReplayDriver : System.IDisposable
        {
            private const string Gate = "frontier:south";
            private readonly LocalBattleArena arena;
            private readonly LocalBattleSession field;
            private readonly HexOrderPreview orders;
            private readonly List<string> rows = new(3601);
            private int consumed;
            private int pending = -1;
            private double started;
            private string record;
            private int releases;
            private readonly SquadMovement guard;
            public bool Finished => consumed == 3600 && pending < 0;

            private readonly PointerReplayOverlay overlay;

            public PointerReplayDriver(Camera camera)
            {
                var sites = new byte[528*960];
                System.Array.Fill(sites,(byte)20);
                arena=LocalBattleArena.FromTerrain(295,445,sites);
                arena.systemCities=new[] { new SystemCityGeometry(new SystemCityPlan()) };
                field=LocalBattleSession.Deploy(arena);
                orders=new HexOrderPreview(field,new Vector2(295,445));
                rows.Add("index,scheduled,processed,status,queries,attempts,computeMs,releaseMs,accepted,visible");
                var links=field.nav.Map.connectors.Where(x=>x.gateId==Gate).ToArray();
                Vector3 door=(links[0].entryUVH+links[1].entryUVH)*.5f;
                guard=field.units[5].motor;
                Assert.IsTrue(guard.Move(door,Gate+":passage"),guard.LastReason);
                for(int i=0;i<200 && !guard.Arrived;i++) guard.Advance(.05f);
                Assert.AreEqual(Gate+":passage",guard.State.anchorSurfaceId);
                Assert.IsTrue(guard.Stop());
                Assert.IsTrue(field.units[2].motor.Move(new Vector3(30,11),"ground"));
                Assert.IsTrue(field.units[1].motor.Move(new Vector3(26,17),"ground"));
                Assert.IsTrue(orders.Plan(0,Point(26,16)).accepted);
                overlay=camera.gameObject.AddComponent<PointerReplayOverlay>();
                overlay.view=camera;
                overlay.arena=arena;
            }

            private MarchTarget Point(float x,float y)
            {
                Ray ray=new(arena.World(x,y)+Vector3.up*20,Vector3.down);
                Assert.IsTrue(HexPointer.Resolve(ray,arena,field.nav,out var point,out _));
                return point;
            }

            public void Process(double begin)
            {
                started=begin+15;
                double now=Now-started;
                if (pending>=0)
                {
                    if (overlay.shown<=0) return;
                    rows.Add(record+","+(overlay.shown-started).ToString("R",System.Globalization.CultureInfo.InvariantCulture));
                    pending=-1;
                }
                int latest=Mathf.Min(3599,(int)System.Math.Floor(now*60));
                if (latest<consumed) return;
                latest=Mathf.Min(latest,(consumed/600+1)*600-1);
                while (consumed<latest)
                {
                    rows.Add(System.FormattableString.Invariant($"{consumed},{consumed/60d},{now},merged,0,0,0,0,false,"));
                    consumed++;
                }
                int index=consumed++, scenario=index/600, n=index%600;
                if(scenario==3) field.units[2].motor.Advance(.005f);
                if(scenario==4 && !field.units[1].motor.Arrived) field.units[1].motor.Advance(.05f);
                long before=field.nav.TotalPathQueryCount;
                int attempts=orders.AttackAttempts, reuse=orders.Reuses;
                double start=Now;
                float x=scenario switch
                {
                    1 => n%2==0 ? 25.8f : 26.2f,
                    2 => 24+Mathf.PingPong(n*.35f,10),
                    5 => 29,
                    _ => 26
                };
                var target=Point(x,scenario==4 ? 13 : 16);
                var preview=orders.Plan(0,target,scenario==3 ? 2 : -1);
                double done=Now;
                bool reused=orders.Reuses!=reuse;
                long after=field.nav.TotalPathQueryCount;
                if (scenario==0 && n>0) Assert.AreEqual(before,after);
                if (reused) Assert.AreEqual(before,after);
                Assert.IsNotNull(preview);
                Assert.IsTrue(preview.accepted,$"{index}: {preview.reason} {orders.Destination}");
                double release=0;
                bool accepted=false;
                if(n==599)
                {
                    if(scenario==5)
                    {
                        Assert.IsFalse(field.nav.RequestGateStatus(Gate,GateStatus.Closed));
                        Assert.IsTrue(field.nav.State.gates[Gate].pendingClose);
                    }
                    double at=Now;
                    accepted=orders.Submit(0,preview);
                    release=(Now-at)*1000;
                    Assert.AreEqual(scenario!=5,accepted);
                    Assert.AreEqual(after,field.nav.TotalPathQueryCount);
                    releases++;
                    if(accepted) Assert.IsTrue(field.units[0].motor.Stop());
                }
                pending=index;
                overlay.request=index;
                overlay.path=preview.route;
                overlay.shown=0;
                string status=reused ? "reuse" : "processed";
                record=System.FormattableString.Invariant($"{index},{index/60d},{now},{status},{after-before},{orders.AttackAttempts-attempts},{(done-start)*1000},{release},{accepted}");
            }

            public void Finish(string folder)
            {
                File.WriteAllLines(Path.Combine(folder,"pointer.csv"),rows);
                Assert.AreEqual(6,releases);
                Assert.AreEqual(3601,rows.Count);
                Assert.IsTrue(field.units[1].motor.Arrived);
            }

            public void Dispose()
            {
                if(overlay) Object.Destroy(overlay);
                field.Dispose();
            }
        }
    }
}
#endif
