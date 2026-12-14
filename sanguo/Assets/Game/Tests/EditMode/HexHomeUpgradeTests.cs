using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexHomeUpgradeTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void ExpansionAndWidthHaveIndependentLimits(bool widenFirst)
        {
            var data = JsonUtility.FromJson<PlayerCityLayout>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Game/Content/Shared/PlayerCity/Initial.json").text);
            var rules = new HexHomeLayout(data, null, new[] { new HexCoord(9, 0) });
            var start = rules.ConvertLegacy(data, out _, out _);
            var first = new HomeUpgrade(rules, start, widenFirst);
            var second = new HomeUpgrade(rules, first.Layout, !widenFirst);
            var expansion = widenFirst ? second : first;
            var width = widenFirst ? first : second;
            Assert.AreEqual(8, start.innerRadius);
            Assert.AreEqual(2, start.wallRings);
            Assert.AreEqual(114, expansion.Added.Length);
            Assert.AreEqual(1, expansion.Reserved.Length);
            Assert.AreEqual(0, width.Added.Length);
            Assert.AreEqual(331, new HexCoord().Disk(second.Layout.innerRadius).Count());
            Assert.AreEqual(113, rules.FreeCount(second.Layout) - rules.FreeCount(start));
            if (widenFirst)
            {
                Assert.AreEqual(66, second.RetainedWall.Length);
                Assert.IsTrue(second.RetainedWall.All(c => c.Radius == 11));
            }
            var final = new HomeUpgrade(rules, second.Layout, false);
            Assert.AreEqual(12, final.Layout.innerRadius);
            Assert.AreEqual(3, final.Layout.wallRings);
            Assert.Throws<ArgumentException>(() => new HomeUpgrade(rules, final.Layout, false));
            Assert.Throws<ArgumentException>(() => new HomeUpgrade(rules, final.Layout, true));
            CollectionAssert.AreEqual(start.buildings.Select(b => b.Center), final.Layout.buildings.Select(b => b.Center));
        }
    }
}
