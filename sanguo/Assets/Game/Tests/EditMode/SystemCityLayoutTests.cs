using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class SystemCityLayoutTests
    {
        private static byte[] Heights => File.ReadAllBytes(Path.Combine(Application.dataPath,
            "Game/Content/Shared/PlayerCity/Sites.bytes"));

        [Test]
        public void PublishOnlyCompleteSnapshotAndKeepOwnershipAcrossChunks()
        {
            var heights = Heights;
            var arena = LocalBattleArena.FromTerrain(295,445,heights);
            bool Land(Vector2 p)
            {
                int x = Mathf.FloorToInt(p.x) - arena.OriginX;
                int z = Mathf.FloorToInt(p.y) - arena.OriginZ;
                return (uint)x < 64 && (uint)z < 64 && !arena.blocked[64 * z + x];
            }
            var index = new SystemCityIndex(new TerrainSiteQuery(heights), Land);
            Vector2 home = new(327,477), court = new(343,497);
            Assert.AreEqual(CityError.NotReady, index.Check(home,0).Reason);
            var plan = new SystemCityPlan();
            var denied = new[] { GridSpec.World.Resolve(new Vector2(319,477)) };
            Assert.IsTrue(index.Publish(new[]{plan}, denied, out string error), error);
            Assert.AreEqual(331, index.Count);
            Assert.AreEqual(CityError.Stale, index.Check(home,0).Reason);
            Assert.IsTrue(index.Check(home,1).Allowed);
            Assert.AreEqual(CityError.Forbidden, index.Check(new Vector2(319,477),1).Reason);
            Assert.AreEqual("frontier", index.Check(court,1).ConflictCityId);
            var neighbor = new SystemCityPlan { cityId = "second" };
            foreach (var invalid in new[] { plan, neighbor, new SystemCityPlan { gateWidth = float.NaN } })
            {
                Assert.IsFalse(index.Publish(new[]{plan,invalid}, denied, out error));
                StringAssert.Contains("at", error);
                Assert.AreEqual(1, index.Revision);
                Assert.AreEqual("frontier", index.Check(court,1).ConflictCityId);
            }
            plan.center = new HexCoord(0,0);
            Assert.AreEqual("frontier", index.Check(court,1).ConflictCityId);
            Assert.IsFalse(index.Publish(new[]{plan},denied,out error));
            Assert.IsTrue(index.Publish(Array.Empty<SystemCityPlan>(),denied,out error));
            Assert.IsTrue(index.Check(court,2).Allowed);
        }

        [Test]
        public void GeometryChangesInvalidateCoveredChunksAndNeighbors()
        {
            var map = ScriptableObject.CreateInstance<MapAuthoring>();
            map.mapId = "city-sample";
            map.chunkSizeUV = 16;
            var cache = new MapCompilationCache();
            var plan = new SystemCityPlan();
            try
            {
                for (int y = 28; y <= 33; y++)
                    for (int x = 17; x <= 24; x++)
                        MapEditing.AddChunk(map,new Vector2Int(x,y));
                string previous = ContractValidation.SourceHash(map);
                foreach (var mutate in new Action[] { () => {}, () => plan.gateWidth += .2f,
                    () => plan.gateSide++, () => plan.hallRotation++, () => plan.stairShift += .15f })
                {
                    mutate();
                    map.systemCities = new[] { new SystemCityGeometry(plan) };
                    string next = ContractValidation.SourceHash(map);
                    Assert.AreNotEqual(previous,next);
                    previous = next;
                    void Compile()
                    {
                        var snapshot = MapCompiler.Build(map,cache);
                        try { Assert.IsEmpty(snapshot.validationIssues, snapshot.validationIssues.FirstOrDefault()?.reason); }
                        finally { UnityEngine.Object.DestroyImmediate(snapshot); }
                    }
                    Compile();
                    Assert.Greater(cache.LastReport.changedChunks.Count,1);
                    if (cache.LastReport.reusedChunks.Count != 0)
                        Assert.Greater(cache.LastReport.rebuiltChunks.Count,cache.LastReport.changedChunks.Count);
                    Compile();
                    Assert.IsEmpty(cache.LastReport.rebuiltChunks);
                    plan.initial = plan.initial == PassageState.Open ? PassageState.Closed : PassageState.Open;
                    map.systemCities = new[] { new SystemCityGeometry(plan) };
                    Assert.AreEqual(previous,ContractValidation.SourceHash(map));
                    Compile();
                    Assert.IsEmpty(cache.LastReport.changedChunks);
                }
                map.systemCities = null;
                Assert.AreNotEqual(previous,ContractValidation.SourceHash(map));
            }
            finally { UnityEngine.Object.DestroyImmediate(map); }
        }
    }

    public sealed class SystemCityGeometryTests
    {
        [Test]
        public void ExportViewsAndCheckMesh()
        {
            string path = Path.Combine(Application.dataPath, "Game/Content/Definitions/SystemCity/Frontier.json");
            var plan = JsonUtility.FromJson<SystemCityPlan>(File.ReadAllText(path));
            var city = new SystemCityGeometry(plan);
            var mesh = SystemCityMesh.Build(city);
            try
            {
                Assert.AreEqual(12,city.OpenEdges.Count);
                Assert.Greater(mesh.vertexCount,120);
                Assert.AreEqual(5,mesh.bounds.size.y,.001f);
                Assert.AreEqual(1387,city.Definition.footprint.Count);
                Assert.AreEqual(2, city.HorizontalScale);
                Assert.AreEqual(4.8f, city.Definition.gates.Single().clearWidth, .001f);
                var baseline = new SystemCityGeometry(new SystemCityPlan());
                foreach (var part in city.Parts)
                {
                    var original = baseline.Parts.Single(old => old.Id == part.Id);
                    for (int i = 0; i < part.Polygon.Length; i++)
                    {
                        Assert.Less(Vector2.Distance(part.Polygon[i] - city.Center,
                            (original.Polygon[i] - baseline.Center) * 2), .001f, part.Id);
                        Assert.AreEqual(original.Height(original.Polygon[i]), part.Height(part.Polygon[i]), .001f);
                    }
                }
                string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../artifacts/tests/",
                    DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + "-hex-city-geometry"));
                Sanguo.Editor.SystemCityDiagnostics.Write(city,folder);
                Debug.Log($"views={folder} center={city.Center} parts={city.Parts.Count} vertices={mesh.vertexCount}");
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(5)]
        public void DeterministicWallAndTwoStairs(int side)
        {
            var plan = new SystemCityPlan { gateSide = side };
            var city = new SystemCityGeometry(plan);
            Assert.AreEqual(city.Signature,new SystemCityGeometry(plan).Signature);
            Assert.AreEqual(6,city.Corners.Count);
            Assert.AreEqual(7,city.Definition.wallContours.Length);
            Assert.AreEqual(2,city.Definition.stairs.Length);
            foreach (var stair in city.Definition.stairs)
            {
                Assert.AreEqual(0,stair.height(stair.polygon[0]),.001f);
                Assert.AreEqual(4,stair.height(stair.polygon[3]),.001f);
            }
            var gate = city.Definition.regions.Single(x => x.kind == RegionKind.Passage);
            Assert.AreEqual("frontier:south:passage",gate.regionId);
            Assert.AreEqual(2.4f,Vector2.Distance(gate.polygon[0],gate.polygon[1]),.001f);
            Assert.AreEqual(city.Parts.Count,city.Parts.Select(p=>p.Id).Distinct().Count());
            Assert.IsFalse(city.Parts.Any(x => x.Id.EndsWith(":top")));
        }

        [Test]
        public void RegionalContoursReserveOnlyIntersectingCellsAndRejectInvalidRings()
        {
            string path = Path.Combine(Application.dataPath, "Game/Content/Definitions/SystemCity/Frontier.json");
            var plans = SystemCityRoster.Read(File.ReadAllText(path));
            var cities = Array.ConvertAll(plans, p => new SystemCityGeometry(p));
            CollectionAssert.AreEqual(new[] { 6, 4, 8, 4 }, cities.Select(c => c.Corners.Count));
            CollectionAssert.AreEqual(new[] { 1387, 1455, 1357, 1325 }, cities.Select(c => c.Definition.footprint.Count));
            bool Occupied(int index, float x, float z)
            {
                var offset = GridSpec.World.Resolve(new Vector2(x, z));
                return cities[index].Definition.footprint.At(default).Contains(offset);
            }
            Assert.IsTrue(Occupied(1, 16, 16), "The square has square corners");
            Assert.IsFalse(Occupied(2, 16, 16), "The octagon cuts its corners");
            Assert.IsTrue(Occupied(2, 16, 0));
            Assert.IsTrue(Occupied(3, 19, -13), "Wide southern wall");
            Assert.IsFalse(Occupied(3, 19, 13), "Narrow northern wall");
            var alternate = SystemCityRoster.Read(File.ReadAllText(path))[1];
            alternate.DisplayName = "Renamed";
            Assert.AreEqual(cities[1].BakeKey, new SystemCityGeometry(alternate).BakeKey);
            alternate.Outline[2].x -= .25f;
            Assert.AreNotEqual(cities[1].BakeKey, new SystemCityGeometry(alternate).BakeKey);
            alternate = SystemCityRoster.Read(File.ReadAllText(path))[1];
            alternate.stairShift += .25f;
            Assert.AreNotEqual(cities[1].BakeKey, new SystemCityGeometry(alternate).BakeKey);
            foreach (var city in cities.Skip(1))
            {
                Assert.AreEqual(2, city.Definition.stairs.Length);
                foreach (var stair in city.Definition.stairs)
                {
                    Assert.AreEqual(0, stair.height(stair.polygon[0]), .001f);
                    Assert.AreEqual(4, stair.height(stair.polygon[3]), .001f);
                }
            }
            var invalid = plans[2];
            invalid.Outline[2] = Vector2.zero;
            Assert.Throws<ArgumentException>(() => new SystemCityGeometry(invalid));
            Array.Reverse(plans[3].Outline);
            Assert.Throws<ArgumentException>(() => new SystemCityGeometry(plans[3]));
        }

        [Test]
        public void RejectPinchedOrDegenerateConfiguration()
        {
            foreach (var plan in new[] { new SystemCityPlan { gateName = "pier-left" },
                new SystemCityPlan { gateWidth = .9f }, new SystemCityPlan { gateFraction = .95f },
                new SystemCityPlan { stairLength = 8 }, new SystemCityPlan { stairShift = float.PositiveInfinity } })
                Assert.Throws<ArgumentException>(() => new SystemCityGeometry(plan));
        }
    }
}
