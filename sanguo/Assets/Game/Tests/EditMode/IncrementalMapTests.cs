using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public class IncrementalMapTests
    {
        private MapAuthoring source;
        private readonly List<MapDefinition> snapshots = new();
        private MapCompilationCache compiler;
        private NavMeshBakeCache grids;
        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "incremental-map";
            source.chunkSizeUV = 8;
            for (int u = 0; u < 3; u++)
                for (int v = 0; v < 3; v++)
                    MapEditing.AddChunk(source, new Vector2Int(u, v));
            compiler = new MapCompilationCache();
            grids = new NavMeshBakeCache();
        }

        [TearDown]
        public void TearDown()
        {
            grids.Dispose();
            foreach (MapDefinition map in snapshots)
                Object.DestroyImmediate(map);
            snapshots.Clear();
            Object.DestroyImmediate(source);
        }

        private MapDefinition Build(bool cached = true)
        {
            MapDefinition map = MapCompiler.Build(source, cached ? compiler : null);
            snapshots.Add(map);
            return map;
        }

        private static PathResult Path(SurfaceNavigator nav, Vector3 start, Vector3 goal) => nav.FindPath(start, "ground", goal, "ground", "infantry", nav.NavRevision);
        private void AssertSnapshotMatchesCold(MapDefinition incremental)
        {
            Assert.That(JsonUtility.ToJson(incremental), Is.EqualTo(JsonUtility.ToJson(Build(false))), "Incremental snapshot differs from a cold compile of the same source.");
        }

        private static void AssertPathMatchesCold(SurfaceNavigator warm, SurfaceNavigator cold, Vector3 start, Vector3 goal)
        {
            PathResult actual = Path(warm, start, goal), expected = Path(cold, start, goal);
            Assert.That(actual.status, Is.EqualTo(expected.status));
            Assert.That(actual.waypoints.Select(x => SurfaceNavigator.PointKey(x.uvh, x.surfaceId)), Is.EqualTo(expected.waypoints.Select(x => SurfaceNavigator.PointKey(x.uvh, x.surfaceId))));
        }

        [Test]
        public void UnchangedBuild_ReusesAllChunksAndDoesNotAliasSnapshots()
        {
            var wall = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(12, 12), new Vector2(3, 1), 0);
            var next = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(15, 12), new Vector2(3, 1), 0);
            MapDefinition first = Build();
            string before = JsonUtility.ToJson(first);
            first.surfaces.Find(x => x.surfaceId == wall.instanceId + ":top").walkPolygonUV[0] = new Vector2(999, 999);
            first.connectors[0].width = 999;
            MapDefinition second = Build();
            Assert.That(JsonUtility.ToJson(second), Is.EqualTo(before));
            Assert.That(second.buildReport.rebuiltChunks, Is.Empty);
            Assert.That(second.buildReport.reusedChunks.Count, Is.EqualTo(9));
            Assert.That(second.buildReport.generatedModules, Is.Zero);
            Assert.That(second.buildReport.rebuiltSurfacePairs, Is.Zero);
            Assert.That(second.buildReport.reusedSurfacePairs, Is.GreaterThan(0));
        }

        [Test]
        public void CornerPaint_RebuildsNeighborsAndReusesDistantGeometry()
        {
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(20, 20), Vector2.one, 0);
            Build();
            MapEditing.Paint(source, Vector2Int.one, TerrainKind.Water, RoadKind.Stone);
            MapDefinition edited = Build();
            Assert.That(edited.buildReport.changedChunks, Is.EquivalentTo(new[] { "chunk:0:0" }));
            Assert.That(edited.buildReport.rebuiltChunks, Is.EquivalentTo(new[] { "chunk:0:0", "chunk:0:1", "chunk:1:0", "chunk:1:1" }));
            Assert.That(edited.buildReport.reusedChunks.Count, Is.EqualTo(5));
            Assert.That(edited.buildReport.generatedModules, Is.Zero, "Distant rock geometry was unnecessarily regenerated.");
            Assert.That(edited.obstacles.Any(x => x.obstacleId == "water:1:1"), Is.True);
            AssertSnapshotMatchesCold(edited);
        }

        [Test]
        public void DirectInspectorMoveAndDelete_InvalidateOldAndNewFootprintsWithoutTouch()
        {
            var rock = MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), Vector2.one, 0);
            Build();
            int revision = source.sourceRevision;
            rock.positionUVH = new Vector3(20, 20, 0);
            MapEditing.RebuildChunkMetadata(source);
            MapDefinition moved = Build();
            Assert.That(source.sourceRevision, Is.EqualTo(revision));
            Assert.That(moved.buildReport.changedChunks, Does.Contain("chunk:0:0").And.Contain("chunk:2:2"));
            var nav = new SurfaceNavigator(moved);
            Assert.That(nav.IsWalkable(new Vector3(4, 4, 0), "ground"), Is.True);
            Assert.That(nav.IsWalkable(new Vector3(20, 20, 0), "ground"), Is.False);
            Assert.That(moved.obstacles.Count(x => x.obstacleId == rock.instanceId), Is.EqualTo(1));
            AssertSnapshotMatchesCold(moved);
            source.moduleInstances.Clear();
            MapDefinition deleted = Build();
            Assert.That(deleted.obstacles.Any(x => x.obstacleId == rock.instanceId), Is.False);
            AssertSnapshotMatchesCold(deleted);
        }

        [Test]
        public void InvalidIntermediateSource_DoesNotPoisonLastValidCache()
        {
            Build();
            var duplicate = MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), Vector2.one, 0);
            source.moduleInstances.Add(duplicate);
            Assert.That(Build().validationIssues, Is.Not.Empty);
            source.moduleInstances.RemoveAt(1);
            MapDefinition fixedMap = Build();
            Assert.That(fixedMap.validationIssues, Is.Empty);
            AssertSnapshotMatchesCold(fixedMap);
        }

        [Test]
        public void StaleOwnerAfterCrossChunkInspectorMove_IsRejectedUntilMetadataIsRebuilt()
        {
            var rock = MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), Vector2.one, 0);
            Build();
            rock.positionUVH = new Vector3(20, 20, 0);
            MapDefinition invalid = Build();
            Assert.That(invalid.validationIssues.Any(x => x.code == "INVALID_OWNER"), Is.True);
            Assert.That(invalid.validationIssues.First(x => x.code == "INVALID_OWNER").positionUVH, Is.EqualTo(rock.positionUVH));
            Assert.That(invalid.validationIssues.Any(x => x.code == "INVALID_CHUNK_REFERENCES"), Is.True);
            MapEditing.RebuildChunkMetadata(source);
            MapDefinition fixedMap = Build();
            Assert.That(fixedMap.validationIssues, Is.Empty);
            Assert.That(fixedMap.moduleInstances.Single().instanceId, Is.EqualTo(rock.instanceId));
            AssertSnapshotMatchesCold(fixedMap);
        }

        [Test]
        public void InconsistentChunkBounds_AreRejectedBeforeUsingAnyCachedTile()
        {
            Build();
            source.chunks[0].boundsUV = new Rect(0, 0, 1, 1);
            Assert.That(Build().validationIssues.Any(x => x.code == "INVALID_CHUNK_BOUNDS"), Is.True);
            source.chunks[0].boundsUV = new Rect(0, 0, 8, 8);
            AssertSnapshotMatchesCold(Build());
        }

        [Test]
        public void CrossChunkWallChange_RebuildsBothReferencesAndSharedPortal()
        {
            var first = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(7, 4), new Vector2(4, 1), 0);
            var second = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(11, 4), new Vector2(4, 1), 0);
            MapDefinition original = Build();
            Assert.That(original.connectors.Any(x => x.fromSurfaceId.StartsWith(first.instanceId) && x.toSurfaceId.StartsWith(second.instanceId) || x.fromSurfaceId.StartsWith(second.instanceId) && x.toSurfaceId.StartsWith(first.instanceId)), Is.True);
            second.positionUVH.x += 1;
            MapDefinition edited = Build();
            Assert.That(edited.connectors, Is.Empty);
            Assert.That(edited.buildReport.changedChunks, Does.Contain("chunk:1:0"));
            AssertSnapshotMatchesCold(edited);
        }

        [Test]
        public void WarmNavigation_ReusesNativeBakeAndMatchesColdPath()
        {
            MapDefinition map = Build();
            var first = new SurfaceNavigator(map, bakeCache: grids);
            Assert.That(Path(first, new Vector3(1, 1, 0), new Vector3(23, 23, 0)).status, Is.EqualTo(PathStatus.Success));
            var second = new SurfaceNavigator(Build(), bakeCache: grids);
            AssertPathMatchesCold(second, new SurfaceNavigator(map), new Vector3(1, 1, 0), new Vector3(23, 23, 0));
            Assert.That(second.LastBakeReport.builtWorlds, Is.Zero);
            Assert.That(second.LastBakeReport.reusedWorlds, Is.EqualTo(1));
            Assert.That(second.LastBakeReport.sourceHash, Is.EqualTo(map.sourceHash));
        }

        [Test]
        public void WaterAtChunkCorner_InvalidatesDiagonalFootprintHalo()
        {
            var profiles = new[]
            {
                new NavigationAgentProfile
                {
                    profileId = "wide",
                    radius = 0.4f
                }
            };
            MapDefinition original = Build();
            var first = new SurfaceNavigator(original, customProfiles: profiles, bakeCache: grids);
            Vector3 point = new Vector3(7.75f, 7.75f, 0);
            Assert.That(first.IsWalkable(point, "ground", "wide"), Is.True);
            first.GetWalkablePoints("wide");
            MapEditing.Paint(source, new Vector2Int(8, 8), TerrainKind.Water, null);
            MapDefinition edited = Build();
            var warm = new SurfaceNavigator(edited, customProfiles: profiles, bakeCache: grids);
            Assert.That(warm.IsWalkable(point, "ground", "wide"), Is.False);
            var points = warm.GetWalkablePoints("wide");
            Assert.That(points.Any(x => x.uvh == point), Is.False);
            Assert.That(warm.LastBakeReport.builtWorlds, Is.EqualTo(1));
            Assert.That(warm.LastBakeReport.sourceHash, Is.EqualTo(edited.sourceHash));
            Assert.That(points.Select(x => SurfaceNavigator.PointKey(x.uvh, x.surfaceId)), Is.EqualTo(new SurfaceNavigator(edited, customProfiles: profiles).GetWalkablePoints("wide").Select(x => SurfaceNavigator.PointKey(x.uvh, x.surfaceId))));
        }

        [TestCase(0.5f)]
        [TestCase(0.3f)]
        public void NegativeExpansion_PreservesSeamRouteAndMatchesColdNavMesh(float step)
        {
            var first = new SurfaceNavigator(Build(), gridStep: step, bakeCache: grids);
            first.GetWalkablePoints();
            string oldId = source.chunks[0].chunkId;
            MapEditing.AddChunk(source, new Vector2Int(-1, 0));
            MapDefinition expanded = Build();
            Assert.That(expanded.chunks[0].chunkId, Is.EqualTo(oldId));
            var warm = new SurfaceNavigator(expanded, gridStep: step, bakeCache: grids);
            AssertPathMatchesCold(warm, new SurfaceNavigator(expanded, gridStep: step), new Vector3(-7, 4, 0), new Vector3(20, 20, 0));
            Assert.That(Path(warm, new Vector3(-7, 4, 0), new Vector3(20, 20, 0)).status, Is.EqualTo(PathStatus.Success));
            Assert.That(warm.LastBakeReport.reusedWorlds, Is.EqualTo(1));
            AssertSnapshotMatchesCold(expanded);
        }

        [Test]
        public void RemovedChunk_RejectsOldDestinationAndRemovesNativePoints()
        {
            var first = new SurfaceNavigator(Build(), bakeCache: grids);
            first.GetWalkablePoints();
            source.chunks.RemoveAll(x => x.coordXY == new Vector2Int(2, 2));
            source.terrainCells.RemoveAll(x => MapEditing.ChunkCoord(x.coord, 8) == new Vector2Int(2, 2));
            MapEditing.RebuildChunkMetadata(source);
            MapDefinition removed = Build();
            var warm = new SurfaceNavigator(removed, bakeCache: grids);
            Assert.That(Path(warm, new Vector3(1, 1, 0), new Vector3(20, 20, 0)).status, Is.EqualTo(PathStatus.OUTSIDE_MAP));
            Assert.That(warm.GetWalkablePoints().Any(x => x.uvh.x > 16 && x.uvh.y > 16), Is.False);
            Assert.That(removed.buildReport.removedChunks, Does.Contain("chunk:2:2"));
            AssertSnapshotMatchesCold(removed);
        }

        [Test]
        public void RoadCostEdit_RefreshesCachedWeightsAndChoosesCheaperRoute()
        {
            var original = new SurfaceNavigator(Build(), bakeCache: grids);
            var plain = Path(original, new Vector3(1, 4.5f, 0), new Vector3(7, 4.5f, 0));
            MapEditing.FillRect(source, new Vector2Int(1, 3), new Vector2Int(6, 3), null, RoadKind.Stone);
            MapDefinition map = Build();
            var warm = new SurfaceNavigator(map, bakeCache: grids);
            PathResult route = Path(warm, new Vector3(1, 4.5f, 0), new Vector3(7, 4.5f, 0));
            Assert.That(route.status, Is.EqualTo(PathStatus.Success));
            Assert.That(route.waypoints.Min(x => x.uvh.y), Is.LessThan(plain.waypoints.Min(x => x.uvh.y) - .25f));
            Assert.That(warm.LastBakeReport.sourceHash, Is.EqualTo(map.sourceHash));
            AssertPathMatchesCold(warm, new SurfaceNavigator(map), new Vector3(1, 4.5f, 0), new Vector3(7, 4.5f, 0));
        }

        [Test]
        public void MovedModule_UpdatesCachedOldAndNewGridFootprints()
        {
            var rock = MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), Vector2.one, 0);
            var original = new SurfaceNavigator(Build(), bakeCache: grids);
            Vector3 oldPoint = new Vector3(3.75f, 3.75f, 0), newPoint = new Vector3(3.75f, 5.75f, 0);
            Assert.That(original.IsWalkable(oldPoint, "ground"), Is.False);
            rock.positionUVH.y = 6;
            MapDefinition map = Build();
            var warm = new SurfaceNavigator(map, bakeCache: grids);
            var points = warm.GetWalkablePoints();
            Assert.That(warm.IsWalkable(oldPoint, "ground"), Is.True);
            Assert.That(warm.IsWalkable(newPoint, "ground"), Is.False);
            Assert.That(warm.LastBakeReport.builtWorlds, Is.EqualTo(1));
            AssertPathMatchesCold(warm, new SurfaceNavigator(map), new Vector3(1, 1, 0), new Vector3(7, 7, 0));
        }

        [Test]
        public void GateStateChange_ChangesLinksWithoutRebakingGeometry()
        {
            var gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(12, 12), new Vector2(2, 1), 0);
            MapDefinition map = Build();
            var nav = new SurfaceNavigator(map, bakeCache: grids);
            Assert.That(nav.GetWalkablePoints().Any(x => x.surfaceId == gate.instanceId + ":passage"), Is.False);
            long builds = nav.TopologyGraphBuildCount;
            nav.RequestGateStatus(gate.instanceId, GateStatus.Open);
            Assert.That(nav.GetWalkablePoints().Any(x => x.surfaceId == gate.instanceId + ":passage"), Is.True);
            Assert.That(nav.TopologyGraphBuildCount, Is.EqualTo(builds));
            Assert.That(nav.LastBakeReport.reusedWorlds, Is.EqualTo(1));
            var cold = new SurfaceNavigator(map);
            cold.RequestGateStatus(gate.instanceId, GateStatus.Open);
            AssertPathMatchesCold(nav, cold, new Vector3(12, 10, 0), new Vector3(12, 14, 0));
        }

        [Test]
        public void ProfileRadiusChange_RequiresAnotherNativeBakeEvenWithSameProfileId()
        {
            MapDefinition map = Build();
            var narrow = new[]
            {
                new NavigationAgentProfile
                {
                    profileId = "same",
                    radius = 0.18f
                }
            };
            new SurfaceNavigator(map, customProfiles: narrow, bakeCache: grids).GetWalkablePoints("same");
            var wide = new[]
            {
                new NavigationAgentProfile
                {
                    profileId = "same",
                    radius = 0.4f
                }
            };
            var changed = new SurfaceNavigator(map, customProfiles: wide, bakeCache: grids);
            var points = changed.GetWalkablePoints("same");
            Assert.That(changed.LastBakeReport.builtWorlds, Is.EqualTo(1));
            Assert.That(changed.IsWalkable(new Vector3(.25f,4), "ground", "same"), Is.False);
            Assert.That(new SurfaceNavigator(map, customProfiles: narrow).IsWalkable(new Vector3(.25f,4), "ground", "same"), Is.True);
        }
    }
}
