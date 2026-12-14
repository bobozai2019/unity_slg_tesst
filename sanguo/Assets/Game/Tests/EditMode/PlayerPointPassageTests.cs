using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class PlayerPointPassageTests
    {
        private static byte[] Flat()
        {
            var heights = new byte[528 * 960];
            Array.Fill(heights, (byte)23);
            return heights;
        }

        [Test]
        public void MarkerAndLocalUpgradeDoNotChangePathThroughCenter()
        {
            var sites = Flat();
            var anchor = new Vector3(327, 0, 477);
            var old = LocalBattleArena.FromTerrain(295, 445, sites);
            var marked = LocalBattleArena.AroundCity(anchor, sites);
            CollectionAssert.AreEqual(old.blocked, marked.blocked);
            Assert.AreEqual(old.hash, marked.hash);
            var target = new Vector3(38, 43);
            Vector3[] Route(LocalBattleSession session)
            {
                var preview = session.units[0].motor.PreviewMove(target, "ground");
                Assert.IsTrue(preview.accepted, preview.reason);
                return preview.route.waypoints.Select(w => w.uvh).ToArray();
            }
            int[] strengths = { 36, 36, 0, 0, 0, 0, 18 };
            Vector3[] path;
            int revision;
            using (var empty = LocalBattleSession.Deploy(old, strengths))
            {
                revision = empty.nav.NavRevision;
                path = Route(empty);
            }
            using var active = LocalBattleSession.Deploy(marked, strengths);
            var layout = new CityLayoutV2 { level = 1, innerRadius = 8, wallRings = 2 };
            Assert.IsTrue(active.nav.IsWalkable(new Vector3(32, 32), "ground"));
            CollectionAssert.AreEqual(path, Route(active));
            layout.level++;
            layout.innerRadius = 10;
            layout.wallRings++;
            Assert.AreEqual(revision, active.nav.NavRevision);
            CollectionAssert.AreEqual(path, Route(active));
            Assert.IsTrue(active.Order(0, target));
            float closest = float.PositiveInfinity;
            for (int i = 0; i < 320; i++)
            {
                active.Step();
                closest = Mathf.Min(closest, Vector3.Distance(active.units[0].position, new Vector3(32, 32)));
            }
            Assert.Less(closest, .2f);
            Assert.AreEqual(target, active.units[0].position);
            Assert.AreEqual(revision, active.nav.NavRevision);
        }

        [TestCase(0)]
        [TestCase(33)]
        public void WaterAndCliffsStillRejectOrders(byte height)
        {
            var sites = Flat();
            sites[478 * 528 + 262] = height;
            var arena = LocalBattleArena.AroundCity(new Vector3(327, 0, 477), sites);
            using var session = LocalBattleSession.Deploy(arena);
            var point = new Vector3(32, 32);
            Assert.IsFalse(session.nav.IsWalkable(point, "ground"));
            Assert.IsFalse(session.Order(0, point));
            Assert.IsFalse(session.Order(0, session.units[1].position));
        }
    }
}
