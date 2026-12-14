using System;
using System.IO;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexBaselineTests
    {
        [Serializable]
        private sealed class Control
        {
            public int[] startA, startB, open, solid, redirect;
            public float[] candidateXZ;
        }

        [Test]
        public void TwoSquadsOnFlatGroundRejectSolidWithoutLosingAcceptedRoute()
        {
            var data = JsonUtility.FromJson<Control>(File.ReadAllText(
                Path.Combine(Application.dataPath, "Game/Tests/Fixtures/HexCity/Control.json")));
            var arena = new LocalBattleArena { hash = "hex-control-v1" };
            for (int y = data.solid[1] - 1; y <= data.solid[1] + 1; y++)
            for (int x = data.solid[0] - 1; x <= data.solid[0] + 1; x++)
                arena.blocked[y * LocalBattleArena.Size + x] = true;

            Vector3 Point(int[] pair) => new Vector3(pair[0], pair[1]);
            // A distant guard keeps the legacy battle running without contact on this route.
            using var session = LocalBattleSession.Deploy(arena, new[] { 36, 36, 0, 0, 0, 0, 18 });
            var first = session.units[0];
            Assert.AreEqual(Point(data.startA), first.position);
            Assert.AreEqual(Point(data.startB), session.units[1].position);
            Assert.IsTrue(session.Order(0, Point(data.open)));
            session.Step();
            Assert.AreEqual(LocalBattleSession.Outcome.Running, session.Result);
            Assert.IsFalse(session.nav.IsWalkable(Point(data.solid), "ground"));
            Assert.IsFalse(session.Order(0, Point(data.solid)));
            Assert.AreEqual(Point(data.open), first.destination);
            Assert.IsTrue(session.Order(0, Point(data.redirect)));
            for (int i = 0; i < 100; i++) session.Step();
            Assert.Zero(session.Attacking);
            Assert.AreEqual(Point(data.redirect), first.position);
            Assert.AreEqual(Point(data.startB), session.units[1].position);
        }
    }
}
