using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Editor;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HillSummitTests
    {
        private static LocalBattleArena LoadArena()
        {
            const string content = "Assets/Game/Content/";
            var sites = AssetDatabase.LoadAssetAtPath<TextAsset>(content+"Shared/PlayerCity/Sites.bytes").bytes;
            var plan = AssetDatabase.LoadAssetAtPath<TextAsset>(content+"Definitions/SystemCity/Frontier.json").text;
            var arena = LocalBattleArena.FromTerrain(FourBiomesGrid.OffsetX, FourBiomesGrid.OffsetZ, sites);
            arena.navigation = AssetDatabase.LoadAssetAtPath<PrebakedNavigationCatalog>(BiomeRegionBuilder.Catalog);
            arena.systemCities = System.Array.ConvertAll(SystemCityRoster.Read(plan), p => new SystemCityGeometry(p));
            arena.terrace = new TerraceGeometry(new TerracePlan());
            arena.grid = new FourBiomesGrid(sites,arena.systemCities,arena.terrace,arena.navigation.hillRoads);
            return arena;
        }

        [Test]
        public void FromValleyToSummitAndBack()
        {
            CheckRoutes(false);
        }

        [Test]
        public void GradedRoadPaintNarrowsAtBothEndsWithoutChangingTheGrade()
        {
            if (!SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("Requires GPU readback for the non-readable road texture.");
            const int width = 528;
            const int start = 100 * width + 100;
            const int length = 10;
            var sites = new byte[width * 960];
            System.Array.Fill(sites, (byte)30);
            for (int dz = 0; dz <= 1; dz++)
            for (int dx = 0; dx <= 1; dx++)
                sites[start + length + dz * width + dx] = 50;
            var arena = LoadArena();
            var road = new HillRoad { start = start, end = start + length };
            var grid = new FourBiomesGrid(sites, arena.systemCities, arena.terrace, new[] { road });
            var map = grid.CreateRoadMap();
            try
            {
                var request = UnityEngine.Rendering.AsyncGPUReadback.Request(map, 0);
                request.WaitForCompletion();
                Assert.IsFalse(request.hasError);
                var pixels = request.GetData<Color32>();
                var middle = pixels[start + length / 2];
                Assert.Greater(middle.a, 128, "Keep the compacted centre visible.");
                foreach (int inset in new[] { 1, length })
                {
                    var axis = pixels[start + inset];
                    var shoulder = pixels[start + inset - width];
                    Assert.Less(axis.a, middle.a);
                    Assert.Less(shoulder.a, axis.a, "Ends must narrow across the road as well as fade along it.");
                    Assert.AreEqual(255, axis.r);
                    Assert.AreEqual(28, shoulder.r);
                    Assert.AreEqual(inset == 1 ? 31 : 49, axis.g);
                    Assert.AreEqual(255, shoulder.b);
                }
            }
            finally
            {
                Object.DestroyImmediate(map);
            }
        }

        [Test, Explicit("Check the fixed valley and upper landing on each of the 855 authored hills")]
        public void AllMappedSummitsHaveReturnRoutes()
        {
            CheckRoutes(true);
        }

        private static void CheckRoutes(bool full)
        {
            var arena = LoadArena();
            using var field = LocalBattleSession.Deploy(arena);
            var nav = field.nav;
            var failures = new System.Collections.Generic.List<string>();
            void Check(int x, int z, int tx, int tz)
            {
                var a = new Vector2(x,z)-arena.grid.Origin;
                var b = new Vector2(tx,tz)-arena.grid.Origin;
                var up = nav.FindPath(a,"ground",b,"ground","infantry",nav.NavRevision);
                var down = nav.FindPath(b,"ground",a,"ground","infantry",nav.NavRevision);
                if (up.status!=PathStatus.Success) failures.Add($"up ({x},{z}) -> ({tx},{tz}) {up.reason}");
                if (down.status!=PathStatus.Success) failures.Add($"down ({tx},{tz}) -> ({x},{z}) {down.reason}");
            }
            if (full)
            {
                // Fixed probe pairs in world coordinates, independent of the current
                // grade selection. Never replace an unreachable goal with a closer one.
                var rows = System.IO.File.ReadAllLines("Assets/Game/Tests/Fixtures/HexCity/HillSummits.csv");
                Assert.AreEqual(855,rows.Length);
                foreach (var row in rows)
                {
                    var p = System.Array.ConvertAll(row.Split(','), int.Parse);
                    Check(p[0],p[1],p[2],p[3]);
                }
                Assert.IsEmpty(failures,string.Join("\n",failures));
                return;
            }
            Check(544,506,542,528);
            Check(560,406,550,396);
            Check(290,378,302,384);
            Check(354,444,362,444);
            Check(370,530,358,530);
            Check(196,368,180,368);
            Check(402,384,412,386);
            Check(608,1008,626,1016);
            Check(702,-470,684,-444);
            Check(356,356,364,348);
            Check(384,424,374,426);
            Check(218,424,222,432);
            Check(-160,-454,-162,-442);
            Check(756,-444,768,-432);
            Check(380,448,372,440);
            Check(390,524,396,530);
            Check(368,538,356,528);
            Check(226,520,240,534);
            Check(822,372,828,380);
            Check(686,1314,678,1306);
            Check(354,898,362,912);
            Assert.IsEmpty(failures,string.Join("\n",failures));
        }
    }
}
