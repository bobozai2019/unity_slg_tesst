#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexWorldSeamTests : LoadedCityFixture
    {
        [UnityTest]
        public IEnumerator FourRegionalRoutesAndMissingData()
        {
            var grid=troops.Arena.grid;
            var nav=troops.Session.nav;
            var manifest=city.navigation;
            Assert.AreEqual(124,manifest.regions.Count);
            Assert.AreEqual(1056*1920,manifest.regions.Sum(r=>r.boundsUV.width*r.boundsUV.height));
            Assert.AreEqual(manifest.data.Count,manifest.regions.Sum(r=>r.dataCount));
            foreach(var region in manifest.regions)
                Assert.AreEqual(1,manifest.regions.Count(r=>r.boundsUV.Overlaps(region.boundsUV)));
            foreach(int x in new[]{198,462})
            foreach(int z in new[]{288,672})
            {
                Vector3 a=new Vector2(x-4,z-4)-grid.Origin;
                Vector3 b=new Vector2(x+4,z+4)-grid.Origin;
                var path=nav.FindPath(a,"ground",b,"ground","infantry",nav.NavRevision);
                Assert.AreEqual(PathStatus.Success,path.status,$"{x},{z}: {path.reason}");
                Assert.Less(Vector3.Distance(path.waypoints.Last().uvh,b),.05f);
                Debug.Log($"Seam {x},{z} points={path.waypoints.Count} y={troops.Arena.World(b).y}");
            }
            Assert.IsFalse(grid.Land(-493,-925));
            var orders=new HexOrderPreview(troops.Session,grid.Origin);
            var target=new MarchTarget(HitKind.Surface,"ground",null,new Vector2(396,470),0,grid.Origin);
            var plan=orders.Plan(0,target);
            Assert.IsTrue(plan.accepted,plan.reason);
            var data=manifest.data[0];
            try
            {
                manifest.data[0]=null;
                Assert.IsFalse(orders.Submit(0,plan));
                Assert.IsNull(orders.Plan(0,target));
            }
            finally { manifest.data[0]=data; }
            Assert.IsTrue(orders.Plan(0,target).accepted);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ParkAtSeamDetourAndResume()
        {
            var field=troops.Session;
            var origin=troops.Arena.grid.Origin;
            void Move(int id,int x,int z)
            {
                var target=new Vector2(x,z)-origin;
                var u=field.units[id];
                Assert.IsTrue(field.Order(id,target,"ground"),u.motor.LastReason);
                for(int i=0;i<750 && !u.motor.Arrived;i++) field.Step();
                Assert.Less(Vector2.Distance(u.position,target),.05f);
            }
            Move(1,330,470);
            Move(0,319,470);
            long count=field.nav.TopologyGraphBuildCount;
            Move(0,341,470);
            var affected=field.nav.LastBakeReport.rebuiltRegionIds;
            Debug.Log($"Seam detour builds={field.nav.TopologyGraphBuildCount-count} regions={string.Join(",",affected)}");
            Assert.Greater(field.nav.TopologyGraphBuildCount,count);
            Assert.That(affected.Count,Is.InRange(1,2));
            Move(1,330,463);
            Move(0,319,470);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DelayedFailedAndReorderedTiles()
        {
            Action<GameObject,string> late=null;
            string path=null;
            world.TileLoaderForTests=(name,receive)=>
            {
                if(late==null)
                {
                    late=receive;
                    path=name;
                    receive(null,"injected");
                    return;
                }
                receive(AssetDatabase.LoadAssetAtPath<GameObject>(name),null);
            };
            world.FlyTo(new Vector3(66,0,288),18,BiomeWorldStreaming.FocusTarget.SystemCity);
            double deadline=Now+15;
            yield return null;
            while((late==null || !world.ViewReady || world.Requests+world.Prepared+world.Retrying!=0) && Now<deadline)
                yield return null;
            Assert.NotNull(late);
            Assert.AreEqual(1,world.Failures);
            Assert.IsTrue(world.ViewReady);
            int loads=world.Installed;
            late(AssetDatabase.LoadAssetAtPath<GameObject>(path),null);
            Assert.AreEqual(0,world.Prepared);
            Assert.AreEqual(loads,world.Installed);
            world.TileLoaderForTests=null;
        }
    }
}
#endif
