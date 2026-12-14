using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class TerraceGeometryTests
    {
        [Test]
        public void SlantedFootprintAndCrestShareElevations()
        {
            var plan = new TerracePlan();
            var terrace = new TerraceGeometry(plan);
            Assert.Greater(terrace.Occupied.Count,100);
            Assert.IsTrue(terrace.Occupied.Contains(GridSpec.World.Resolve(plan.center)));
            Assert.AreEqual(4,terrace.Edges.Count);
            foreach (var ramp in terrace.Parts.Where(p=>p.Kind==RegionKind.Ramp))
            {
                Assert.AreEqual(0,ramp.Height(ramp.Polygon[0]),.0001f);
                Assert.AreEqual(3,ramp.Height(ramp.Polygon[3]),.0001f);
                Assert.AreEqual(1.5f,ramp.Height((ramp.Polygon[1]+ramp.Polygon[2])*.5f),.0001f);
            }
            Assert.Throws<System.ArgumentException>(()=>new TerraceGeometry(new TerracePlan { width=.8f }));
            Assert.Throws<System.ArgumentException>(()=>new TerraceGeometry(new TerracePlan { length=1 }));
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            try
            {
                source.mapId="terrace-seam";
                source.worldOrigin = plan.center - Vector2.one*32;
                for (int x=0;x<4;x++)
                    for (int y=0;y<4;y++) MapEditing.AddChunk(source,new Vector2Int(x,y));
                var cache = new MapCompilationCache();
                source.terrace=terrace;
                var first = MapCompiler.Build(source,cache);
                Assert.IsEmpty(first.validationIssues);
                string old = first.sourceHash;
                Object.DestroyImmediate(first);
                plan.offset = -.5f;
                source.terrace=new TerraceGeometry(plan);
                var second = MapCompiler.Build(source,cache);
                Assert.IsEmpty(second.validationIssues);
                Assert.AreNotEqual(old,second.sourceHash);
                Assert.AreEqual(4,cache.LastReport.changedChunks.Count);
                Assert.AreEqual(16,cache.LastReport.rebuiltChunks.Count);
                Object.DestroyImmediate(second);
            }
            finally { Object.DestroyImmediate(source); }
        }
    }

    public sealed class TerraceRouteTests
    {
        private const string Top="ridge:top", South="ridge:south", North="ridge:north";
        private MapDefinition map;
        private SurfaceNavigator nav;
        private readonly Vector3 high = new(16,16,3);
        private Vector3 Start(string ramp)
        {
            var edges = map.connectors.Where(c=>c.fromSurfaceId==ramp).ToArray();
            return edges[0].entryUVH + (Vector3)((Vector2)(edges[0].entryUVH-edges[1].entryUVH)).normalized * 2;
        }

        [SetUp]
        public void Build()
        {
            var plan = new TerracePlan();
            var source=ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId="terrace";
            source.chunkSizeUV=32;
            MapEditing.AddChunk(source,Vector2Int.zero);
            source.terrace=new TerraceGeometry(plan);
            source.worldOrigin=plan.center-Vector2.one*16;
            map=MapCompiler.Build(source);
            Object.DestroyImmediate(source);
            Assert.IsEmpty(map.validationIssues);
            nav=new SurfaceNavigator(map);
        }

        [TearDown]
        public void Release()
        {
            nav?.ReleaseNativeNavigation();
            Object.DestroyImmediate(map);
        }

        private void Walk(SquadMovement squad, Vector3 to, string surface)
        {
            Assert.IsTrue(squad.Move(to,surface),squad.LastReason);
            for (int i=0;i<750 && !squad.Arrived;i++)
            {
                squad.Advance(.05f);
                var s = squad.State;
                var height = map.surfaces.Single(m=>m.surfaceId==s.anchorSurfaceId).heightModel;
                Assert.AreEqual(height.At(s.anchorUVH),s.anchorUVH.z,.002f);
                Assert.IsTrue(nav.IsWalkable(s.anchorUVH,s.anchorSurfaceId));
                nav.UpdatePendingGates();
            }
            Assert.IsTrue(squad.Arrived,squad.LastReason);
            Assert.That(Vector3.Distance(squad.State.anchorUVH,to),Is.LessThan(.01f));
        }

        [TestCase(South)]
        [TestCase(North)]
        public void WalkUpStopAndReturn(string ramp)
        {
            var low=Start(ramp);
            var squad = new SquadMovement(nav,new PassageCoordinator(),"team",low,"ground",Vector2.up);
            Walk(squad,high,Top);
            Assert.IsTrue(squad.Stop());
            Assert.IsFalse(nav.IsWalkable(new Vector3(16,16),"ground"));
            var arena=new LocalBattleArena();
            Assert.AreEqual(3,arena.World(squad.State.anchorUVH).y,.001f);
            var dead=squad.State.members.Last();
            var fallen=dead.positionUVH;
            Assert.IsTrue(squad.RemoveMember(dead.memberId));
            Walk(squad,low,"ground");
            Assert.AreEqual(fallen,dead.positionUVH);
        }

        [Test]
        public void SealOneThenBothAndRestoreWithoutBake()
        {
            var low=Start(South);
            PathResult Route() => nav.FindPath(low,"ground",high,Top,"infantry",nav.NavRevision);
            var direct=Route();
            Assert.AreEqual(PathStatus.Success,direct.status,direct.reason);
            Assert.IsTrue(direct.waypoints.Any(w=>w.surfaceId==South));
            Assert.IsTrue(nav.SetRampAccess(South,false,nav.NavRevision));
            Assert.IsFalse(nav.SetRampAccess(North,false,nav.NavRevision-1));
            var detour=Route();
            Assert.AreEqual(PathStatus.Success,detour.status,detour.reason);
            Assert.IsTrue(detour.waypoints.Any(w=>w.surfaceId==North));
            Assert.IsFalse(detour.waypoints.Any(w=>w.surfaceId==South));
            Assert.IsTrue(nav.SetRampAccess(North,false,nav.NavRevision));
            var blocked=Route();
            Assert.AreEqual(PathStatus.UNREACHABLE,blocked.status);
            Assert.IsTrue(nav.SetRampAccess(South,true,nav.NavRevision));
            Assert.AreEqual(PathStatus.Success,Route().status);
            Assert.AreEqual(1,nav.TopologyGraphBuildCount);
            string Trace(PathResult route) => string.Join(" ",route.waypoints.Select(w=>w.surfaceId+w.uvh));
            Debug.Log($"direct={Trace(direct)} detour={Trace(detour)} sealed={blocked.status}");
        }

        [Test]
        public void MidRampStopRetainsExitAndBlocksPursuit()
        {
            var origin=Start(South);
            var traffic=new PassageCoordinator();
            var first=new SquadMovement(nav,traffic,"first",origin,"ground",Vector2.up);
            var polygon = map.surfaces.Single(s=>s.surfaceId==South).walkPolygonUV;
            var mid=(polygon[0]+polygon[2])*.5f;
            Walk(first,new Vector3(mid.x,mid.y,1.5f),South);
            Assert.IsTrue(first.Stop());
            var other=new SquadMovement(nav,traffic,"other",high,Top,Vector2.down);
            Assert.IsTrue(nav.SetRampAccess(North,false,nav.NavRevision));
            Assert.IsFalse(nav.SetRampAccess(South,false,nav.NavRevision));
            Assert.IsTrue(nav.State.gates[South].pendingClose);
            Assert.IsFalse(other.Move(origin,"ground"));
            Walk(first,origin,"ground");
            Assert.AreEqual(GateStatus.Closed,nav.State.gates[South].status);
        }
    }
}
