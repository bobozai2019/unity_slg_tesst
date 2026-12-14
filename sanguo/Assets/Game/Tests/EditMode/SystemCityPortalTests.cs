using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public sealed class SystemCityPortalTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private readonly MapCompilationCache compiler = new();
        private SystemCityPlan plan;

        private void Compile(int radius)
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "portal-" + radius;
            source.chunkSizeUV = 40;
            MapEditing.AddChunk(source,Vector2Int.zero);
            plan = new SystemCityPlan { innerRadius = radius, gateSide = 1 };
            var city = new SystemCityGeometry(plan);
            source.worldOrigin = city.Center - new Vector2(20,20);
            source.systemCities = new[] { city };
            map = MapCompiler.Build(source, compiler);
            Assert.IsEmpty(map.validationIssues,map.validationIssues.FirstOrDefault()?.reason);
        }

        [TearDown]
        public void Release()
        {
            if (map) Object.DestroyImmediate(map);
            if (source) Object.DestroyImmediate(source);
        }

        [Test]
        public void SlantedPassagePrebakedAndRuntimeMatch()
        {
            Compile(8);
            var catalog = ScriptableObject.CreateInstance<PrebakedNavigationCatalog>();
            var nav = new SurfaceNavigator(map);
            using var cache = new NavMeshBakeCache();
            try
            {
                catalog.mapId = map.mapId;
                catalog.sourceHash = map.sourceHash;
                catalog.compilerVersion = map.compilerVersion;
                catalog.worldRevision = map.worldRevision;
                catalog.unityVersion = Application.unityVersion;
                using (var baked = new UnityNavMeshWorld(map))
                    foreach (var data in baked.BakeData) catalog.data.Add(Object.Instantiate(data));
                cache.BindPrebaked(map,catalog);
                var loaded = new SurfaceNavigator(map,bakeCache:cache);
                var doors = map.connectors.Where(c=>c.gateId=="frontier:south").ToArray();
                Vector3 axis = (doors[1].entryUVH - doors[0].entryUVH).normalized;
                Vector3 a = doors[1].entryUVH + axis * 3;
                Vector3 b = doors[0].entryUVH - axis * 3;
                foreach (var test in new[] {nav,loaded})
                {
                    var result = test.FindPath(a,"ground",b,"ground","infantry",test.NavRevision);
                    Assert.AreEqual(PathStatus.Success,result.status,result.reason);
                    Assert.IsTrue(result.waypoints.Any(w=>w.surfaceId=="frontier:south:passage"));
                    Assert.IsFalse(test.CanSweep("ground",a,b));
                    for (int i=1; i<result.waypoints.Count; i++)
                    {
                        var prev = result.waypoints[i-1];
                        var next = result.waypoints[i];
                        if (prev.surfaceId == next.surfaceId)
                            Assert.IsTrue(test.CanSweep(prev.surfaceId,prev.uvh,next.uvh));
                    }
                }
                Assert.Zero(loaded.TopologyGraphBuildCount);
            }
            finally
            {
                nav.ReleaseNativeNavigation();
                cache.Dispose();
                foreach (var data in catalog.data) Object.DestroyImmediate(data);
                Object.DestroyImmediate(catalog);
            }
        }

        [TestCase(8)]
        [TestCase(10)]
        public void StaticSurfacesSurviveNineTrafficSignatures(int radius)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Compile(radius);
            var compileMs = timer.Elapsed.TotalMilliseconds;
            var warm = MapCompiler.Build(source,compiler);
            try { Assert.IsEmpty(warm.buildReport.rebuiltChunks); }
            finally { Object.DestroyImmediate(warm); }
            using var cache = new NavMeshBakeCache();
            var traffic = new PassageCoordinator();
            var body = new MemberState { memberId = "blocker", positionUVH = new Vector3(16,6) };
            traffic.Register(body,.5f,"stationary");
            var nav = new SurfaceNavigator(map,bakeCache:cache).ForSquad("mover",traffic);
            Vector3 a = new(3,3), b = new(37,3);
            PathResult Route() => nav.FindPath(a,"ground",b,"ground","infantry",nav.NavRevision);
            var direct = Route();
            Assert.AreEqual(PathStatus.Success,direct.status,direct.reason);
            Assert.AreEqual(1,nav.TopologyGraphBuildCount);
            Assert.AreEqual(1,cache.ActiveWorldCount);
            double cold = nav.TotalGraphBuildMilliseconds;
            Assert.Less(cold+compileMs,2000);
            var profile = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
            var baseline = cache.Get(map,profile);
            Assert.IsTrue(nav.RequestGateStatus("frontier:south",GateStatus.Closed));
            Assert.AreEqual(PathStatus.Success,Route().status);
            Assert.IsTrue(nav.RequestGateStatus("frontier:south",GateStatus.Open));
            Assert.AreEqual(1,nav.TopologyGraphBuildCount);
            var seen = new HashSet<Vector3>();
            long peak = 0;
            for (int i = 0; i < 10; i++)
            {
                body.positionUVH = new Vector3(7+3*(i%9),3);
                seen.Add(body.positionUVH);
                var blockers = traffic.CaptureOtherSquads("mover");
                Assert.IsFalse(blockers.CanSweep(a,b,.5f));
                var route = Route();
                Assert.AreEqual(PathStatus.Success,route.status,$"{i}: {route.reason}");
                Assert.That(Vector3.Distance(route.waypoints.Last().uvh,b),Is.LessThan(.01f));
                for (int j=1; j<route.waypoints.Count; j++)
                {
                    var p = route.waypoints[j-1].uvh;
                    var q = route.waypoints[j].uvh;
                    Assert.IsTrue(blockers.CanSweep(p,q,.5f));
                    Assert.IsTrue(nav.CanSweep("ground",p,q));
                }
                var baked = cache.Get(map,profile,blockers);
                Assert.AreEqual(1,baked.CreatedSurfaces);
                Assert.AreSame(baseline.BakeData[1],baked.BakeData[1]);
                Assert.LessOrEqual(cache.ActiveWorldCount,8);
                peak = Math.Max(peak,cache.CachedNativeBytes);
                Debug.Log($"block={body.positionUVH} route={route.waypoints.Count} created={baked.CreatedSurfaces} registrations={baked.Registrations} ms={baked.BuildMilliseconds:F2} slots={cache.ActiveWorldCount}");
            }
            Assert.AreEqual(9,seen.Count);
            Assert.AreEqual(11,nav.TopologyGraphBuildCount);
            Assert.AreEqual(3,cache.Evictions);
            Debug.Log($"B={radius} cells={map.terrainCells.Count} surfaces={map.surfaces.Count} edges={map.connectors.Count} compile={compileMs:F2} cold={cold:F2} ms={nav.TotalGraphBuildMilliseconds:F2} hits={cache.Hits} evictions={cache.Evictions} bytes={peak}");
            cache.Dispose();
            Assert.Zero(cache.ActiveWorldCount);
            Assert.IsTrue(baseline.IsDisposed);
        }
    }
}
