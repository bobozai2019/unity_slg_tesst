using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class SingleLayerGateTests
    {
        private const string Gate = "frontier:south";
        private const string Door = Gate + ":passage";
        private SystemCityGeometry city;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private Vector3 center, outside, courtyard;
        private void Build(int side, PassageState state = PassageState.Open)
        {
            var plan = new SystemCityPlan { gateSide = side, initial = state };
            city = new SystemCityGeometry(plan);
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "system-portal";
            source.chunkSizeUV = 32;
            MapEditing.AddChunk(source, Vector2Int.zero);
            source.systemCities = new[] { city };
            source.worldOrigin = city.Center - new Vector2(16,16);
            map = MapCompiler.Build(source);
            Object.DestroyImmediate(source);
            Assert.IsEmpty(map.validationIssues, map.validationIssues.FirstOrDefault()?.reason);
            nav = new SurfaceNavigator(map);
            var entry = map.connectors.Where(c => c.gateId == Gate).ToArray();
            Assert.AreEqual(2,entry.Length);
            center = (entry[0].entryUVH + entry[1].entryUVH)*.5f;
            Vector3 normal = (entry[1].entryUVH - entry[0].entryUVH).normalized;
            outside = center + normal*4;
            courtyard = center - normal*4;
        }

        [TearDown]
        public void Release()
        {
            nav?.ReleaseNativeNavigation();
            if (map) Object.DestroyImmediate(map);
        }

        private PathResult Query(Vector3 start, string from, Vector3 end, string to) =>
            nav.FindPath(start, from, end, to, "infantry", nav.NavRevision);

        [Test]
        public void WallToWallNeverCrossesGatehouse()
        {
            Build(0);
            string left = "frontier:wall-left", right = "frontier:wall-right";
            Vector3 a = center + new Vector3(-3,0,4), b = center + new Vector3(3,0,4);
            Assert.IsTrue(nav.IsWalkable(a,left));
            Assert.IsTrue(nav.IsWalkable(b,right));
            var around = Query(a,left,b,right);
            Assert.AreEqual(PathStatus.Success,around.status,around.reason);
            Assert.IsFalse(around.waypoints.Any(w=>w.surfaceId == Door || w.surfaceId.EndsWith(":top")));
            Assert.IsTrue(around.waypoints.Any(w=>w.surfaceId == "frontier:wall-1"));
            nav.ReleaseNativeNavigation();
            map.connectors.RemoveAll(link => link.fromSurfaceId==right || link.toSurfaceId==right);
            map.sourceHash += "-sealed-fixture";
            nav = new SurfaceNavigator(map);
            Assert.AreEqual(PathStatus.UNREACHABLE,Query(a,left,b,right).status);
        }

        [Test]
        public void TwoCitiesAndObliqueCornersUseTrueOccupancy()
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "twin-gates";
            source.chunkSizeUV = 64;
            MapEditing.AddChunk(source,Vector2Int.zero);
            var first = new SystemCityGeometry(new SystemCityPlan { gateSide = 1 });
            var second = new SystemCityGeometry(new SystemCityPlan { center = new HexCoord(87,573),
                cityId = "other", initial = PassageState.Closed });
            source.systemCities = new[] { first,second };
            source.worldOrigin = first.Center - new Vector2(17,32);
            map = MapCompiler.Build(source);
            Object.DestroyImmediate(source);
            nav = new SurfaceNavigator(map);
            var door = map.surfaces.Single(s=>s.surfaceId==Door);
            var bounds = MapCompiler.PolygonBounds(door.walkPolygonUV);
            Assert.IsTrue(nav.IsWalkable(bounds.center,Door));
            const string other = "other:south";
            var gate2 = map.surfaces.Single(s=>s.surfaceId==other+":passage");
            Vector3 midpoint = MapCompiler.PolygonBounds(gate2.walkPolygonUV).center;
            Assert.IsFalse(nav.IsWalkable(midpoint,gate2.surfaceId));
            Vector2 outer = new[] { bounds.min,bounds.max,new Vector2(bounds.xMin,bounds.yMax),
                new Vector2(bounds.xMax,bounds.yMin) }.First(p=>!nav.GateTouches(Gate,p,"ground",.5f));
            var unit = new SquadState { squadId="a",anchorUVH=outer,anchorSurfaceId="ground",movementFootprintRadius=.5f };
            nav.State.squads.Add(unit.squadId,unit);
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Open));
            Assert.IsTrue(nav.RequestGateStatus(other,GateStatus.Open));
            unit.anchorUVH = bounds.center;
            unit.anchorSurfaceId = Door;
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Closed));
            int before = nav.NavRevision;
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.AreEqual(before,nav.NavRevision);
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Open));
            unit.anchorUVH = midpoint;
            unit.anchorSurfaceId = gate2.surfaceId;
            Assert.IsFalse(nav.RequestGateStatus(other,GateStatus.Closed));
            Assert.Greater(nav.NavRevision,before);
            Assert.AreEqual(1,nav.State.gates.Values.Count(g => g.pendingClose));
            unit.hp = 0;
            nav.UpdatePendingGates();
            Assert.AreEqual(GateStatus.Closed,nav.State.gates[other].status);
            Assert.AreEqual(GateStatus.Open,nav.State.gates[Gate].status);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void StoppedUnitCanExitButNewcomerCannotEnter(int side)
        {
            Build(side);
            var bodies = new PassageCoordinator();
            var owner = new SquadMovement(nav,bodies,"owner",outside,"ground",Vector2.up);
            Assert.IsTrue(owner.Move(center,Door),owner.LastReason);
            for (int i=0; i<120 && !owner.Arrived; i++) owner.Advance(.05f);
            Assert.AreEqual(Door,owner.State.anchorSurfaceId,owner.LastReason);
            Assert.IsTrue(owner.Stop());
            var next = new SquadMovement(nav,bodies,"next",outside,"ground",Vector2.up);
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.IsFalse(next.Move(courtyard,"ground"));
            Assert.IsTrue(owner.Move(courtyard,"ground"),owner.LastReason);
            int count = 0;
            while (!owner.Arrived && count++ < 140)
            {
                owner.Advance(.05f);
                nav.UpdatePendingGates();
            }
            Assert.IsTrue(owner.Arrived,owner.LastReason);
            Assert.That(Vector3.Distance(courtyard,owner.State.anchorUVH),Is.LessThan(.01f));
            Assert.AreEqual(GateStatus.Closed,nav.State.gates[Gate].status);
            Assert.IsEmpty(nav.State.gates[Gate].closingOccupants);
            Assert.IsFalse(next.Move(center,Door));
            Debug.Log($"side={side} exitTicks={count} permission={nav.NavRevision} closed=true");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(4)]
        public void OnlyPassageIsConnected(int side)
        {
            Build(side);
            Assert.IsTrue(nav.IsWalkable(center,Door));
            Assert.IsFalse(nav.IsWalkable(center,"ground"));
            Assert.IsFalse(map.surfaces.Any(s => s.surfaceId == Gate + ":top"));
            var result = Query(outside,"ground",courtyard,"ground");
            Assert.AreEqual(PathStatus.Success,result.status,result.reason);
            Assert.IsTrue(result.waypoints.Any(w => w.surfaceId == Door));
            Assert.IsTrue(result.waypoints.All(w => w.surfaceId == Door || w.surfaceId == "ground"));
            long initial = nav.TopologyGraphBuildCount;
            Assert.AreEqual(1,initial);
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.IsFalse(nav.IsWalkable(center,Door));
            Assert.AreNotEqual(PathStatus.Success,Query(outside,"ground",courtyard,"ground").status);
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Destroyed));
            Assert.AreEqual(PathStatus.Success,Query(outside,"ground",courtyard,"ground").status);
            Assert.AreEqual(0,nav.State.gates[Gate].hp);
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Open));
            Assert.AreEqual(initial,nav.TopologyGraphBuildCount);
        }

        [Test]
        public void InitialStateAppliedBeforeFirstLookup()
        {
            Build(0,PassageState.Closed);
            Assert.IsFalse(nav.IsWalkable(center,Door));
            var saved = new MapState();
            saved.gates.Add(Gate,new GateState { gateId = Gate, status = GateStatus.Open });
            var restored = new SurfaceNavigator(map,saved);
            try { Assert.IsTrue(restored.IsWalkable(center,Door)); }
            finally { restored.ReleaseNativeNavigation(); }
        }

        [Test]
        public void PendingCancellationAndDeparturesInvalidatePermissions()
        {
            Build(1);
            var gate = nav.State.gates[Gate];
            Vector3 axis = (outside-center).normalized;
            foreach (string id in new[] {"one","two"})
                nav.State.squads.Add(id, new SquadState { squadId = id, movementFootprintRadius = .5f,
                    anchorSurfaceId = Door, anchorUVH = center + axis * (id == "one" ? .55f : -.55f) });
            int start = nav.NavRevision;
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.Greater(nav.NavRevision,start);
            Assert.IsTrue(nav.RequestGateStatus(Gate,GateStatus.Open));
            Assert.GreaterOrEqual(nav.NavRevision,start+2);
            Assert.IsFalse(nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.AreEqual(2,gate.closingOccupants.Count);
            foreach (string id in new[] { "one","two" })
            {
                nav.State.squads[id].anchorSurfaceId = "ground";
                nav.State.squads[id].anchorUVH = id == "one" ? outside : courtyard;
                nav.UpdatePendingGates();
                Assert.IsFalse(gate.closingOccupants.Contains(id));
                Assert.AreEqual(id == "one",gate.pendingClose);
            }
            Assert.AreEqual(GateStatus.Closed,gate.status);
        }

        [Test]
        public void BothStairsReachWallViaRealNavMesh()
        {
            Build(0);
            foreach (var stair in city.Definition.stairs)
            {
                var top = map.connectors.Single(c => c.fromSurfaceId == stair.regionId && c.toSurfaceId != "ground");
                var bottom = map.connectors.Single(c => c.fromSurfaceId == stair.regionId && c.toSurfaceId == "ground");
                var dir = ((Vector2)(top.entryUVH-bottom.entryUVH)).normalized;
                var target = top.entryUVH + (Vector3)(dir*.86f);
                var start = bottom.entryUVH - (Vector3)dir;
                Assert.IsTrue(nav.IsWalkable(start,"ground"));
                Assert.IsTrue(nav.IsWalkable(target,top.toSurfaceId));
                var path = Query(start,"ground",target,top.toSurfaceId);
                Assert.AreEqual(PathStatus.Success,path.status,path.reason);
                Assert.IsTrue(path.waypoints.Any(x => x.surfaceId == stair.regionId));
                Assert.AreEqual(PathStatus.Success,Query(target,top.toSurfaceId,start,"ground").status);
            }
        }
    }
}
