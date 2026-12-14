#if UNITY_EDITOR
using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Presentation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class GMConfigTests
    {
        private static string Json => AssetDatabase.LoadAssetAtPath<TextAsset>(GMManager.ConfigPath).text;

        [Test]
        public void TableCoversControlsAndOriginalTiers()
        {
            var items = GMConfig.Parse(Json);
            foreach (var i in items) Assert.IsNull(i.error, i.key);
            Assert.AreEqual(items.Count, items.Select(i => i.key).Distinct().Count());
            CollectionAssert.IsSubsetOf(new[] { "Toggle", "Button", "Number", "Slider", "Dropdown",
                "Input", "Vector2", "Label" }, items.Select(i => i.type).ToArray());
            var count = items.Single(i => i.key == "battle.squadCount");
            CollectionAssert.AreEqual(new[] { 1, 5, 10, 15, 25, 40, 50 },
                count.options.Select(o => (int)GMRegistry.ConvertInput(count, o.value)));
            Assert.Throws<FormatException>(() => GMRegistry.ConvertInput(count, "9"));
            Assert.AreEqual(new Vector2(660,480), GMRegistry.ConvertInput(items.Single(i => i.key == "map.locate"), "660,480"));
        }

        [Test]
        public void DuplicateAndMalformedRowsDoNotBreakOtherModules()
        {
            var t = JsonUtility.FromJson<GMConfig>(Json);
            var rows = t.modules[0].items;
            rows[0].id = rows[1].id;
            rows[2].type = "Typo";
            var parsed = GMConfig.Parse(JsonUtility.ToJson(t));
            Assert.AreEqual(2, parsed.Count(i => i.error != null));
            Assert.IsNull(parsed.Single(i => i.key == "battle.pause").error);
            Assert.Throws<FormatException>(() => GMConfig.Parse("{}"));
        }

        [Test]
        public void RefillRestoresSlotsAndHealthWithoutAddingAgents()
        {
            var terrain = new byte[528 * 960];
            Array.Fill(terrain, (byte)20);
            using var session = Simulation.LocalBattleSession.Deploy(
                Data.LocalBattleArena.FromTerrain(295,445,terrain), new[] { 14, 0, 18, 18, 18, 18, 18 });
            int agents = session.traffic.RegisteredBodyCount;
            Assert.IsTrue(session.RefillPlayer(0));
            var u = session.units[0];
            Assert.AreEqual(36, u.count);
            Assert.AreEqual(3600, u.motor.State.hp);
            Assert.IsTrue(u.deaths.All(t => t == 0));
            Assert.IsTrue(u.motor.State.members.All(m => m.localState != Data.SquadStatus.Dead));
            Assert.IsFalse(session.RefillPlayer(0));
            Assert.IsFalse(session.RefillPlayer(1));
            Assert.IsFalse(session.RefillPlayer(2));
            Assert.AreEqual(agents, session.traffic.RegisteredBodyCount);
        }

        [Test]
        public void IntegerBoundsDoNotRoundThroughSinglePrecision()
        {
            var row = new GMItem { type = "Number", valueType = "Int", min = "-16777216", max = "16777216" };
            Assert.AreEqual(16777216, GMRegistry.ConvertInput(row, "16777216"));
            Assert.Throws<FormatException>(() => GMRegistry.ConvertInput(row, "16777217"));
            Assert.Throws<FormatException>(() => GMRegistry.ConvertInput(row, "-16777217"));
        }

        [Test]
        public void DecimalStepAcceptsValidValuesAcrossZeroAndRejectsNearMisses()
        {
            var row = new GMItem { type = "Slider", valueType = "Float", min = "-100", max = "10", step = "0.1" };
            Assert.AreEqual(.1f, GMRegistry.ConvertInput(row, "0.1"));
            Assert.Throws<FormatException>(() => GMRegistry.ConvertInput(row, "0.101"));
        }

        [TestCase("map.zoom","999.0005")]
        [TestCase("map.locate","NaN,1")]
        [TestCase("map.locate","0,1,2")]
        [TestCase("city.upgrade","4")]
        [TestCase("city.upgrade","1.5")]
        [TestCase("battle.pause","yes")]
        [TestCase("map.zoom","Infinity")]
        [TestCase("map.zoom","17.5")]
        public void RejectInvalidInputs(string key, string raw)
        {
            var row = GMConfig.Parse(Json).Single(i => i.key == key);
            Assert.Throws<FormatException>(() => GMRegistry.ConvertInput(row, raw));
        }
    }
}
#endif
