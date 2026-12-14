using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class PrebakedPortalClearanceTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void FractionalWall_ClipsTheEntireRegionalCrossingToRealProxyClearance(bool horizontal)
        {
            var map = ScriptableObject.CreateInstance<MapDefinition>();
            var catalog = ScriptableObject.CreateInstance<PrebakedNavigationCatalog>();
            try
            {
                map.boundsUV = new Rect(0, 0, 64, 64);
                map.surfaces.Add(new NavigationSurface { surfaceId = "ground", walkPolygonUV = MapCompiler.Rectangle(map.boundsUV) });
                for (int v = 0; v < 64; v++)
                    for (int u = 0; u < 64; u++) map.terrainCells.Add(new TerrainCell { coord = new Vector2Int(u, v), terrain = TerrainKind.Grass });
                map.obstacles.Add(new ObstacleDefinition { obstacleId = "fractional-corner", surfaceIds = new List<string> { "ground" },
                    polygonUV = MapCompiler.Rectangle(horizontal ? new Rect(15.72f, 30, 1.28f, 4) : new Rect(30, 15.72f, 4, 1.28f)) });
                catalog.regionLinks.Add(new PrebakedRegionLink { portalId = "seam", width = 16,
                    fromUVH = horizontal ? new Vector3(8,31.25f) : new Vector3(31.25f,8),
                    toUVH = horizontal ? new Vector3(8,32.75f) : new Vector3(32.75f,8) });
                var links = PrebakedTrafficRegions.Links(map, catalog, null, .5f).ToArray();
                Assert.That(links.Length, Is.EqualTo(1));
                var domain = new NavigationDomain(map, new MapState());
                var profile = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
                foreach (var link in links)
                {
                    Vector3 a = UnityNavMeshWorld.FromNative(link.startPosition), b = UnityNavMeshWorld.FromNative(link.endPosition);
                    Vector2 normal = ((Vector2)(b - a)).normalized;
                    Vector3 tangent = new Vector3(-normal.y, normal.x);
                    foreach (float edge in new[] { -.5f, 0, .5f })
                        Assert.That(domain.CanSweep("ground", a + tangent * (link.width * edge), b + tangent * (link.width * edge), profile), Is.True, "The whole native link width must clear the fractional wall");
                }
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(map); }
        }

        [Test]
        public void ExactDiameterOpening_TangentContactDoesNotEraseItsSingleLegalCrossing()
        {
            var map = ScriptableObject.CreateInstance<MapDefinition>();
            var catalog = ScriptableObject.CreateInstance<PrebakedNavigationCatalog>();
            try
            {
                map.obstacles.Add(new ObstacleDefinition { obstacleId = "wall", surfaceIds = new List<string> { "ground" }, polygonUV = MapCompiler.Rectangle(new Rect(30,1,4,1)) });
                catalog.regionLinks.Add(new PrebakedRegionLink { portalId = "one-cell", width = 1, fromUVH = new Vector3(31.25f,.5f), toUVH = new Vector3(32.75f,.5f) });
                Assert.That(PrebakedTrafficRegions.Links(map, catalog, null, .5f).Count(), Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(map); }
        }
    }
}
