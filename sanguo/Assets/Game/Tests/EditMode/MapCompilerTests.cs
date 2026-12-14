using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public class MapCompilerTests
    {
        private MapAuthoring map;
        private MapDefinition snapshot;
        [SetUp]
        public void SetUp()
        {
            map = ScriptableObject.CreateInstance<MapAuthoring>();
            map.mapId = "compiler";
            MapEditing.AddChunk(map, Vector2Int.zero);
        }

        [TearDown]
        public void TearDown()
        {
            if (snapshot != null)
                Object.DestroyImmediate(snapshot);
            Object.DestroyImmediate(map);
        }

        [Test]
        public void SourceMutation_DoesNotAlterCompiledSnapshotAndMakesItStale()
        {
            snapshot = MapCompiler.Build(map);
            Assert.That(ContractValidation.IsCurrent(map, snapshot), Is.True);
            MapEditing.Paint(map, Vector2Int.zero, TerrainKind.Water, null);
            Assert.That(snapshot.terrainCells[0].terrain, Is.EqualTo(TerrainKind.Grass));
            Assert.That(ContractValidation.IsCurrent(map, snapshot), Is.False);
        }

        [Test]
        public void PaintingRoadAcrossWater_PreservesCompiledBlocker()
        {
            MapEditing.Paint(map, Vector2Int.one, TerrainKind.Water, RoadKind.Stone);
            snapshot = MapCompiler.Build(map);
            Assert.That(snapshot.obstacles.Any(x => x.obstacleId == "water:1:1" && x.surfaceIds.Contains("ground")), Is.True);
        }

        [Test]
        public void StairWithMatchingWallLanding_BuildsExplicitHeightContinuousPortal()
        {
            var stair = MapEditing.PlaceModule(map, ModuleKind.Stair, new Vector2(4, 4), new Vector2(4, 1), 0);
            var wall = MapEditing.PlaceModule(map, ModuleKind.Wall, new Vector2(8, 4), new Vector2(4, 1), 0);
            snapshot = MapCompiler.Build(map);
            Assert.That(snapshot.validationIssues, Is.Empty);
            ConnectorDefinition landing = snapshot.connectors.Find(x => x.fromSurfaceId == stair.instanceId + ":stair" && x.toSurfaceId == wall.instanceId + ":top");
            Assert.That(landing, Is.Not.Null);
            Assert.That(landing.entryUVH.z, Is.EqualTo(MapCompiler.WallHeight).Within(0.0001f));
            Assert.That(landing.exitUVH, Is.EqualTo(landing.entryUVH));
            Assert.That(snapshot.surfaces.Single(x => x.surfaceId == stair.instanceId + ":stair").heightModel.At(new Vector2(2, 4)), Is.EqualTo(0).Within(0.0001f));
        }

        [Test]
        public void StairWithoutLanding_ReportsInstanceSpecificBuildFailure()
        {
            var stair = MapEditing.PlaceModule(map, ModuleKind.Stair, new Vector2(4, 4), new Vector2(4, 1), 0);
            snapshot = MapCompiler.Build(map);
            Assert.That(snapshot.validationIssues.Any(x => x.code == "MISSING_STAIR_LANDING" && x.objectId.StartsWith(stair.instanceId)), Is.True);
            Assert.That(ContractValidation.IsCurrent(map, snapshot), Is.False);
        }

        [Test]
        public void WrongPortalHeight_IsReportedWithTheAuthoredEndpoint()
        {
            map.authoredSurfaces.Add(new NavigationSurface { surfaceId = "A", role = SurfaceRole.GatePassage, walkPolygonUV = MapCompiler.Rectangle(new Rect(1, 1, 2, 2)) });
            map.authoredSurfaces.Add(new NavigationSurface { surfaceId = "B", role = SurfaceRole.GatePassage, walkPolygonUV = MapCompiler.Rectangle(new Rect(3, 1, 2, 2)) });
            map.authoredConnectors.Add(new ConnectorDefinition { connectorId = "broken-height", fromSurfaceId = "A", toSurfaceId = "B", entryUVH = new Vector3(3, 2, 7), exitUVH = new Vector3(3, 2, 7), width = 1 });
            snapshot = MapCompiler.Build(map);
            var issue = snapshot.validationIssues.Single(x => x.code == "INVALID_PORTAL_ENDPOINT");
            Assert.That(issue.objectId, Is.EqualTo("broken-height"));
            Assert.That(issue.positionUVH, Is.EqualTo(new Vector3(3, 2, 7)));
        }
    }
}
