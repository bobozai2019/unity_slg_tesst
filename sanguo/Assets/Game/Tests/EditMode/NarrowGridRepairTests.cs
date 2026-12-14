using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public sealed class NarrowGridRepairTests
    {
        public static IEnumerable<TestCaseData> Cases()
        {
            foreach (float angle in new[] { 0f, 15f, 30f, 45f, 60f, 90f })
                foreach (float offset in new[] { -.13f, 0f, .17f })
                    yield return new TestCaseData(angle, offset, 1.28f, true);
            foreach (float angle in new[] { 0f, 30f, 90f })
                foreach (float width in new[] { 1.04f, .96f })
                    yield return new TestCaseData(angle, .13f, width, width > 1);
        }
        [TestCaseSource(nameof(Cases))]
        public void ThinHallBetweenCoarseSamplesPreservesFootprintAndLayer(float angle, float offset, float width, bool expected)
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>(); source.mapId = "thin-hall";
            for (int x = 0; x < 3; x++) for (int y = 0; y < 3; y++) MapEditing.AddChunk(source, new Vector2Int(x, y));
            float radians = angle * Mathf.Deg2Rad;
            Vector2 World(Vector2 p) => new Vector2(24 + offset + p.x * Mathf.Cos(radians) - p.y * Mathf.Sin(radians), 24 + p.x * Mathf.Sin(radians) + p.y * Mathf.Cos(radians));
            float half = width * .5f;
            var local = new[] { new Vector2(-6,-14),new Vector2(6,-14),new Vector2(6,-8),new Vector2(half,-8),new Vector2(half,8),new Vector2(6,8),new Vector2(6,14),new Vector2(-6,14),new Vector2(-6,8),new Vector2(-half,8),new Vector2(-half,-8),new Vector2(-6,-8) };
            var polygon = new List<Vector2>(); foreach (var p in local) polygon.Add(World(p));
            source.authoredSurfaces.Add(new NavigationSurface { surfaceId = "hall", role = SurfaceRole.WallTop, walkPolygonUV = polygon, heightModel = new HeightModel { baseHeight = 4 } });
            var map = MapCompiler.Build(source);
            try
            {
                Assert.That(map.validationIssues, Is.Empty);
                var nav = new SurfaceNavigator(map, customProfiles: new[] { new NavigationAgentProfile { profileId = "infantry", radius = .5f } });
                Vector3 Pose(Vector2 p) { var uv = World(p); return new Vector3(uv.x, uv.y, 4); }
                var start = Pose(new Vector2(-2,-11)); var goal = Pose(new Vector2(2,11));
                foreach (bool reverse in new[] { false, true })
                {
                    var result = nav.FindPath(reverse ? goal : start, "hall", reverse ? start : goal, "hall", "infantry", nav.NavRevision);
                    Assert.That(result.status == PathStatus.Success, Is.EqualTo(expected), angle + ":" + offset + ":" + width + ":" + result.reason);
                    if (!expected) continue;
                    foreach (var point in result.waypoints) Assert.That(point.surfaceId, Is.EqualTo("hall"));
                    for (int i = 1; i < result.waypoints.Count; i++)
                        Assert.That(nav.CanSweep("hall", result.waypoints[i-1].uvh, result.waypoints[i].uvh), Is.True, "Unsafe footprint segment");
                }
                Assert.That(nav.FindPath(start, "hall", new Vector3(24,24), "ground", "infantry", nav.NavRevision).status, Is.EqualTo(PathStatus.UNREACHABLE), "Projected overlap cannot invent a layer connector");
            }
            finally { Object.DestroyImmediate(map); Object.DestroyImmediate(source); }
        }
    }
}
