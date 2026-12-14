using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public class MapEditingTests
    {
        private MapAuthoring map;
        [SetUp]
        public void SetUp()
        {
            map = ScriptableObject.CreateInstance<MapAuthoring>();
            map.mapId = "expansion";
            map.chunkSizeUV = 4;
            for (int u = 0; u < 2; u++)
                for (int v = 0; v < 2; v++)
                    MapEditing.AddChunk(map, new Vector2Int(u, v));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(map);
        }

        [Test]
        public void ExpandTwoByTwoToThreeByThree_PreservesOldIdsAndCoordinates()
        {
            var rock = MapEditing.PlaceModule(map, ModuleKind.Rock, new Vector2(2, 2), Vector2.one, 0);
            string id = rock.instanceId;
            var oldPosition = rock.positionUVH;
            var oldChunkIds = map.chunks.Select(x => x.chunkId).ToArray();
            for (int u = -1; u < 2; u++)
                for (int v = -1; v < 2; v++)
                    MapEditing.AddChunk(map, new Vector2Int(u, v));
            Assert.That(map.chunks.Count, Is.EqualTo(9));
            Assert.That(map.terrainCells.Count, Is.EqualTo(144));
            Assert.That(rock.instanceId, Is.EqualTo(id));
            Assert.That(rock.positionUVH, Is.EqualTo(oldPosition));
            Assert.That(oldChunkIds.All(x => map.chunks.Exists(c => c.chunkId == x)), Is.True);
            Assert.That(ContractValidation.Validate(map), Is.Empty);
        }

        [Test]
        public void CrossSeamModule_HasOneInstanceAndBothChunkReferences()
        {
            var wall = MapEditing.PlaceModule(map, ModuleKind.Wall, new Vector2(4, 2), new Vector2(4, 1), 0);
            Assert.That(wall.overlappedChunkIds.Count, Is.EqualTo(2));
            Assert.That(map.moduleInstances.Count, Is.EqualTo(1));
            Assert.That(wall.owningChunkId, Is.EqualTo("chunk:1:0"));
        }

        [Test]
        public void RoadPaint_DoesNotEraseWaterOrObstacle()
        {
            MapEditing.Paint(map, Vector2Int.one, TerrainKind.Water, null);
            var rock = MapEditing.PlaceModule(map, ModuleKind.Rock, Vector2.one, Vector2.one, 0);
            MapEditing.Paint(map, Vector2Int.one, null, RoadKind.Stone);
            var cell = map.terrainCells.Find(x => x.coord == Vector2Int.one);
            Assert.That(cell.terrain, Is.EqualTo(TerrainKind.Water));
            Assert.That(cell.road, Is.EqualTo(RoadKind.Stone));
            Assert.That(map.moduleInstances[0], Is.SameAs(rock));
        }

        [Test]
        public void FloodFill_StopsAtDifferentTerrainAndMapBoundary()
        {
            for (int v = 0; v < 8; v++)
                MapEditing.Paint(map, new Vector2Int(3, v), TerrainKind.Water, null);
            int count = MapEditing.FloodFill(map, Vector2Int.zero, TerrainKind.Dirt, null);
            Assert.That(count, Is.EqualTo(24));
            Assert.That(map.terrainCells.Count(cell => cell.coord.x < 3 && cell.terrain == TerrainKind.Dirt), Is.EqualTo(24));
            Assert.That(map.terrainCells.Find(x => x.coord == new Vector2Int(4, 0)).terrain, Is.EqualTo(TerrainKind.Grass));
            Assert.That(MapEditing.Paint(map, new Vector2Int(-1, 0), TerrainKind.Dirt, null), Is.False);
        }

        [Test]
        public void WallAndGateInterfaces_SnapToExactSharedEdgeWithoutChangingVariants()
        {
            var wall = MapEditing.PlaceModule(map, ModuleKind.Wall, new Vector2(2, 2), new Vector2(4, 1.28f), 0);
            var gate = MapEditing.PlaceModule(map, ModuleKind.Gate, new Vector2(5.93f, 2), new Vector2(4, 1.28f), 2);
            Assert.That(MapCompiler.Bounds(gate).xMin, Is.EqualTo(MapCompiler.Bounds(wall).xMax).Within(0.00001f));
            Assert.That(gate.orientationVariant, Is.EqualTo(2));
        }

        [Test]
        public void CornerOnlyOverlap_DoesNotCreateAFakeSnappedPortal()
        {
            MapEditing.PlaceModule(map, ModuleKind.Wall, new Vector2(2, 2), new Vector2(4, 1.28f), 0);
            Vector2 candidate = new Vector2(6, 3.27f);
            Assert.That(MapEditing.SnapModule(map, ModuleKind.Wall, candidate, new Vector2(4, 1.28f)), Is.EqualTo(candidate));
        }
    }
}
