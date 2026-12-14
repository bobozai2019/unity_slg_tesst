#if UNITY_EDITOR_WIN
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexFieldTests : LoadedCityFixture
    {
        private const string Gate="frontier:south";
        private IEnumerator Look(Vector3 p,string name,float size=16)
        {
            world.FlyTo(troops.WorldPoint(p),size,BiomeWorldStreaming.FocusTarget.SystemCity);
            double timeout=Now+10;
            yield return null;
            while(world.InFlight && Now<timeout) yield return null;
            Assert.IsFalse(world.InFlight);
            Assert.IsFalse(city.Inside);
            Assert.AreEqual(9,troops.StructureMeshes);
            if (Application.isBatchMode)
                CameraEvidenceCapture.Save(view, System.IO.Path.Combine(Output("field"), name + "-camera.png"), 540, 960);
            else
                yield return CaptureGameView("field",name);
        }

        private void Walk(int id,Vector3 point,string surface="ground")
        {
            var session=troops.Session;
            var unit=session.units[id];
            var motor=unit.motor;
            var origin=new Vector2(troops.Arena.OriginX,troops.Arena.OriginZ);
            var orders=new HexOrderPreview(session,origin);
            var target=new MarchTarget(HitKind.Surface,surface,null,origin+(Vector2)point,point.z,origin);
            var plan=orders.Plan(id,target);
            Assert.IsTrue(plan.accepted,$"{id} {point} {surface}: {plan.reason} from {unit.position}");
            long before=session.nav.TotalPathQueryCount;
            Assert.IsTrue(orders.Submit(id,plan),$"rejected {id} {point} {surface}");
            Assert.AreEqual(before,session.nav.TotalPathQueryCount);
            for(int i=0;i<900 && !motor.Arrived;i++) session.Step();
            Debug.Log($"HexField tick={session.Tick} id={motor.State.squadId} destination={target.UVH} region={surface} reached={unit.position} nav={session.nav.NavRevision}");
            Assert.Less(Vector3.Distance(unit.position,target.UVH),.05f,$"{motor.LastReason} action={unit.action} at {unit.position}, requested {target.UVH} {surface}");
            Assert.AreEqual(surface,motor.State.anchorSurfaceId);
        }

        [UnityTest]
        public IEnumerator RegionalCitiesHaveIndependentGatesAndReachableWalls()
        {
            var nav = troops.Session.nav;
            var arena = troops.Arena;
            Assert.AreEqual(4, arena.systemCities.Length);
            // The ridge ramps use the same permission dictionary as the four doors.
            CollectionAssert.AreEquivalent(new[] { "frontier:south", "frost:south", "oasis:south", "bamboo:south" },
                nav.State.gates.Keys.Where(key => !key.StartsWith("ridge:")));
            var index = (SystemCityIndex)city.SiteQuery;
            Assert.AreEqual(arena.systemCities.Sum(c => c.Definition.footprint.Count), index.Count);
            CollectionAssert.AreEqual(new[] { 6, 4, 8, 4 }, arena.systemCities.Select(c => c.Corners.Count));
            var root = GameObject.Find("Frontier and ridge").transform;
            void Route(Vector3 a, string from, Vector3 b, string to, string id)
            {
                var result = nav.FindPath(a, from, b, to, "infantry", nav.NavRevision);
                Assert.AreEqual(PathStatus.Success, result.status, $"{id} {from} -> {to} {result.reason}");
            }
            foreach (var place in arena.systemCities.Skip(1))
            {
                string id = place.Definition.cityId;
                string gate = id + ":south";
                // Player relocation snaps to odd world samples before it queries the site index.
                Assert.IsTrue(PlayerCityLayout.TrySite(city.sites.bytes,
                    new Vector3(place.Center.x, 0, place.Center.y), out var anchor));
                Assert.AreEqual(id, index.Check(new Vector2(anchor.x, anchor.z), index.Revision).ConflictCityId);
                Vector3 local = place.Center - arena.grid.Origin;
                Vector3 outside = local + Vector3.down * 22;
                Vector3 inside = local + Vector3.down * 4;
                Route(new Vector3(48.5f, 28), "ground", outside, "ground", id);
                Route(outside, "ground", new Vector3(48.5f, 28), "ground", id);
                Route(outside, "ground", inside, "ground", id);
                Route(inside, "ground", outside, "ground", id);
                var walls = nav.Map.surfaces.Where(s => s.surfaceId.StartsWith(id + ":wall-")).ToArray();
                Assert.AreEqual(place.Corners.Count + 1, walls.Length);
                foreach (var wall in walls)
                {
                    var center = wall.walkPolygonUV.Aggregate(Vector2.zero, (p, v) => p + v) / wall.walkPolygonUV.Count;
                    var top = new Vector3(center.x, center.y, wall.heightModel.At(center));
                    Route(inside, "ground", top, wall.surfaceId, id);
                    Route(top, wall.surfaceId, inside, "ground", id);
                }
                Assert.IsTrue(nav.RequestGateStatus(gate, GateStatus.Closed));
                yield return null;
                Assert.IsTrue(root.Find("Door " + place.Art).gameObject.activeSelf);
                Assert.IsFalse(root.Find("Door").gameObject.activeSelf);
                Assert.AreNotEqual(PathStatus.Success,
                    nav.FindPath(outside, "ground", inside, "ground", "infantry", nav.NavRevision).status);
                Assert.IsTrue(nav.State.gates.Where(kv => kv.Key != gate).All(kv => kv.Value.status == GateStatus.Open));
                Assert.IsTrue(nav.RequestGateStatus(gate, GateStatus.Open));
                yield return null;
                Assert.IsFalse(root.Find("Door " + place.Art).gameObject.activeSelf);
            }
        }

        [UnityTest]
        public IEnumerator EnlargedCityHasRoundTripsToEveryWallAndNoClosedGateShortcut()
        {
            var nav = troops.Session.nav;
            var courtyard = new Vector3(48.5f, 46);
            var outside = new Vector3(48.5f, 28);
            void Route(Vector3 start, string from, Vector3 end, string to)
            {
                var path = nav.FindPath(start, from, end, to, "infantry", nav.NavRevision);
                Assert.AreEqual(PathStatus.Success, path.status, $"{from} -> {to}: {path.reason}");
            }
            Assert.IsEmpty(nav.Map.validationIssues);
            Route(outside, "ground", courtyard, "ground");
            Route(courtyard, "ground", outside, "ground");
            var walls = nav.Map.surfaces.Where(s => s.surfaceId.StartsWith("frontier:wall-")).ToArray();
            Assert.AreEqual(7, walls.Length);
            foreach (var wall in walls)
            {
                var center = wall.walkPolygonUV.Aggregate(Vector2.zero, (p, v) => p + v) / wall.walkPolygonUV.Count;
                var top = new Vector3(center.x, center.y, wall.heightModel.At(center));
                Route(courtyard, "ground", top, wall.surfaceId);
                Route(top, wall.surfaceId, courtyard, "ground");
            }
            Assert.IsTrue(nav.RequestGateStatus(Gate, GateStatus.Closed));
            // First free point after the trailing edge clears the inner jamb, at the regional seam.
            Route(new Vector3(48.5f, 35.30f), "ground", courtyard, "ground");
            Assert.AreNotEqual(PathStatus.Success,
                nav.FindPath(outside, "ground", courtyard, "ground", "infantry", nav.NavRevision).status);
            Assert.IsTrue(nav.RequestGateStatus(Gate, GateStatus.Open));
            Route(outside, "ground", courtyard, "ground");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DoorWallAndDualRamp()
        {
            var field=troops.Session;
            Assert.IsInstanceOf<SystemCityIndex>(city.SiteQuery);
            Assert.AreEqual(1387,troops.Arena.systemCities[0].Definition.footprint.Count);
            Assert.AreEqual(5524,((SystemCityIndex)city.SiteQuery).Count);
            yield return Look(new Vector3(36,38),"01-both",65);
            Walk(0,new Vector3(48.5f,28));
            var links=field.nav.Map.connectors.Where(c=>c.gateId==Gate).ToArray();
            var door=(links[0].entryUVH+links[1].entryUVH)*.5f;
            Walk(0,door,Gate+":passage");
            Assert.IsTrue(field.Stop(0,field.Epoch));
            Assert.IsFalse(field.nav.RequestGateStatus(Gate,GateStatus.Closed));
            city.BeginRelocation();
            city.PreviewSite(new Vector3(325,0,509));
            Assert.IsFalse(city.Valid);
            city.Cancel();
            Assert.IsFalse(field.Order(1,new Vector3(48.5f,46),"ground"));
            yield return Look(door,"02-gate",9);
            Walk(0,new Vector3(48.5f,46));
            Assert.AreEqual(GateStatus.Closed,field.nav.State.gates[Gate].status);
            Assert.IsTrue(field.nav.RequestGateStatus(Gate,GateStatus.Open));
            var wall=field.nav.Map.surfaces.Single(s=>s.surfaceId=="frontier:wall-2");
            Vector2 middle=Vector2.zero;
            foreach(var corner in wall.walkPolygonUV) middle+=corner/wall.walkPolygonUV.Count;
            Walk(0,new Vector3(middle.x,middle.y,4),wall.surfaceId);
            yield return Look(new Vector3(middle.x,middle.y,4),"03-wall",18);
            Walk(0,new Vector3(48.5f,46));
            Walk(1,new Vector3(15,32,3),"ridge:top");
            yield return Look(new Vector3(15,32,2),"04-high",15);
            Assert.IsTrue(field.nav.SetRampAccess("ridge:south",false,field.nav.NavRevision));
            Walk(1,new Vector3(9,43));
            Assert.IsTrue(field.nav.SetRampAccess("ridge:south",true,field.nav.NavRevision));
            Assert.AreEqual(1,troops.DeploymentCount);
        }

        [UnityTest]
        public IEnumerator RevisitWithFailedSaveAndEmptyWindow()
        {
            var a=troops.Session;
            var home=city.Position;
            Assert.IsTrue(a.nav.RequestGateStatus(Gate,GateStatus.Destroyed));
            city.BeginRelocation();
            city.PreviewSite(new Vector3(343,0,497));
            Assert.IsFalse(city.Valid);
            city.Cancel();
            var other=new Vector3(267,0,467);
            city.BeginRelocation();
            city.PreviewSite(other);
            Assert.IsTrue(city.Valid);
            InterruptNextWrite();
            city.Confirm();
            Assert.AreSame(a,troops.Session);
            Assert.AreEqual(home,city.Position);
            city.PreviewSite(other);
            city.Confirm();
            yield return null;
            var b=troops.Session;
            Assert.AreNotSame(a,b,troops.LastDeploymentError);
            Assert.AreEqual(7,b.units.Length);
            Assert.AreEqual(2,b.units.Count(u=>Vector2.Distance(u.position,b.units[0].position)<25));
            Assert.AreEqual(5,b.units.Count(u=>u.motor.State.squadId.StartsWith("frontier:guard:")));
            b.Step();
            b.Step();
            Walk(0,b.units[0].position+Vector3.down*2);
            city.BeginRelocation();
            city.PreviewSite(home);
            city.Confirm();
            yield return null;
            Assert.AreEqual(7,troops.Session.units.Length);
            Assert.AreEqual(GateStatus.Destroyed,troops.Session.nav.State.gates[Gate].status);
            Assert.AreEqual(7,troops.Session.traffic.RegisteredBodyCount);
            Assert.AreEqual(3,troops.DeploymentCount);
            Assert.AreEqual(home,city.Position);
            yield return Load();
            Assert.AreEqual(home,city.Position);
            Assert.AreEqual(GateStatus.Open,troops.Session.nav.State.gates[Gate].status);
        }
    }
}
#endif
