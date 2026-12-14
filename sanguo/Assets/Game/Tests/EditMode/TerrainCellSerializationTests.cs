using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class TerrainCellSerializationTests
    {
        [Test]
        public void ExistingCellJsonRetainsCoordinatesTerrainAndRoadWithoutSchemaChanges()
        {
            // Captured from the previous reference-type representation.
            const string original = "{\"coord\":{\"x\":-2,\"y\":3},\"terrain\":2,\"road\":2}";
            TerrainCell cell = JsonUtility.FromJson<TerrainCell>(original);
            Assert.That(cell.coord, Is.EqualTo(new Vector2Int(-2, 3)));
            Assert.That(cell.terrain, Is.EqualTo(TerrainKind.Water));
            Assert.That(cell.road, Is.EqualTo(RoadKind.Stone));
            Assert.That(JsonUtility.ToJson(cell), Is.EqualTo(original));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IndexReadsUpdatedCellValuesFromTheSameCoordinate(bool sparse)
        {
            var cells = new List<TerrainCell>
            {
                new TerrainCell { coord = new Vector2Int(-2, -1), terrain = TerrainKind.Grass },
                new TerrainCell { coord = sparse ? new Vector2Int(int.MaxValue, int.MaxValue) : new Vector2Int(0, -1) }
            };
            var index = new TerrainCellIndex(cells);
            Assert.That(index.UsesDenseStorage, Is.EqualTo(!sparse));
            TerrainCell changed = cells[0];
            changed.terrain = TerrainKind.Water;
            changed.road = RoadKind.Stone;
            cells[0] = changed;
            Assert.That(index.TryGetValue(changed.coord, out TerrainCell actual), Is.True);
            Assert.That(actual.terrain, Is.EqualTo(TerrainKind.Water));
            Assert.That(actual.road, Is.EqualTo(RoadKind.Stone));
            Assert.That(index.ContainsKey(new Vector2Int(-1, -1)), Is.False);
        }
    }
}
