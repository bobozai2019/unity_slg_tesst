using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexHomeLayoutTests
    {
        private PlayerCityLayout initial;
        private HexHomeLayout rules;
        private CityLayoutV2 layout;

        [SetUp]
        public void Load()
        {
            initial = JsonUtility.FromJson<PlayerCityLayout>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Game/Content/Shared/PlayerCity/Initial.json").text);
            rules = new HexHomeLayout(initial);
            layout = rules.ConvertLegacy(initial, out _, out _);
        }

        [Test]
        public void TenOptionalBuildingsCanCoexistAndCannotReplaceStarterIds()
        {
            int free = rules.FreeCount(layout);
            Assert.IsNull(rules.NewBuilding(layout, 29, default));
            Assert.IsNull(rules.NewBuilding(layout, 40, default));
            for (int type = 30; type <= 39; type++)
            {
                var b = rules.NewBuilding(layout, type, default);
                Assert.NotNull(b, $"type {type}");
                Assert.AreEqual(type <= 35 ? 7 : 1, HexHomeLayout.Cells(b).Count());
                Assert.AreEqual(CityError.None, rules.Check(layout, b, 0, out _));
                layout.buildings = layout.buildings.Append(b).ToArray();
                Assert.IsNull(rules.NewBuilding(layout, type, default));
                Assert.IsTrue(rules.Valid(layout));
            }
            Assert.AreEqual(free - 46, rules.FreeCount(layout));
            Assert.IsTrue(rules.Valid(new HomeUpgrade(rules, layout, false).Layout));
            var last = layout.buildings.Last();
            last.type = 30;
            last.templateId = "building-30";
            Assert.IsFalse(rules.Valid(layout));
            layout.buildings = layout.buildings.Skip(1).Take(34).ToArray();
            Assert.IsFalse(rules.Valid(layout));
        }

        [Test]
        public void StableMigrationAndCatalogInventory()
        {
            Array.Reverse(initial.buildings);
            var second = rules.ConvertLegacy(initial, out var adjusted, out _);
            Assert.AreEqual(JsonUtility.ToJson(layout), JsonUtility.ToJson(second));
            Assert.IsTrue(rules.Valid(layout));
            Assert.AreEqual(26, layout.buildings.Length);
            Assert.IsEmpty(adjusted);
            Assert.AreEqual(default(HexCoord), layout.buildings.Single(b => b.type == 1).localHex.cell);
            CollectionAssert.AreEqual(new[] { 1, 7 }, layout.buildings.Where(b => b.decoration).Select(b => b.id));
            Assert.AreEqual(217 - layout.buildings.Sum(b => HexHomeLayout.Cells(b).Count()), rules.FreeCount(layout));
            Debug.Log("Adjusted " + string.Join(",", adjusted));
            foreach (var b in second.buildings)
            {
                var old = initial.buildings.Single(v => v.id == b.id);
                Debug.Log($"id={b.id} type={b.type} size={old.size} center={old.Center} hex={b.localHex.cell} turn={b.rotation} cells={HexHomeLayout.Cells(b).Count()}");
            }
        }

        [Test]
        public void LegacyOverlapIsRepairedButImpossibleCandidateIdentifiesBuilding()
        {
            var hall = initial.buildings[4];
            int centerOffset = (hall.size - initial.buildings[7].size) / 2;
            initial.buildings[7].x = hall.x + centerOffset;
            initial.buildings[7].z = hall.z + centerOffset;
            var fixedLayout = rules.ConvertLegacy(initial, out var adjusted, out _);
            Assert.Contains(8, adjusted);
            Assert.IsTrue(rules.Valid(fixedLayout));
            var full = new HexHomeLayout(initial, null, new HexCoord().Disk(8));
            Assert.IsNull(full.ConvertLegacy(initial, out _, out int failed));
            Assert.AreEqual(2, failed);
            initial.buildings[1].type = 999;
            Assert.IsNull(rules.ConvertLegacy(initial, out _, out failed));
            Assert.AreEqual(2, failed);
            Assert.Throws<ArgumentException>(() => new HexHomeLayout(initial));
        }

        [Test]
        public void RotationChecksEveryOffsetAndIgnoresOnlySelf()
        {
            var item = layout.buildings[3].Copy();
            Assert.AreEqual(CityError.None, rules.Check(layout, item, 0, out _));
            Assert.AreEqual(CityError.Stale, rules.Check(layout, item, 1, out _));
            item.localHex = new LocalHex(new HexCoord(8, 0));
            Assert.AreEqual(CityError.OutOfBounds, rules.Check(layout, item, 0, out _));
            item.localHex = layout.buildings[4].localHex;
            Assert.AreEqual(CityError.Occupied, rules.Check(layout, item, 0, out _));
            item = layout.buildings[3].Copy();
            item.rotation = 2;
            var cell = HexHomeLayout.Cells(item).Last();
            var reserved = new HexHomeLayout(initial, new[] { cell }, new[] { cell });
            Assert.IsTrue(reserved.Reserved(cell));
            var alone = new CityLayoutV2 { innerRadius = 8, buildings = new[] { item } };
            Assert.AreEqual(CityError.Forbidden, reserved.Check(alone, item, 0, out var failed));
            Assert.AreEqual(cell, failed);
            item.templateId = null;
            Assert.AreEqual(CityError.MissingTemplate, rules.Check(layout, item, 0, out _));
        }

        [Test]
        public void LegacyRadiusSixRejectedAdjacentWaterOrSlopeButPointAcceptsIt()
        {
            var heights = new byte[528 * 960];
            Array.Fill(heights, (byte)23);
            var index = new TerrainSiteQuery(heights);
            int center = 240 * 528 + 99;
            var point = Vector2.one;
            foreach (byte value in new byte[] { 0, 33 })
            {
                heights[center + 6] = value;
                var legacy = Enumerable.Range(-6, 13).SelectMany(x =>
                    Enumerable.Range(-6 + Math.Abs(x), 13 - 2 * Math.Abs(x)).Select(z => heights[center + x + 528 * z]));
                Assert.IsFalse(legacy.Min() > 0 && legacy.Max() - legacy.Min() <= 9);
                Assert.IsTrue(index.Check(point, 0).Allowed);
            }
            heights[center] = 0;
            Assert.AreEqual(CityError.Unstandable, index.Check(point, 0).Reason);
            Assert.AreEqual(CityError.OutOfBounds, index.Check(new Vector2(858, 1440), 0).Reason);
        }
    }
}
