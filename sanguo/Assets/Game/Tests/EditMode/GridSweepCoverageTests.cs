using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class GridSweepCoverageTests
    {
        [Test]
        public void SameStateNavigators_ShareGeometryWithoutSharingFootprintOrPlanningGateState()
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "shared-domain";
            MapEditing.AddChunk(source, Vector2Int.zero);
            var gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(8, 8), new Vector2(2, 1), 0);
            var map = MapCompiler.Build(source);
            try
            {
                var nav = new SurfaceNavigator(map);
                var body = nav.WithFootprint(new NavigationAgentProfile { profileId = "infantry", radius = .5f });
                Assert.That(body.Domain, Is.SameAs(nav.Domain));
                using (nav.BeginGeometryQueries())
                {
                    Assert.That(nav.IsWalkable(new Vector3(.3f, 2, 0), "ground"), Is.True);
                    Assert.That(body.IsWalkable(new Vector3(.3f, 2, 0), "ground"), Is.False);
                }
                var owned = body.ForSquad("A", new PassageCoordinator());
                Assert.That(owned.Domain, Is.SameAs(nav.Domain));
                var planning = owned.ForPlanning(new SquadState { squadId = "A" });
                Assert.That(planning.Domain, Is.Not.SameAs(nav.Domain));
                planning.RequestGateStatus(gate.instanceId, GateStatus.Open);
                Assert.That(nav.State.gates[gate.instanceId].status, Is.EqualTo(GateStatus.Closed));
                Assert.That(body.AgentRadius("infantry"), Is.EqualTo(.5f));
                Assert.That(nav.AgentRadius("infantry"), Is.EqualTo(.18f));
            }
            finally { Object.DestroyImmediate(map); Object.DestroyImmediate(source); }
        }

        [Test]
        public void TerrainIndex_PreservesNegativeCoordinatesHolesDuplicatesAndSparseRemoteChunks()
        {
            var first = new TerrainCell { coord = new Vector2Int(-2, -1), terrain = TerrainKind.Water };
            var replacement = new TerrainCell { coord = first.coord, terrain = TerrainKind.Grass };
            var second = new TerrainCell { coord = new Vector2Int(0, -1) };
            var dense = new TerrainCellIndex(new[] { first, second, replacement });
            Assert.That(dense.UsesDenseStorage, Is.True);
            Assert.That(dense.TryGetValue(first.coord, out var value), Is.True);
            Assert.That(value, Is.EqualTo(replacement));
            Assert.That(dense.ContainsKey(new Vector2Int(-1, -1)), Is.False);
            Assert.That(dense.ContainsKey(new Vector2Int(int.MaxValue, int.MinValue)), Is.False);
            var remote = new TerrainCell { coord = new Vector2Int(int.MaxValue, int.MaxValue) };
            var sparse = new TerrainCellIndex(new[] { first, remote });
            Assert.That(sparse.UsesDenseStorage, Is.False);
            Assert.That(sparse.TryGetValue(remote.coord, out value), Is.True);
            Assert.That(value, Is.EqualTo(remote));
        }

        [Test]
        public void CorridorBroadPhase_ContainsEveryExactCapsuleContactForRandomAndAxisAlignedSweeps()
        {
            var random = new System.Random(7115);
            for (int i = 0; i < 250; i++)
            {
                Vector2 a = new((float)random.NextDouble() * 16 - 8, (float)random.NextDouble() * 16 - 8);
                Vector2 b = new((float)random.NextDouble() * 16 - 8, (float)random.NextDouble() * 16 - 8);
                if (i % 5 == 0) b.x = a.x;
                if (i % 7 == 0) b.y = a.y;
                float radius = new[] { .05f, .18f, .5f, 1.7f }[i % 4];
                var candidates = new HashSet<Vector2Int>();
                foreach (RectInt column in GridSweepCoverage.Columns(a, b, radius + NavGeometry.Epsilon))
                    foreach (Vector2Int coord in column.allPositionsWithin) candidates.Add(coord);
                for (int v = -11; v <= 11; v++)
                    for (int u = -11; u <= 11; u++)
                        if (NavGeometry.CapsuleIntersectsPolygon(a, b, radius, MapCompiler.Rectangle(new Rect(u, v, 1, 1))))
                            Assert.That(candidates.Contains(new Vector2Int(u, v)), Is.True, $"Missed {u},{v}; {a}->{b}; r={radius}");
            }
            int visited = 0;
            foreach (RectInt column in GridSweepCoverage.Columns(Vector2.zero, new Vector2(1000, 1000), .501f)) visited += column.height;
            Assert.That(visited, Is.LessThan(6000), "Long diagonal reverted to an area scan");
        }

        [Test]
        public void OptimizedGroundSweep_AgreesWithExhaustiveWaterAndObstacleOracle()
        {
            var source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "sweep-oracle";
            for (int v = 0; v < 3; v++)
                for (int u = 0; u < 3; u++) MapEditing.AddChunk(source, new Vector2Int(u, v));
            for (int i = 0; i < 10; i++) MapEditing.Paint(source, new Vector2Int(7 + i * 3, 12 + i), TerrainKind.Water, null);
            for (int i = 0; i < 12; i++) MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(3 + i * 3, 32), Vector2.one, 0);
            MapDefinition map = MapCompiler.Build(source);
            try
            {
                var domain = new NavigationDomain(map, new MapState());
                var profile = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
                var random = new System.Random(825);
                for (int i = 0; i < 300; i++)
                {
                    Vector2 a = new(1 + (float)random.NextDouble() * 46, 1 + (float)random.NextDouble() * 46);
                    Vector2 b = new(1 + (float)random.NextDouble() * 46, 1 + (float)random.NextDouble() * 46);
                    bool expected = true;
                    foreach (ObstacleDefinition obstacle in map.obstacles)
                        if (NavGeometry.CapsuleIntersectsPolygon(a, b, profile.radius, obstacle.polygonUV)) { expected = false; break; }
                    Assert.That(domain.CanSweep("ground", a, b, profile), Is.EqualTo(expected), $"{a}->{b}");
                }
            }
            finally
            {
                Object.DestroyImmediate(map);
                Object.DestroyImmediate(source);
            }
        }
    }
}
