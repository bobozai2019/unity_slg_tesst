using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Presentation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexOrderPreviewTests
    {
        private LocalBattleSession session;
        private HexOrderPreview orders;
        private readonly Vector2 origin = new(295,445);

        [SetUp]
        public void Setup()
        {
            var terrain = new byte[528*960];
            System.Array.Fill(terrain,(byte)20);
            session = LocalBattleSession.Deploy(LocalBattleArena.FromTerrain(295,445,terrain));
            orders = new HexOrderPreview(session,origin);
        }

        [TearDown]
        public void Cleanup() => session?.Dispose();

        private MarchTarget At(float offset) =>
            new(HitKind.Surface,"ground",null,new Vector2(321+offset,461),0,origin);

        [Test]
        public void CrossingAnotherRegimentAgreesAtPreviewAndRelease()
        {
            var target = new MarchTarget(HitKind.Surface,"ground",null,new Vector2(340,466),0,origin);
            Assert.IsTrue(session.Order(1,new Vector3(38,28),"ground"));
            var blocked = orders.Plan(0,target);
            Assert.IsFalse(blocked.accepted);
            Assert.AreEqual("ROUTE_BLOCKED",blocked.reason);
            Assert.IsFalse(orders.Submit(0,blocked));
            Assert.IsTrue(session.Stop(1,session.Epoch));
            var detour = orders.Plan(0,target);
            Assert.IsTrue(detour.accepted,detour.reason);
            Assert.IsTrue(orders.Submit(0,detour));
            Assert.Zero(session.Tick);
        }

        [Test]
        public void FinePointsReuseAndParkIndependently()
        {
            Assert.AreEqual(At(-.2f).Hex.Cell,At(.2f).Hex.Cell);
            foreach (float dx in new[] { -.2f,.2f })
            {
                var point = At(dx);
                var preview = orders.Plan(0,point);
                Assert.IsTrue(preview.accepted,preview.reason);
                long queries = session.nav.TotalPathQueryCount;
                Assert.AreSame(preview,orders.Plan(0,At(dx+.01f)));
                Assert.IsTrue(orders.Submit(0,preview));
                Assert.AreEqual(queries,session.nav.TotalPathQueryCount);
                for (int i=0;i<160 && !session.units[0].motor.Arrived;i++) session.Step();
                Assert.LessOrEqual(Vector3.Distance(session.units[0].position,point.UVH),.05f);
            }
            Assert.AreEqual(2,orders.Computations);
            Assert.AreEqual(2,orders.Reuses);
        }

        [Test]
        public void StaleOrInvalidReplacementKeepsTheOldCommand()
        {
            Assert.IsTrue(session.Order(0,new Vector3(26,18)));
            var old = session.units[0].motor.CurrentRoute;
            var first = orders.Plan(0,At(-.2f));
            var second = orders.Plan(0,At(.2f));
            Assert.AreNotSame(first,second);
            Assert.IsFalse(orders.Submit(0,first));
            Assert.IsTrue(session.Order(1,new Vector3(38,18)));
            Assert.IsFalse(orders.Submit(0,second));
            Assert.AreNotSame(second,orders.Plan(0,At(.2f)));
            Assert.IsFalse(orders.Submit(0,orders.Plan(0,At(-90))));
            Assert.AreSame(old,session.units[0].motor.CurrentRoute);
        }

        [Test]
        public void GateClosureBetweenPlanAndReleaseRejectsTheWholeRoute()
        {
            session.Dispose();
            var terrain = new byte[528*960];
            System.Array.Fill(terrain,(byte)20);
            var arena = LocalBattleArena.FromTerrain(295,445,terrain);
            arena.systemCities = new[] { new SystemCityGeometry(new SystemCityPlan()) };
            session = LocalBattleSession.Deploy(arena);
            orders = new HexOrderPreview(session,origin);
            var goal = new MarchTarget(HitKind.Surface,"ground",null,new Vector2(343.5f,491),0,origin);
            var plan = orders.Plan(0,goal);
            Assert.IsTrue(plan.accepted,plan.reason);
            Assert.IsTrue(plan.route.waypoints.Any(w=>w.surfaceId=="frontier:south:passage"));
            int permission=session.nav.PermissionRevision;
            Assert.IsTrue(session.nav.RequestGateStatus("frontier:south",GateStatus.Closed));
            Assert.AreEqual(permission+1,session.nav.PermissionRevision);
            Assert.IsTrue(session.nav.RequestGateStatus("frontier:south",GateStatus.Closed));
            Assert.AreEqual(permission+1,session.nav.PermissionRevision);
            Assert.IsFalse(orders.Submit(0,plan));
            Assert.IsFalse(orders.Plan(0,goal).accepted);
            Assert.IsTrue(session.nav.RequestGateStatus("frontier:south",GateStatus.Open));
            var reopened = orders.Plan(0,goal);
            Assert.IsTrue(reopened.accepted,reopened.reason);
            Assert.IsTrue(orders.Submit(0,reopened));
        }

        [Test]
        public void MovingTargetInvalidatesEvenWithinTheSameFineKey()
        {
            var motor=session.units[2].motor;
            var previous=orders.Plan(0,default,2);
            int before=orders.AttackAttempts;
            Assert.That(before,Is.InRange(1,3));
            Assert.AreSame(previous,orders.Plan(0,default,2));
            Assert.AreEqual(before,orders.AttackAttempts);
            var key=orders.Target.FineKey;
            Assert.IsTrue(motor.Move(motor.State.anchorUVH+Vector3.right*2,"ground"));
            motor.Advance(.01f);
            Assert.IsFalse(orders.Submit(0,previous));
            orders.Plan(0,default,2);
            Assert.AreEqual(key,orders.Target.FineKey);
            Assert.AreEqual(2,orders.Computations);
        }
    }

    public sealed class HexPointerTests
    {
        [Test]
        public void GateRoofOccludesPassageAndAdjacentWallRemainsSelectable()
        {
            var arena = new LocalBattleArena();
            var city = new SystemCityGeometry(new SystemCityPlan { gateSide=0,initial=PassageState.Open });
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "pointer-ray";
            source.chunkSizeUV = 32;
            MapEditing.AddChunk(source,Vector2Int.zero);
            source.systemCities = new[] { city };
            source.worldOrigin = city.Center-new Vector2(16,16);
            var map = MapCompiler.Build(source);
            Object.DestroyImmediate(source);
            var nav = new SurfaceNavigator(map);
            try
            {
                var links=map.connectors.Where(c=>c.gateId=="frontier:south").ToArray();
                Vector3 center=(links[0].entryUVH+links[1].entryUVH)*.5f;
                Ray Above(Vector3 p) => new(arena.World(p)+Vector3.up*25,Vector3.down);
                Assert.IsFalse(HexPointer.Resolve(Above(center),arena,nav,out _,out var kind));
                Assert.AreEqual(HitKind.Gatehouse,kind);
                Assert.IsTrue(HexPointer.Resolve(Above(center+new Vector3(-3,0,4)),arena,nav,out var wall,out _));
                Assert.AreEqual("frontier:wall-left",wall.RegionId);
                Assert.AreEqual(4,wall.UVH.z,.001f);
                Assert.IsFalse(HexPointer.Resolve(Above(new Vector3(-1,2)),arena,nav,out _,out _));
            }
            finally
            {
                nav.ReleaseNativeNavigation();
                Object.DestroyImmediate(map);
            }
        }
    }
}
