using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;
using UnityEditor;

namespace Sanguo.Tests
{
    public sealed class LocalBattleTests
    {
        [Test]
        public void MinimumStressKeepsTwoFightersPastTimeout()
        {
            var config = LocalBattleConfig.Minimum();
            config.continuous = true;
            using var session = new LocalBattleSession(config, Arena());
            for (int i = 0; i < 3700; i++) session.Step();
            Assert.AreEqual(2, session.Attacking);
            Assert.AreEqual(1, session.RenderLayout.Count);
            Assert.AreEqual(2, session.units[0].count + session.units[1].count);
        }

        [Test]
        public void CustomStrengthAppliesDamageOnConfiguredTick()
        {
            var config = LocalBattleConfig.Minimum();
            config.redArcherPercent = config.blueArcherPercent = 0;
            config.members = 7;
            config.holdStrength = false;
            config.damage = 3;
            config.attackTicks = 60;
            config.spacing = .5f;
            using var session = new LocalBattleSession(config, Arena());
            for (int i = 0; i < 59; i++) session.Step();
            Assert.AreEqual(7, session.units[0].count);
            session.Step();
            Assert.AreEqual(4, session.units[0].count);
            Assert.AreEqual(.5f, session.RenderLayout.Spacing);
        }

        [TestCase(100, 36, 7200)]
        [TestCase(200, 37, 14800)]
        public void HighStressPairsEngageAndResolveAllSlots(int squads, int members, int expected)
        {
            var config = LocalBattleConfig.Minimum();
            config.redSquads = config.blueSquads = squads;
            config.members = members;
            config.spacing = squads == 200 ? .35f : .45f;
            using var session = new LocalBattleSession(config, Arena());
            for (int i = 0; i < 300; i++) session.Step();
            Assert.AreEqual(2 * squads, session.Attacking);
            int alive = 0;
            foreach (var unit in session.units)
            {
                Assert.AreEqual(members, unit.motor.State.members.Count);
                alive += unit.count;
            }
            Assert.AreEqual(expected, alive);
            config.holdStrength = false;
            config.damage = members;
            for (int i = 0; i < config.attackTicks; i++) session.Step();
            Assert.AreEqual(LocalBattleSession.Outcome.Draw, session.Result);
        }

        [TestCase(0)]
        [TestCase(12)]
        public void ArchersApplyOneSquadHitOnlyAtImpact(int arrows)
        {
            var config = LocalBattleConfig.Minimum();
            config.members = 7;
            config.damage = 2;
            config.holdStrength = false;
            config.archersPerArrow = 0;
            config.arrowsPerVolley = arrows;
            config.attackTicks = 1;
            using var session = new LocalBattleSession(config, Arena());
            var red = session.units[0];
            Vector3 start = red.position;
            for (int i = 0; i < config.flightTicks; i++) session.Step();
            Assert.AreEqual(2, session.Volleys);
            Assert.AreEqual(2 * arrows, session.LastVolleyArrows);
            Assert.AreEqual(7, red.count);
            Assert.AreEqual(start, red.launchFrom);
            Assert.AreEqual(start, red.position);
            Assert.AreEqual(session.units[1].position, red.launchTo);
            session.Step();
            Assert.AreEqual(5, red.count);
            Assert.AreEqual(5, session.units[1].count);
            session.Step();
            Assert.AreEqual(4, session.Volleys);
        }

        [TestCase(0)]
        [TestCase(45)]
        [TestCase(90)]
        public void DuelDirectionKeepsSeparationAndFirstImpact(int angle)
        {
            var config = LocalBattleConfig.Minimum();
            config.duelAngle = angle;
            config.holdStrength = false;
            using var session = new LocalBattleSession(config, Arena());
            session.Step();
            var red = session.units[0];
            var blue = session.units[1];
            Vector2 delta = red.launchTo - red.launchFrom;
            Assert.AreEqual(7f, delta.magnitude, .001f);
            Assert.AreEqual(angle, Vector2.Angle(Vector2.up, delta), .01f);
            Assert.AreEqual(blue.launchFrom, red.launchTo);
            Assert.AreEqual(2, session.LastVolleyArrows);
            for (int i = 1; i < config.flightTicks; i++) session.Step();
            Assert.AreEqual(LocalBattleSession.Outcome.Running, session.Result);
            session.Step();
            Assert.AreEqual(LocalBattleSession.Outcome.Draw, session.Result);
        }

        [TestCase(1, 1, 50, 2)]
        [TestCase(50, 36, 50, 600)]
        [TestCase(100, 36, 50, 1200)]
        [TestCase(200, 37, 50, 2400)]
        [TestCase(200, 37, 100, 4800)]
        public void AutoVolleyScalesWithStrengthAndCapsPerSquad(int squads, int members, int percent, int expected)
        {
            var config = LocalBattleConfig.Minimum();
            config.redSquads = config.blueSquads = squads;
            config.redArcherPercent = config.blueArcherPercent = percent;
            config.members = members;
            using var session = new LocalBattleSession(config, Arena());
            session.Step();
            Assert.AreEqual(expected, session.LastVolleyArrows);
            foreach (var unit in session.units)
                Assert.AreEqual(unit.archer ? Mathf.Min(12, (members + 2) / 3) : 0, unit.launchArrows);
        }

        [Test]
        public void CasualtiesReduceNextVolleyWithoutChangingInFlightEffects()
        {
            var config = LocalBattleConfig.Minimum();
            config.members = 7;
            config.damage = 2;
            config.holdStrength = false;
            using var session = new LocalBattleSession(config, Arena());
            for (int i = 0; i <= config.flightTicks; i++) session.Step();
            Assert.AreEqual(5, session.units[0].count);
            Assert.AreEqual(3, session.units[0].launchArrows);
            Assert.AreEqual(6, session.LastVolleyArrows);
            while (session.Tick <= config.attackTicks) session.Step();
            Assert.AreEqual(2, session.units[0].launchArrows);
            Assert.AreEqual(4, session.LastVolleyArrows);
        }

        [Test]
        public void MixedArmiesAssignWholeSquadsBySide()
        {
            var config = LocalBattleConfig.Minimum();
            config.redSquads = config.blueSquads = 50;
            config.members = 36;
            config.blueArcherPercent = 20;
            using var session = new LocalBattleSession(config, Arena());
            session.Step();
            Assert.AreEqual(35, session.ArcherSquads);
            Assert.AreEqual(25, System.Array.FindAll(session.units, u => u.archer && u.team == 0).Length);
            Assert.AreEqual(35, session.Volleys);
        }

        [Test]
        public void ShortRangeRequiresAdvanceBeforeFiring()
        {
            var config = LocalBattleConfig.Minimum();
            config.archerRange = 3;
            config.blueArcherPercent = 0;
            using var session = new LocalBattleSession(config, Arena());
            session.Step();
            Assert.Zero(session.Volleys);
            for (int i = 0; i < 80 && session.Volleys == 0; i++) session.Step();
            Assert.AreEqual(1, session.Volleys);
            var shooter = session.units[0];
            Assert.LessOrEqual(Vector3.Distance(shooter.launchFrom, shooter.launchTo), 3f);
            Assert.IsFalse(session.units[1].archer);
        }

        private static LocalBattleArena Arena()
        {
            var json = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Definitions/LocalBattle/Arena.json");
            return JsonUtility.FromJson<LocalBattleArena>(json.text);
        }

        [TestCase(LocalBattleConfig.Route.March)]
        [TestCase(LocalBattleConfig.Route.Contact)]
        public void MeasureFixedLoad(LocalBattleConfig.Route route)
        {
            var settings = new LocalBattleConfig { load = LocalBattleConfig.Load.Full, route = route,
                redSquads = 50, blueSquads = 50, holdStrength = true };
            using var battle = new LocalBattleSession(settings, Arena());
            for (int i = 0; i < 300; i++) battle.Step();
            long queries = battle.nav.TotalPathQueryCount;
            long bytes = 0, elapsed = 0;
            int samples = 0;
            int collections = System.GC.CollectionCount(0);
            for (int block = 0; block < 60; block++)
            {
                int gc = System.GC.CollectionCount(0);
                long before = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < 20; i++) battle.Step();
                elapsed += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                long delta = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - before;
                if (gc != System.GC.CollectionCount(0) || delta < 0) continue;
                bytes += delta;
                samples++;
            }
            double ms = elapsed * 1000d / System.Diagnostics.Stopwatch.Frequency;
            Debug.Log($"FixedLoad {route} ms={ms:F3} heapDelta={bytes} samples={samples} gc={System.GC.CollectionCount(0) - collections} queries={battle.nav.TotalPathQueryCount - queries} hash={battle.StateHash()}");
            Assert.AreEqual(1500, battle.Tick);
            if (route == LocalBattleConfig.Route.March)
            {
                Assert.GreaterOrEqual(queries, 300);
                Assert.AreEqual(queries, battle.nav.TotalPathQueryCount);
                Assert.AreEqual(3227489761u, battle.StateHash());
            }
            else Assert.AreEqual(2567522649u, battle.StateHash());
            foreach (var unit in battle.units) Assert.AreEqual(36, unit.count);
        }

        [TestCase(1, 1, LocalBattleSession.Outcome.Draw)]
        [TestCase(2, 1, LocalBattleSession.Outcome.Red)]
        [TestCase(1, 2, LocalBattleSession.Outcome.Blue)]
        [TestCase(3, 3, LocalBattleSession.Outcome.Draw)]
        public void BattleEnds(int red, int blue, LocalBattleSession.Outcome result)
        {
            var config = new LocalBattleConfig { load = LocalBattleConfig.Load.Full, redSquads = red, blueSquads = blue };
            using var battle = new LocalBattleSession(config, Arena());
            Assert.AreEqual(red + blue, battle.traffic.RegisteredBodyCount);
            Vector3 dead = default;
            for (int i = 0; i < 3601 && battle.Result == LocalBattleSession.Outcome.Running; i++)
            {
                battle.Step();
                var a = battle.units[0];
                if (a.count < 36)
                {
                    if (dead == default) dead = a.motor.State.members[35].positionUVH;
                    Assert.AreEqual(dead, a.motor.State.members[35].positionUVH);
                }
                for (int j = 0; j < battle.units.Length; j++)
                for (int k = 0; k < j; k++)
                    if (battle.units[j].count > 0 && battle.units[k].count > 0)
                        Assert.GreaterOrEqual((battle.units[j].position - battle.units[k].position).sqrMagnitude, .999f);
            }
            Assert.AreEqual(result, battle.Result);
            Assert.Zero(battle.Attacking);
            foreach (var u in battle.units)
            {
                Assert.Zero(u.action);
                Assert.AreEqual(-1, u.target);
            }
            uint finalHash = battle.StateHash();
            battle.Step();
            Assert.AreEqual(finalHash, battle.StateHash());
            if (red == blue) Assert.Zero(battle.traffic.RegisteredBodyCount);
        }

        [Test]
        public void CachedMarchRejectsNewOccupantAndRetriesAfterRelease()
        {
            var config = new LocalBattleConfig { load = LocalBattleConfig.Load.Full, route = LocalBattleConfig.Route.March };
            using var session = new LocalBattleSession(config, Arena());
            var unit = session.units[0];
            for (int i = 0; i < 180; i++)
            {
                session.Step();
                if (i > 100 && unit.motor.Arrived) break;
            }
            Assert.IsTrue(unit.motor.Arrived);
            var start = unit.position;
            var obstacle = new SquadMovement(session.nav, session.traffic, "occupied", unit.destination, "ground", Vector2.up);
            long before = session.nav.TotalPathQueryCount;
            session.Step();
            Assert.Greater(session.nav.TotalPathQueryCount, before);
            Assert.AreEqual(start, unit.position);
            Assert.AreEqual(0, unit.action);
            foreach (var member in obstacle.State.members) obstacle.RemoveMember(member.memberId);
            for (int i = 0; i < 12; i++) session.Step();
            Assert.Greater((unit.position - start).sqrMagnitude, .01f);
        }

        [Test]
        public void MarchReturnsAndKeepsStrength()
        {
            var config = new LocalBattleConfig { load = LocalBattleConfig.Load.Full, route = LocalBattleConfig.Route.March };
            using var session = new LocalBattleSession(config, Arena());
            float direction = 0;
            int reversals = 0;
            for (int i = 0; i < 160; i++)
            {
                session.Step();
                float dx = session.units[0].heading.x;
                if (direction * dx < 0) reversals++;
                direction = dx;
            }
            Assert.GreaterOrEqual(reversals, 4);
            Assert.AreEqual(6, session.nav.TotalPathQueryCount, "One initial and two repeatable legs per squad");
            Assert.AreEqual(36, session.units[0].count);
            Assert.AreEqual(36, session.units[1].count);
        }

        [Test]
        public void HoldStrengthReplaysRegardlessOfDisplay()
        {
            uint Replay(LocalBattleConfig.Load mode, bool lod)
            {
                var config = new LocalBattleConfig { load = mode, redSquads = 5, blueSquads = 5, holdStrength = true, lod = lod };
                using var session = new LocalBattleSession(config, Arena());
                for (int i = 0; i < 80; i++) session.Step();
                Assert.AreEqual(10, session.Attacking);
                foreach (var unit in session.units) Assert.AreEqual(36, unit.count);
                return session.StateHash();
            }
            uint expected = Replay(LocalBattleConfig.Load.Sim, false);
            Assert.AreEqual(expected, Replay(LocalBattleConfig.Load.Full, true));
            Assert.AreEqual(expected, Replay(LocalBattleConfig.Load.Full, false));
        }

        [Test]
        public void RedirectStopAndDetourAroundBlockedCells()
        {
            var arena = Arena();
            for (int i = 20; i < 32; i++) arena.blocked[i * 64 + 30] = true;
            using var session = new LocalBattleSession(new LocalBattleConfig { load = LocalBattleConfig.Load.Full }, arena);
            var motor = session.units[0].motor;
            Assert.IsTrue(motor.Move(new Vector3(27, 36), "ground"));
            motor.Advance(.05f);
            Assert.IsTrue(motor.Stop());
            Vector3 stopped = motor.State.anchorUVH;
            motor.Advance(.05f);
            Assert.AreEqual(stopped, motor.State.anchorUVH);
            Assert.IsFalse(motor.Move(new Vector3(30.5f, 25.5f), "ground"));
            Vector3 approach = new Vector3(25, 25);
            Assert.IsTrue(motor.Move(approach, "ground"));
            for (int i = 0; i < 300 && !motor.Arrived; i++) motor.Advance(.05f);
            Assert.AreEqual(approach, motor.State.anchorUVH);
            Vector3 end = new Vector3(35, 25);
            Assert.IsFalse(session.nav.CanSweep("ground", approach, end));
            Assert.IsTrue(motor.Move(end, "ground"), motor.LastReason);
            for (int i = 0; i < 600 && !motor.Arrived; i++)
            {
                Vector3 from = motor.State.anchorUVH;
                motor.Advance(.05f);
                Assert.IsTrue(session.nav.CanSweep("ground", from, motor.State.anchorUVH));
            }
            Assert.AreEqual(end, motor.State.anchorUVH);
        }

        [Test]
        public void BlockedSpawnRejected()
        {
            var arena = Arena();
            arena.blocked[39 * 64 + 25] = true;
            Assert.Throws<System.InvalidOperationException>(() =>
                new LocalBattleSession(new LocalBattleConfig { load = LocalBattleConfig.Load.Full }, arena));
        }
    }
}
