using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class NavigationBlockerIndexTests
    {
        [Test]
        public void BroadPhaseRetainsBlockersAcrossTileBoundariesAndLongSweeps()
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "blocker-index-test";
            for (int x = -1; x < 3; x++) MapEditing.AddChunk(source, new Vector2Int(x, 0));
            var map = MapCompiler.Build(source);
            try
            {
                for (int i = 0; i < 10; i++)
                    map.obstacles.Add(new ObstacleDefinition { obstacleId = "indexed:" + i,
                        polygonUV = MapCompiler.Rectangle(new Rect(i == 0 ? 15.8f : -14 + i * 3, i == 0 ? 7 : 12, .4f, 1)),
                        surfaceIds = new List<string> { "ground" } });
                var domain = new NavigationDomain(map, new MapState());
                var profile = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
                Assert.That(domain.CanWalk("ground", new Vector2(15.5f, 7.5f), profile), Is.False);
                Assert.That(domain.CanWalk("ground", new Vector2(16.5f, 7.5f), profile), Is.False);
                Assert.That(domain.CanSweep("ground", new Vector2(14, 7.5f), new Vector2(18, 7.5f), profile), Is.False);
                Assert.That(domain.CanSweep("ground", new Vector2(-10, 7.5f), new Vector2(40, 7.5f), profile), Is.False);
                Assert.That(domain.CanSweep("ground", new Vector2(-10, 5), new Vector2(40, 5), profile), Is.True);
                Assert.That(domain.CanWalk("ground", new Vector2(-11, 12.5f), profile), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(map);
                Object.DestroyImmediate(source);
            }
        }
    }
}
