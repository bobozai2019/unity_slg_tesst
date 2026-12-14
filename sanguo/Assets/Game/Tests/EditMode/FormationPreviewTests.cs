using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public class FormationPreviewTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator passages;
        [SetUp]
        public void Setup()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "formation-preview";
            for (int u = 0; u < 3; u++)
                for (int v = 0; v < 3; v++)
                    MapEditing.AddChunk(source, new Vector2Int(u, v));
        }

        private void Build()
        {
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            passages = new PassageCoordinator();
        }

        private void Gate()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(11, 24), new Vector2(22, 1.28f), 0);
            MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(24, 24), new Vector2(4, 1.28f), 0).instanceId = "gate";
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(37, 24), new Vector2(22, 1.28f), 0);
            Build();
            nav.RequestGateStatus("gate", GateStatus.Open);
        }

        private static void Finish(SquadMovement movement)
        {
            int ticks = 0;
            while (!movement.Arrived && ticks++ < 4000)
                movement.Advance(.05f);
            Assert.That(movement.Arrived, Is.True, movement.LastReason);
        }

        private static void MatchLandings(SquadMovement movement, FormationMovePreview preview)
        {
            foreach (var landing in preview.landings)
            {
                var member = movement.State.members.Single(x => x.memberId == landing.memberId);
                Assert.That(member.surfaceId, Is.EqualTo(landing.surfaceId));
                Assert.That(Vector3.Distance(member.positionUVH, landing.positionUVH), Is.LessThan(.002f), landing.memberId);
            }
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(map);
            Object.DestroyImmediate(source);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OpenSurfacePreviewPreservesCommandAndPredictsSurvivorSlots(bool turn)
        {
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(12, 12, 0), "ground", Vector2.up);
            movement.RemoveMember(movement.State.members[7].memberId);
            movement.RemoveMember(movement.State.members[30].memberId);
            Assert.That(movement.Move(new Vector3(12, 16, 0), "ground"), Is.True);
            string before = JsonUtility.ToJson(movement.State);
            int queries = movement.GlobalPathQueries;
            var target = turn ? new Vector3(20, 12, 0) : new Vector3(12, 20, 0);
            var preview = movement.PreviewMove(target, "ground");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.landings.Count, Is.EqualTo(34));
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.GlobalPathQueries, Is.EqualTo(queries));
            Assert.That(movement.Move(target, "ground"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [Test]
        public void WalkableBodyWithOverlappingVisualSlotsAcceptsPreviewAndCommit()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(16, 24), new Vector2(32, 1.28f), 0);
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(16, 17, 0), "ground", Vector2.up);
            var target = new Vector3(16, 21.7f, 0);
            Assert.That(nav.FindPath(movement.State.anchorUVH, "ground", target, "ground", "infantry", nav.NavRevision).status, Is.EqualTo(PathStatus.Success));
            string before = JsonUtility.ToJson(movement.State);
            var preview = movement.PreviewMove(target, "ground");
            Assert.That(preview.accepted, Is.True, preview.reason);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.Move(target, "ground"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ImmediateMoveMatchesSeparatePreviewAndCommitWithoutRepeatingSearch(bool gate)
        {
            if (gate)
                Gate();
            else
                Build();
            Vector3 start = gate ? new Vector3(24, 18) : new Vector3(12, 12);
            Vector3 target = gate ? new Vector3(24, 31) : new Vector3(12, 20);
            var separate = new SquadMovement(nav, passages, "squad", start, "ground", Vector2.up);
            var immediateNav = new SurfaceNavigator(map);
            if (gate)
                immediateNav.RequestGateStatus("gate", GateStatus.Open);
            var immediatePassages = new PassageCoordinator();
            var immediate = new SquadMovement(immediateNav, immediatePassages, "squad", start, "ground", Vector2.up);
            separate.RemoveMember(separate.State.members[7].memberId);
            immediate.RemoveMember(immediate.State.members[7].memberId);
            long queries = nav.TotalPathQueryCount;
            Assert.That(separate.PreviewMove(target, "ground").accepted, Is.True);
            Assert.That(separate.Move(target, "ground"), Is.True);
            long separateQueries = nav.TotalPathQueryCount - queries;
            queries = immediateNav.TotalPathQueryCount;
            Assert.That(immediate.MoveIfFeasible(target, "ground"), Is.True);
            Assert.That(immediateNav.TotalPathQueryCount - queries, Is.LessThan(separateQueries));
            Assert.That(immediate.Mode, Is.EqualTo(separate.Mode));
            Assert.That(immediatePassages.RegisteredBodyCount, Is.EqualTo(1));
            Assert.That(JsonUtility.ToJson(immediate.State), Is.EqualTo(JsonUtility.ToJson(separate.State)));
            for (int tick = 0; tick < 4000 && (!separate.Arrived || !immediate.Arrived); tick++)
            {
                separate.Advance(.05f);
                immediate.Advance(.05f);
                Assert.That(JsonUtility.ToJson(immediate.State), Is.EqualTo(JsonUtility.ToJson(separate.State)), "tick " + tick);
            }

            Assert.That(immediate.Arrived && separate.Arrived, Is.True);
            if (gate)
            {
                Assert.That(immediatePassages.RegisteredBodyCount, Is.EqualTo(1));
                Assert.That(immediatePassages.Owner("gate"), Is.Null);
                Assert.That(immediatePassages.Occupancy("gate"), Is.Zero);
            }
        }

        [Test]
        public void ImmediateMoveRejectsInvalidGoalWithoutReplacingActiveCommand()
        {
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(12, 12), "ground", Vector2.up);
            Assert.That(movement.MoveIfFeasible(new Vector3(12, 20), "ground"), Is.True);
            movement.Advance(.05f);
            string before = JsonUtility.ToJson(movement.State);
            Assert.That(movement.MoveIfFeasible(new Vector3(-20, -20), "ground", out string reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Finish(movement);
            Assert.That(Vector3.Distance(movement.State.anchorUVH, new Vector3(12, 20)), Is.LessThan(.02f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ImmediateBodyMoveMatchesSeparatePreviewWithOppositeInitialHeading(bool alreadyTurning)
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0).instanceId = "wall";
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId = "stair";
            Build();
            var otherNav = new SurfaceNavigator(map);
            var otherPassages = new PassageCoordinator();
            var start = new Vector3(10, 14);
            var goal = new Vector3(36, 24, 4);
            var separate = new SquadMovement(nav, passages, "squad", start, "ground", Vector2.down);
            var immediate = new SquadMovement(otherNav, otherPassages, "squad", start, "ground", Vector2.down);
            if (alreadyTurning)
            {
                Assert.That(separate.Move(goal, "wall:top") && immediate.Move(goal, "wall:top"), Is.True);
                Assert.That(immediate.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            }

            separate.RemoveMember(separate.State.members[7].memberId);
            immediate.RemoveMember(immediate.State.members[7].memberId);
            string before = JsonUtility.ToJson(immediate.State);
            long separateBefore = nav.TotalPathQueryCount, immediateBefore = otherNav.TotalPathQueryCount;
            var preview = separate.PreviewMove(goal, "wall:top");
            Assert.That(preview.accepted, Is.True, preview.reason);
            Assert.That(preview.phase, Is.EqualTo("Regiment"));
            Assert.That(separate.Move(goal, "wall:top"), Is.True);
            Assert.That(immediate.MoveIfFeasible(goal, "wall:top"), Is.True);
            Assert.That(otherNav.TotalPathQueryCount - immediateBefore, Is.LessThan(nav.TotalPathQueryCount - separateBefore));
            Assert.That(immediate.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            Assert.That(immediate.State.headingUV, Is.EqualTo(Vector2.down));
            Assert.That(JsonUtility.ToJson(immediate.State), Is.EqualTo(JsonUtility.ToJson(separate.State)));
            for (int tick = 0; tick < 4000 && (!separate.Arrived || !immediate.Arrived); tick++)
            {
                separate.Advance(.05f);
                immediate.Advance(.05f);
                Assert.That(immediate.Mode, Is.EqualTo(separate.Mode));
                Assert.That(JsonUtility.ToJson(immediate.State), Is.EqualTo(JsonUtility.ToJson(separate.State)), "tick " + tick);
                foreach (var connector in map.connectors)
                {
                    string key = PathFollower.PassageKey(map, connector);
                    Assert.That(otherPassages.Owner(key), Is.EqualTo(passages.Owner(key)), key);
                    Assert.That(otherPassages.Occupancy(key), Is.EqualTo(passages.Occupancy(key)), key);
                }
            }

            Assert.That(immediate.Arrived && separate.Arrived, Is.True);
        }

        [Test]
        public void GatePreviewDoesNotMutateBodiesAndPredictsRigidSlots()
        {
            Gate();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(24, 18, 0), "ground", Vector2.up);
            var target = new Vector3(24, 31, 0);
            string before = JsonUtility.ToJson(movement.State);
            var preview = movement.PreviewMove(target, "ground");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.landings.Count, Is.EqualTo(36));
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(passages.Owner("gate"), Is.Null);
            Assert.That(passages.Occupancy("gate"), Is.Zero);
            Assert.That(movement.Move(target, "ground"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [Test]
        public void OccupiedVisualSlotDoesNotRejectFreeRegimentBody()
        {
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(12, 12, 0), "ground", Vector2.up);
            var target = new Vector3(12, 20, 0);
            var first = movement.PreviewMove(target, "ground").landings[0];
            var blocker = new PathFollower(nav, "other", "blocker", first.positionUVH, "ground", passages);
            string before = JsonUtility.ToJson(blocker.Member);
            var preview = movement.PreviewMove(target, "ground");
            Assert.That(preview.accepted, Is.True);
            Assert.That(preview.landings.Any(x => x.occupied), Is.False, "Visual slots do not participate in body occupancy");
            Assert.That(JsonUtility.ToJson(blocker.Member), Is.EqualTo(before));
            Assert.That(movement.Move(target, "ground"), Is.True);
        }

        [Test]
        public void PreviewingRedirectInsideGatePreservesCurrentBodyAndCommand()
        {
            Gate();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(24, 18, 0), "ground", Vector2.up);
            Assert.That(movement.Move(new Vector3(24, 31, 0), "ground"), Is.True);
            for (int ticks = 0; ticks < 400 && !movement.InTransit; ticks++)
                movement.Advance(.05f);
            Assert.That(movement.InTransit, Is.True);
            string before = JsonUtility.ToJson(movement.State);
            int occupancy = passages.Occupancy("gate");
            var members = movement.State.members.ToArray();
            var preview = movement.PreviewMove(new Vector3(20, 14, 0), "ground");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.phase, Is.EqualTo("Regiment"));
            Assert.That(movement.CanStop(out _), Is.True);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.State.members, Is.EqualTo(members));
            Assert.That(movement.InTransit, Is.True);
            Assert.That(passages.Owner("gate"), Is.Null);
            Assert.That(passages.Occupancy("gate"), Is.EqualTo(occupancy));
            Assert.That(movement.Move(new Vector3(20, 14, 0), "ground"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
            Assert.That(movement.State.anchorUVH, Is.EqualTo(new Vector3(20, 14, 0)));
        }

        [Test]
        public void WallTopPreviewPredictsRigidSlotsAndContinuationWithoutMutation()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0).instanceId = "wall";
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId = "stair";
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(10, 14, 0), "ground", Vector2.up);
            var target = new Vector3(36, 24, 4);
            var preview = movement.PreviewMove(target, "wall:top");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.landings.All(x => x.surfaceId == "wall:top"), Is.True);
            Assert.That(movement.Move(target, "wall:top"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
            var before = JsonUtility.ToJson(movement.State);
            preview = movement.PreviewMove(new Vector3(38, 24, 4), "wall:top");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(passages.Owner("stair:stair"), Is.Null);
            Assert.That(movement.Move(new Vector3(38, 24, 4), "wall:top"), Is.True);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StoppedBodyPreviewKeepsPoseAndMatchesResumeOrRedirectAcceptance(bool redirect)
        {
            Gate();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(24, 18, 0), "ground", Vector2.up);
            var original = new Vector3(24, 31, 0);
            Assert.That(movement.Move(original, "ground"), Is.True);
            for (int ticks = 0; ticks < 400 && !movement.InTransit; ticks++)
                movement.Advance(.05f);
            Assert.That(movement.Stop(), Is.True);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            var goal = redirect ? new Vector3(20, 14, 0) : original;
            string before = JsonUtility.ToJson(movement.State);
            var preview = movement.PreviewMove(goal, "ground");
            Assert.That(preview.accepted, Is.True, preview.reason);
            Assert.That(preview.finalLandings, Is.True);
            Assert.That(preview.landings.Count, Is.EqualTo(36));
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
            Finish(movement);
            MatchLandings(movement, preview);
            Assert.That(Vector3.Distance(movement.State.anchorUVH, goal), Is.LessThan(.002f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OppositeHeadingForecastPredictsRigidWallTopFormation(bool alreadyTurning)
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0).instanceId = "wall";
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId = "stair";
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(10, 14, 0), "ground", Vector2.down);
            var goal = new Vector3(36, 24, 4);
            if (alreadyTurning)
            {
                Assert.That(movement.Move(goal, "wall:top"), Is.True, movement.LastReason);
                movement.Advance(.4f);
                Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            }

            string before = JsonUtility.ToJson(movement.State);
            var preview = movement.PreviewMove(goal, "wall:top");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.phase, Is.EqualTo("Regiment"));
            Assert.That(preview.landings.Count, Is.EqualTo(36));
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.Mode, Is.EqualTo(alreadyTurning ? SquadMovementMode.Regiment : SquadMovementMode.Regiment));
            Assert.That(movement.Move(goal, "wall:top"), Is.True, movement.LastReason);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [Test]
        public void BlockedBodyDestinationRejectsWithoutReplacingExistingOrder()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(16, 24), new Vector2(32, 1.28f), 0);
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(16, 17, 0), "ground", Vector2.down);
            Assert.That(movement.Move(new Vector3(16, 12, 0), "ground"), Is.True);
            string before = JsonUtility.ToJson(movement.State);
            var goal = new Vector3(16, 24, 0);
            var preview = movement.PreviewMove(goal, "ground");
            Assert.That(preview.accepted, Is.False);
            Assert.That(movement.Move(goal, "ground"), Is.False);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Finish(movement);
            Assert.That(movement.State.anchorUVH, Is.EqualTo(new Vector3(16, 12, 0)));
        }

        [Test]
        public void StoppedGateBodyForecastPreservesGateAndMatchesRedirect()
        {
            Gate();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(24, 18, 0), "ground", Vector2.up);
            Assert.That(movement.Move(new Vector3(24, 31, 0), "ground"), Is.True);
            for (int ticks = 0; ticks < 400 && !movement.InTransit; ticks++)
                movement.Advance(.05f);
            Assert.That(movement.Stop(), Is.True);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            var goal = new Vector3(20, 14, 0);
            string before = JsonUtility.ToJson(movement.State), gateBefore = JsonUtility.ToJson(nav.State.gates["gate"]);
            var preview = movement.PreviewMove(goal, "ground");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(JsonUtility.ToJson(nav.State.gates["gate"]), Is.EqualTo(gateBefore));
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
            Finish(movement);
            MatchLandings(movement, preview);
        }

        [Test]
        public void VisualTurnArcObstacleDoesNotRejectLegalBodyRoute()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0).instanceId = "wall";
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId = "stair";
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(12.7f, 14), new Vector2(1, 1.28f), 0).instanceId = "turn-blocker";
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(10, 14, 0), "ground", Vector2.down);
            Assert.That(movement.Move(new Vector3(10, 10, 0), "ground"), Is.True);
            string before = JsonUtility.ToJson(movement.State);
            var goal = new Vector3(36, 24, 4);
            var preview = movement.PreviewMove(goal, "wall:top");
            Assert.That(preview.accepted, Is.True, preview.reason);
            Assert.That(movement.Move(goal, "wall:top"), Is.True);
            Finish(movement);
            Assert.That(movement.State.anchorUVH, Is.EqualTo(goal));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WallTopStopForecastsDirectRegimentReturnToGround(bool casualty)
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0).instanceId = "wall";
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId = "stair";
            Build();
            var movement = new SquadMovement(nav, passages, "squad", new Vector3(10, 14, 0), "ground", Vector2.up);
            Assert.That(movement.Move(new Vector3(36, 24, 4), "wall:top"), Is.True);
            Finish(movement);
            Assert.That(movement.Move(new Vector3(38, 24, 4), "wall:top"), Is.True);
            movement.Advance(.2f);
            if (casualty)
                movement.RemoveMember(movement.State.members[7].memberId);
            Assert.That(movement.Stop(), Is.True);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            var goal = new Vector3(10, 14, 0);
            string before = JsonUtility.ToJson(movement.State);
            var preview = movement.PreviewMove(goal, "ground");
            Assert.That(preview.accepted && preview.finalLandings, Is.True, preview.reason);
            Assert.That(preview.phase, Is.EqualTo("Regiment"));
            Assert.That(preview.landings.Count, Is.EqualTo(casualty ? 35 : 36));
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(passages.Owner("stair:stair"), Is.Null);
            Assert.That(movement.Move(goal, "ground"), Is.True, movement.LastReason);
            Finish(movement);
            MatchLandings(movement, preview);
        }
    }
}
