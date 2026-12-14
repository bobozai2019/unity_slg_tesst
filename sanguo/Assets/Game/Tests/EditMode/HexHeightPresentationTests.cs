using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Presentation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexHeightPresentationTests
    {
        [Test]
        public void EightRepresentativesStayOnTheirOwnDeckAtCornersAndSlopeEnds()
        {
            var arena=HexWorldSessionTests.Field();
            using var session=LocalBattleSession.Deploy(arena);
            int tested=0;
            foreach(var surface in session.nav.Map.surfaces.Where(WallFormation.Narrow))
            {
                Vector2 center=Vector2.zero;
                foreach(var p in surface.walkPolygonUV) center+=p/surface.walkPolygonUV.Count;
                foreach(var p in surface.walkPolygonUV.Append(center))
                {
                    Vector2 sample=Vector2.Lerp(p,center,.32f);
                    var anchor=new Vector3(sample.x,sample.y,surface.heightModel.At(sample));
                    for(int i=0;i<8;i++)
                    {
                        var foot=WallFormation.Foot(surface,anchor,i,8);
                        Assert.IsTrue(NavGeometry.Contains(surface.walkPolygonUV,foot),surface.surfaceId);
                        Assert.AreEqual(surface.heightModel.At(foot),foot.z,.001f);
                        Assert.AreEqual(foot.z,arena.World(foot).y,.001f);
                        tested++;
                    }
                }
            }
            Assert.GreaterOrEqual(tested,480);
            Assert.AreEqual(36,session.units[0].count);
            Assert.AreEqual(.5f,session.units[0].motor.State.movementFootprintRadius);
        }
    }

    public sealed class SystemCityVisibilityTests
    {
        [TestCase(8)]
        [TestCase(10)]
        public void RevisitDoesNotDuplicateViewOrLogic(int radius)
        {
            var arena=HexWorldSessionTests.Field();
            arena.systemCities[0]=new SystemCityGeometry(new SystemCityPlan {innerRadius=radius});
            using var session=LocalBattleSession.Deploy(arena);
            var nav=session.nav;
            int rev=nav.NavRevision;
            var view=new FrontierView(arena,arena.systemCities[0],arena.terrace,Shader.Find("Sanguo/Player City"));
            try
            {
                int vertices=view.VertexCount;
                for(int i=0;i<20;i++)
                {
                    view.Show(false,nav);
                    Assert.IsFalse(view.Visible);
                    view.Show(true,nav);
                    Assert.IsTrue(view.Visible);
                    Assert.AreEqual(3,view.MeshCount);
                    Assert.AreEqual(vertices,view.VertexCount);
                    Assert.AreEqual(7,session.traffic.RegisteredBodyCount);
                }
                Assert.AreEqual(rev,nav.NavRevision);
                Assert.IsTrue(nav.RequestGateStatus("frontier:south",GateStatus.Closed));
                view.Show(true,nav);
                Assert.IsTrue(view.Closed);
                Assert.IsTrue(nav.RequestGateStatus("frontier:south",GateStatus.Destroyed));
                view.Show(true,nav);
                Assert.IsFalse(view.Closed);
                Debug.Log($"P2 display B={radius} vertices={vertices} meshes={view.MeshCount} bodies={session.traffic.RegisteredBodyCount}");
            }
            finally { view.Dispose(); }
            Assert.Zero(view.MeshCount);
        }
    }
}
