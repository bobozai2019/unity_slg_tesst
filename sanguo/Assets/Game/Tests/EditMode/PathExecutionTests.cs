using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public class PathExecutionTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator passages;
        private ModuleInstance gate;
        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "path-execution";
            source.chunkSizeUV = 8;
            MapEditing.AddChunk(source, Vector2Int.zero);
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(1.5f, 4), new Vector2(3, 1), 0);
            gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(4, 4), new Vector2(2, 1), 0);
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(6.5f, 4), new Vector2(3, 1), 0);
            map = MapCompiler.Build(source);
            nav = new SurfaceNavigator(map);
            passages = new PassageCoordinator();
            nav.RequestGateStatus(gate.instanceId, GateStatus.Open);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(map);
            Object.DestroyImmediate(source);
        }

        private PathFollower Follower(string id, Vector3 start, Vector3 goal)
        {
            var follower = new PathFollower(nav, id, id + ":member", start, "ground", passages);
            var squad = new SquadState
            {
                squadId = id,
                agentProfileId = "infantry"
            };
            squad.members.Add(follower.Member);
            nav.State.squads.Add(id, squad);
            Assert.That(follower.Assign(nav.FindPath(start, "ground", goal, "ground", "infantry", nav.NavRevision)), Is.True);
            return follower;
        }

        [TestCase(0.02f, false, 2f, 2f, 2f)]
        [TestCase(0.05f, false, 2f, 2f, 2f)]
        [TestCase(0.05f, true, 2f, 2f, 2f)]
        [TestCase(0.05f, false, 4f, 1f, 0.45f)]
        [TestCase(0.05f, true, 1f, 4f, 0.45f)]
        [TestCase(0.2f, false, 4f, 4f, 0.45f)]
        public void OpposingUnits_KeepPhysicalSeparationAndBothFinish(float step, bool reverseOrder, float firstSpeed, float secondSpeed, float gateWidth)
        {
            if (gateWidth != 2)
            {
                gate.sizeUV.x = gateWidth;
                source.moduleInstances[0].sizeUV.x = 4 - gateWidth * 0.5f;
                source.moduleInstances[0].positionUVH.x = source.moduleInstances[0].sizeUV.x * 0.5f;
                source.moduleInstances[2].sizeUV.x = source.moduleInstances[0].sizeUV.x;
                source.moduleInstances[2].positionUVH.x = 8 - source.moduleInstances[2].sizeUV.x * 0.5f;
                Object.DestroyImmediate(map);
                map = MapCompiler.Build(source);
                nav = new SurfaceNavigator(map);
                nav.RequestGateStatus(gate.instanceId, GateStatus.Open);
            }

            var first = Follower("first", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            var second = Follower("second", new Vector3(4, 6, 0), new Vector3(4, 2, 0));
            first.Speed = firstSpeed;
            second.Speed = secondSpeed;
            bool waited = false;
            for (int tick = 0; tick < Mathf.CeilToInt(30 / step); tick++)
            {
                if (reverseOrder)
                    second.Advance(step);
                first.Advance(step);
                if (!reverseOrder)
                    second.Advance(step);
                waited |= first.Status == PathExecutionStatus.Waiting || second.Status == PathExecutionStatus.Waiting;
                Assert.That(passages.Occupancy(gate.instanceId), Is.LessThanOrEqualTo(1));
                Assert.That(nav.IsWalkable(first.Member.positionUVH, first.Member.surfaceId), Is.True);
                Assert.That(nav.IsWalkable(second.Member.positionUVH, second.Member.surfaceId), Is.True);
                Assert.That(Vector3.Distance(first.Member.positionUVH, second.Member.positionUVH), Is.GreaterThanOrEqualTo(0.36f), "Physical footprints overlapped at tick " + tick);
            }

            Assert.That(waited, Is.True);
            Assert.That(first.Status, Is.EqualTo(PathExecutionStatus.Arrived));
            Assert.That(second.Status, Is.EqualTo(PathExecutionStatus.Arrived));
            Assert.That(passages.Owner(gate.instanceId), Is.Null);
        }

        [Test]
        public void OpposingStairUsers_WaitOnLegalWallTopAndBothFinish()
        {
            source.moduleInstances.Clear();
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(3.5f, 4), new Vector2(3, 1), 0);
            ModuleInstance wall = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(6.5f, 4), new Vector2(3, 1), 0);
            Object.DestroyImmediate(map);
            map = MapCompiler.Build(source);
            nav = new SurfaceNavigator(map);
            var first = new PathFollower(nav, "up", "up:m", new Vector3(1, 4, 0), "ground", passages);
            var second = new PathFollower(nav, "down", "down:m", new Vector3(6.5f, 4, MapCompiler.WallHeight), wall.instanceId + ":top", passages);
            first.Assign(nav.FindPath(first.Member.positionUVH, first.Member.surfaceId, second.Member.positionUVH, second.Member.surfaceId, "infantry", nav.NavRevision));
            second.Assign(nav.FindPath(second.Member.positionUVH, second.Member.surfaceId, first.Member.positionUVH, first.Member.surfaceId, "infantry", nav.NavRevision));
            for (int tick = 0; tick < 600; tick++)
            {
                first.Advance(0.05f);
                second.Advance(0.05f);
                Assert.That(nav.IsWalkable(first.Member.positionUVH, first.Member.surfaceId), Is.True);
                Assert.That(nav.IsWalkable(second.Member.positionUVH, second.Member.surfaceId), Is.True);
                Assert.That(Vector2.Distance(first.Member.positionUVH, second.Member.positionUVH), Is.GreaterThanOrEqualTo(0.36f));
            }

            Assert.That(first.Status, Is.EqualTo(PathExecutionStatus.Arrived), first.Member.positionUVH + " vs " + second.Member.positionUVH);
            Assert.That(second.Status, Is.EqualTo(PathExecutionStatus.Arrived));
        }

        [Test]
        public void StopWhileWaiting_KeepsLegalBayAndClearsQueue()
        {
            var first = Follower("first", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            var second = Follower("second", new Vector3(4, 6, 0), new Vector3(4, 2, 0));
            for (int tick = 0; tick < 15; tick++)
            {
                first.Advance(0.05f);
                second.Advance(0.05f);
            }

            Assert.That(second.Status, Is.EqualTo(PathExecutionStatus.Waiting));
            second.Stop();
            Assert.That(passages.WaitingCount(gate.instanceId), Is.Zero);
            Vector3 stopped = second.Member.positionUVH;
            for (int tick = 0; tick < 100; tick++)
            {
                first.Advance(0.05f);
                second.Advance(0.05f);
                Assert.That(Vector3.Distance(first.Member.positionUVH, second.Member.positionUVH), Is.GreaterThanOrEqualTo(0.36f));
            }

            Assert.That(second.Member.positionUVH, Is.EqualTo(stopped));
            Assert.That(first.Status, Is.EqualTo(PathExecutionStatus.Arrived));
            Assert.That(passages.Owner(gate.instanceId), Is.Null);
        }

        [Test]
        public void NewCommandBeforeEntry_ReleasesOldReservation()
        {
            var follower = Follower("redirect", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            for (int tick = 0; tick < 6; tick++)
                follower.Advance(0.05f);
            Assert.That(passages.Owner(gate.instanceId), Is.EqualTo("redirect"));
            Assert.That(passages.Occupancy(gate.instanceId), Is.Zero);
            Assert.That(follower.Assign(nav.FindPath(follower.Member.positionUVH, "ground", new Vector3(2, 2, 0), "ground", "infantry", nav.NavRevision)), Is.True);
            Assert.That(passages.Owner(gate.instanceId), Is.Null);
            for (int tick = 0; tick < 100; tick++)
                follower.Advance(0.05f);
            Assert.That(follower.Status, Is.EqualTo(PathExecutionStatus.Arrived));
        }

        [Test]
        public void StopInsideGate_DrainsOutBeforeReleasingItsPhysicalFootprint()
        {
            var follower = Follower("stop", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            for (int tick = 0; tick < 100 && follower.Member.surfaceId == "ground"; tick++)
                follower.Advance(0.05f);
            Assert.That(follower.Member.surfaceId, Is.EqualTo(gate.instanceId + ":passage"));
            follower.Stop();
            Assert.That(passages.Owner(gate.instanceId), Is.EqualTo("stop"));
            for (int tick = 0; tick < 100; tick++)
                follower.Advance(0.05f);
            Assert.That(follower.Status, Is.EqualTo(PathExecutionStatus.Stopped));
            Assert.That(follower.Member.surfaceId, Is.EqualTo("ground"));
            Assert.That(passages.Owner(gate.instanceId), Is.Null);
            Assert.That(NavGeometry.CapsuleIntersectsPolygon(follower.Member.positionUVH, follower.Member.positionUVH, 0.18f, MapCompiler.Rectangle(MapCompiler.Bounds(gate))), Is.False);
        }

        [Test]
        public void DeathInPassage_RemovesOccupancyAndLetsWaitingOwnerContinue()
        {
            var first = Follower("first", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            var second = Follower("second", new Vector3(4, 6, 0), new Vector3(4, 2, 0));
            for (int tick = 0; tick < 20; tick++)
            {
                first.Advance(0.05f);
                second.Advance(0.05f);
            }

            Assert.That(passages.Owner(gate.instanceId), Is.EqualTo("first"));
            first.RemoveDead();
            for (int tick = 0; tick < 100; tick++)
                second.Advance(0.05f);
            Assert.That(second.Status, Is.EqualTo(PathExecutionStatus.Arrived));
            Assert.That(passages.Occupancy(gate.instanceId), Is.Zero);
        }

        [Test]
        public void GateRevisionChange_StopsOldRouteAtLastLegalPosition()
        {
            var follower = Follower("stale", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            follower.Advance(0.1f);
            Vector3 position = follower.Member.positionUVH;
            nav.RequestGateStatus(gate.instanceId, GateStatus.Closed);
            follower.Advance(0.5f);
            Assert.That(follower.Status, Is.EqualTo(PathExecutionStatus.NeedsReplan));
            Assert.That(follower.Member.positionUVH, Is.EqualTo(position));
            Assert.That(nav.IsWalkable(position, follower.Member.surfaceId), Is.True);
        }

        [Test]
        public void FailedReplacementCommand_PreservesCurrentLegalRoute()
        {
            var follower = Follower("valid", new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            PathResult previous = follower.Route;
            Assert.That(follower.Assign(nav.FindPath(follower.Member.positionUVH, "ground", new Vector3(-1, 2, 0), "ground", "infantry", nav.NavRevision)), Is.False);
            Assert.That(follower.Route, Is.SameAs(previous));
        }
    }

    public class PassageCoordinatorTests
    {
        [Test]
        public void CancellationAndDeath_DoNotLeakOwnersOrSkipTheQueue()
        {
            var queue = new PassageCoordinator();
            Assert.That(queue.TryAcquire("stairs", "A"), Is.True);
            Assert.That(queue.EnterMember("stairs", "A", "a"), Is.True);
            Assert.That(queue.TryAcquire("stairs", "B"), Is.False);
            Assert.That(queue.TryAcquire("stairs", "C"), Is.False);
            queue.CancelOwner("A");
            Assert.That(queue.Owner("stairs"), Is.EqualTo("A"));
            queue.RemoveDeadMember("a");
            Assert.That(queue.TryAcquire("stairs", "C"), Is.False);
            Assert.That(queue.TryAcquire("stairs", "B"), Is.True);
            queue.CompleteOwner("stairs", "B");
            Assert.That(queue.TryAcquire("stairs", "C"), Is.True);
        }

        [Test]
        public void RepeatedRequestsAndWaitingStop_DoNotDuplicateQueueEntries()
        {
            var queue = new PassageCoordinator();
            queue.TryAcquire("gate", "A");
            for (int i = 0; i < 10; i++)
                queue.TryAcquire("gate", "B");
            Assert.That(queue.WaitingCount("gate"), Is.EqualTo(1));
            queue.CancelOwner("B");
            Assert.That(queue.WaitingCount("gate"), Is.Zero);
            queue.CancelOwner("A");
            Assert.That(queue.Owner("gate"), Is.Null);
        }
    }
}
