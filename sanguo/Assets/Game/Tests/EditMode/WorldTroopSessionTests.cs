using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class WorldTroopSessionTests
    {
        private static LocalBattleArena Arena(int x = 327, int z = 477)
        {
            var sites = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Shared/PlayerCity/Sites.bytes");
            return LocalBattleArena.AroundCity(new Vector3(x, 0, z), sites.bytes);
        }

        [Test]
        public void IdleDoesNotTimeoutAndInvalidOrdersKeepMoving()
        {
            var arena = Arena();
            for (int v = 25; v <= 27; v++)
            for (int u = 30; u <= 32; u++)
                arena.blocked[v * LocalBattleArena.Size + u] = true;
            using var session = LocalBattleSession.Deploy(arena);
            var a = session.units[0];
            var start = a.position;
            for (int i = 0; i < 3610; i++) session.Step();
            Assert.AreEqual(start, a.position);
            Assert.AreEqual(LocalBattleSession.Outcome.Running, session.Result);
            Assert.Zero(session.Attacking);
            Assert.Zero(session.nav.TotalPathQueryCount);
            Assert.IsFalse(session.Order(2, new Vector3(27, 16)));
            var first = new Vector3(26, 16);
            Assert.IsTrue(session.Order(0, first));
            session.Step();
            Assert.IsFalse(session.Order(0, new Vector3(31, 26)));
            Assert.IsFalse(session.Order(0, session.units[1].position));
            Assert.AreEqual(first, a.destination);
            Assert.IsFalse(a.motor.Arrived);
            var replacement = new Vector3(29, 16);
            Assert.IsTrue(session.Order(0, replacement));
            for (int i = 0; i < 100; i++) session.Step();
            Assert.AreEqual(replacement, a.position);
        }

        [Test]
        public void GroundOrderStopsAtContactAndRetreatBreaksContact()
        {
            using var session = LocalBattleSession.Deploy(Arena());
            var a = session.units[0];
            var start = a.position;
            var enemy = session.units[2];
            Vector3 beyond = enemy.position + (enemy.position - start).normalized * 4;
            Assert.IsTrue(session.Order(0, beyond));
            for (int i = 0; i < 150 && !a.motor.Arrived; i++) session.Step();
            Assert.AreEqual(2, a.action);
            Assert.AreEqual(2, enemy.action);
            Assert.Less(a.count, 36);
            Assert.Less(enemy.count, 18);
            Assert.Greater(Vector3.Distance(a.position, enemy.position), 1);
            Assert.IsTrue(session.Order(0, start));
            for (int i = 0; i < 150; i++) session.Step();
            Assert.AreEqual(start, a.position);
            Assert.Zero(session.Attacking);
            Assert.AreEqual(0, enemy.action);
        }

        [Test]
        public void RelocationKeepsLossesAndLeavesEliminatedUnitsUnregistered()
        {
            var arena = Arena(319);
            using var session = LocalBattleSession.Deploy(arena, new[] { 28, 36, 0, 18, 18, 18, 18 });
            Assert.AreEqual(6, session.traffic.RegisteredBodyCount);
            Assert.AreEqual(28, session.units[0].count);
            Assert.IsTrue(session.nav.IsWalkable(new Vector3(32, 32), "ground"));
            Assert.AreEqual(319, arena.World(32, 32).x);
            Assert.AreEqual(477, arena.World(32, 32).z);
        }
    }
}
