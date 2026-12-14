using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public class FormationReplanTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator passages;
        private SquadMovement movement;
        private bool rotated;
        private Vector3 goal;
        private readonly HashSet<string> alternateCrossers = new();
        [TearDown]
        public void Cleanup()
        {
            if (map != null)
                Object.DestroyImmediate(map);
            if (source != null)
                Object.DestroyImmediate(source);
        }

        private Vector3 Rotate(Vector3 point) => rotated ? new Vector3(48 - point.y, point.x, point.z) : point;
        private void Create(bool alternate = true, bool rotate = false)
        {
            rotated = rotate;
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "formation-replan-test";
            for (int u = 0; u < 3; u++)
                for (int v = 0; v < 3; v++)
                    MapEditing.AddChunk(source, new Vector2Int(u, v));
            void Place(ModuleKind kind, Vector2 position, Vector2 size, string id)
            {
                MapEditing.PlaceModule(source, kind, Rotate(position), rotate ? new Vector2(size.y, size.x) : size, rotate ? 1 : 0).instanceId = id;
            }

            Place(ModuleKind.Wall, new Vector2(7, 24), new Vector2(14, 1.28f), "west");
            Place(ModuleKind.Gate, new Vector2(16, 24), new Vector2(4, 1.28f), "primary");
            if (alternate)
            {
                Place(ModuleKind.Wall, new Vector2(24, 24), new Vector2(12, 1.28f), "middle");
                Place(ModuleKind.Gate, new Vector2(32, 24), new Vector2(4, 1.28f), "alternate");
                Place(ModuleKind.Wall, new Vector2(41, 24), new Vector2(14, 1.28f), "east");
            }
            else
                Place(ModuleKind.Wall, new Vector2(33, 24), new Vector2(30, 1.28f), "east");
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            passages = new PassageCoordinator();
            nav.RequestGateStatus("primary", GateStatus.Open);
            if (alternate)
                nav.RequestGateStatus("alternate", GateStatus.Open);
            movement = new SquadMovement(nav, passages, "replan", Rotate(new Vector3(16, 18, 0)), "ground", rotate ? Vector2.left : Vector2.up);
            goal = Rotate(new Vector3(16, 31, 0));
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
        }

        private void AdvanceChecked()
        {
            var before = movement.State.members.Select(x => x.positionUVH).ToArray();
            movement.Advance(.05f);
            nav.UpdatePendingGates();
            for (int i = 0; i < 36; i++)
            {
                var member = movement.State.members[i];
                if (member.localState == SquadStatus.Dead)
                    continue;
                if (member.surfaceId == "alternate:passage")
                    alternateCrossers.Add(member.memberId);
                Assert.That(member.surfaceId, Is.EqualTo(movement.State.anchorSurfaceId));
                Assert.That(member.positionUVH, Is.EqualTo(movement.State.anchorUVH +
                    (Vector3)movement.Layout.Offset(member.slotIndex, movement.State.headingUV)));

            }

            foreach (string key in new[]
            {
                "primary",
                "alternate"
            }

            )
                if (passages.Occupancy(key) > 0)
                    Assert.That(passages.Owner(key), Is.EqualTo(movement.State.squadId));
        }

        private void Complete()
        {
            int ticks = 0, stationary = 0;
            while (!movement.Arrived && movement.Mode != SquadMovementMode.NeedsReplan && ticks++ < 16000)
            {
                var before = movement.State.members.Select(x => x.positionUVH).ToArray();
                AdvanceChecked();
                bool moved = movement.State.members.Where((x, i) => Vector3.Distance(x.positionUVH, before[i]) > .00001f).Any();
                stationary = moved ? 0 : stationary + 1;
                if (stationary >= 100)
                    Assert.Fail("Self-blocked replan at tick " + ticks);
            }

            Assert.That(movement.Arrived, Is.True, movement.Mode + ": " + movement.LastReason);
            Assert.That(Vector3.Distance(movement.State.anchorUVH, goal), Is.LessThan(.0001f));
            Assert.That(passages.Occupancy("primary") + passages.Occupancy("alternate"), Is.Zero);
            Assert.That(passages.Owner("primary"), Is.Null);
            Assert.That(passages.Owner("alternate"), Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClosingBeforeEntryAutomaticallyUsesOtherGateInBothOrientations(bool rotate)
        {
            Create(rotate: rotate);
            string mapBefore = JsonUtility.ToJson(map);
            var members = movement.State.members.ToArray();
            Assert.That(nav.RequestGateStatus("primary", GateStatus.Closed), Is.True);
            Complete();
            Assert.That(alternateCrossers.Count, Is.EqualTo(36));
            Assert.That(movement.AutomaticReplanAttempts, Is.InRange(1, 7));
            Assert.That(movement.GlobalPathQueries, Is.LessThanOrEqualTo(8));
            Assert.That(movement.State.members, Is.EqualTo(members));
            Assert.That(JsonUtility.ToJson(map), Is.EqualTo(mapBefore));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PendingCloseLetsOriginalBodyExitAndReturnUsesAlternateGate(bool late)
        {
            Create();
            for (int i = 0; i < 300 && movement.State.anchorSurfaceId != "primary:passage"; i++)
                AdvanceChecked();
            Assert.That(movement.State.anchorSurfaceId, Is.EqualTo("primary:passage"));
            if (late)
                AdvanceChecked();
            Assert.That(nav.RequestGateStatus("primary", GateStatus.Closed), Is.False);
            Complete();
            Assert.That(nav.State.gates["primary"].status, Is.EqualTo(GateStatus.Closed));
            goal = new Vector3(16, 18);
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
            Complete();
            Assert.That(alternateCrossers.Count, Is.EqualTo(36));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnreachableGoalRetriesAtRegimentCadenceAndReopensUnlessStopped(bool stop)
        {
            Create(alternate: false);
            Assert.That(nav.RequestGateStatus("primary", GateStatus.Closed), Is.True);
            AdvanceChecked();
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.NeedsReplan));
            int queries = movement.GlobalPathQueries;
            int actualQueries = nav.PathQueryCount;
            string frozen = JsonUtility.ToJson(movement.State);
            for (int i = 0; i < 100; i++)
                movement.Advance(.05f);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(frozen));
            Assert.That(movement.GlobalPathQueries - queries, Is.InRange(0, 6));
            Assert.That(nav.PathQueryCount - actualQueries, Is.InRange(0, 6));
            Assert.That(movement.AutomaticReplanAttempts, Is.InRange(1, 7));
            if (stop)
                Assert.That(movement.Stop(), Is.True);
            frozen = JsonUtility.ToJson(movement.State);
            nav.RequestGateStatus("primary", GateStatus.Open);
            if (stop)
            {
                for (int i = 0; i < 100; i++)
                    movement.Advance(.05f);
                Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(frozen));
                Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            }
            else
            {
                AdvanceChecked();
                Complete();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnrelatedClosureRefreshesRoutesWithoutReplacingOccupiedFollowers(bool death)
        {
            Create();
            for (int i = 0; i < 300 && movement.State.anchorSurfaceId != "primary:passage"; i++)
                AdvanceChecked();
            var members = movement.State.members.ToArray();
            if (death)
                movement.RemoveMember(members.Last().memberId);
            var poses = members.Select(x => x.positionUVH).ToArray();
            nav.RequestGateStatus("alternate", GateStatus.Closed);
            movement.Advance(0);
            Assert.That(members.Select(x => x.positionUVH), Is.EqualTo(poses));
            Assert.That(movement.State.members, Is.EqualTo(members));
            Assert.That(movement.NavigationRefreshes, Is.EqualTo(1));
            Complete();
        }

        [Test]
        public void ReplacementDuringAlternateGateTransitUsesNewGoalImmediately()
        {
            Create();
            Assert.That(nav.RequestGateStatus("primary", GateStatus.Closed), Is.True);
            for (int i = 0; i < 1000 && movement.State.anchorSurfaceId != "alternate:passage"; i++)
                AdvanceChecked();
            Assert.That(movement.State.anchorSurfaceId, Is.EqualTo("alternate:passage"));
            goal = new Vector3(19, 14);
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            Complete();
        }

        [Test]
        public void AllDeadMembersReleasePendingClosureWithoutAnotherLivingSquad()
        {
            Create(alternate: false);
            for (int i = 0; i < 300 && movement.State.anchorSurfaceId != "primary:passage"; i++)
                AdvanceChecked();
            Assert.That(nav.RequestGateStatus("primary", GateStatus.Closed), Is.False);
            foreach (var member in movement.State.members.ToArray())
                Assert.That(movement.RemoveMember(member.memberId), Is.True);
            movement.Advance(.05f);
            Assert.That(nav.State.gates["primary"].pendingClose, Is.False);
            Assert.That(nav.State.gates["primary"].status, Is.EqualTo(GateStatus.Closed));
            Assert.That(passages.Owner("primary"), Is.Null);
            Assert.That(passages.Occupancy("primary"), Is.Zero);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Dead));
        }
    }
}
