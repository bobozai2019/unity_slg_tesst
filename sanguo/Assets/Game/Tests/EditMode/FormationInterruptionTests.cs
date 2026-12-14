using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public class FormationInterruptionTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator passages;
        private string key;
        private ModuleInstance wall;
        [TearDown]
        public void Cleanup()
        {
            if (map != null)
                Object.DestroyImmediate(map);
            if (source != null)
                Object.DestroyImmediate(source);
        }

        private SquadMovement Create(bool stair)
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "formation-interruption";
            for (int u = 0; u < 3; u++)
                for (int v = 0; v < 3; v++)
                    MapEditing.AddChunk(source, new Vector2Int(u, v));
            if (stair)
            {
                wall = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0);
                key = MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1).instanceId + ":stair";
            }
            else
            {
                MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(10, 24), new Vector2(20, 1.28f), 0);
                key = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(22, 24), new Vector2(4, 1.28f), 0).instanceId;
                MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(36, 24), new Vector2(24, 1.28f), 0);
            }

            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            passages = new PassageCoordinator();
            if (!stair)
                nav.RequestGateStatus(key, GateStatus.Open);
            var movement = new SquadMovement(nav, passages, "interrupt", stair ? new Vector3(10, 14, 0) : new Vector3(22, 18, 0), "ground", Vector2.up);
            Assert.That(movement.Move(stair ? new Vector3(36, 24, 4) : new Vector3(22, 31, 0), stair ? wall.instanceId + ":top" : "ground"), Is.True, movement.LastReason);
            return movement;
        }

        private void AssertRigid(SquadMovement movement)
        {
            Assert.That(passages.RegisteredBodyCount, Is.EqualTo(1));
            foreach (var member in movement.State.members.Where(m => m.localState != SquadStatus.Dead))
            {
                Assert.That(member.positionUVH, Is.EqualTo(movement.State.anchorUVH +
                    (Vector3)movement.Layout.Offset(member.slotIndex, movement.State.headingUV)));
                Assert.That(member.surfaceId, Is.EqualTo(movement.State.anchorSurfaceId));
                Assert.That(member.headingUV, Is.EqualTo(movement.State.headingUV));
            }
        }

        private void Finish(SquadMovement movement)
        {
            for (int i = 0; i < 2000 && !movement.Arrived; i++)
            {
                movement.Advance(.05f);
                AssertRigid(movement);
            }
            Assert.That(movement.Arrived, Is.True, movement.LastReason);
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public void StopInsidePassageFreezesWholeRegimentAndRedirectsImmediately(bool stair, bool forward, bool casualty)
        {
            var movement = Create(stair);
            for (int i = 0; i < 500 && !movement.InTransit; i++)
                movement.Advance(.05f);
            Assert.That(movement.InTransit, Is.True);
            var members = movement.State.members.ToArray();
            var victim = members[7];
            var deathPosition = victim.positionUVH;
            if (casualty)
                movement.RemoveMember(victim.memberId);
            Assert.That(movement.Stop(), Is.True);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Stopped));
            string frozen = JsonUtility.ToJson(movement.State);
            movement.Advance(.5f);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(frozen));
            var target = stair ? (forward ? new Vector3(38, 24, 4) : new Vector3(10, 14)) :
                (forward ? new Vector3(22, 31) : new Vector3(22, 18));
            Assert.That(movement.Move(target, stair && forward ? wall.instanceId + ":top" : "ground"), Is.True, movement.LastReason);
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            Finish(movement);
            Assert.That(movement.State.members, Is.EqualTo(members));
            Assert.That(movement.State.anchorUVH, Is.EqualTo(target));
            if (casualty)
            {
                Assert.That(victim.positionUVH, Is.EqualTo(deathPosition));
                Assert.That(victim.localState, Is.EqualTo(SquadStatus.Dead));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ActiveReplacementIsImmediateLatestWinsAndExecutionHasNoMemberQueries(bool stair)
        {
            var movement = Create(stair);
            movement.Advance(.5f);
            var start = stair ? new Vector3(10, 14) : new Vector3(22, 18);
            Assert.That(movement.Move(start, "ground"), Is.True);
            var latest = start + Vector3.right * 2;
            Assert.That(movement.Move(latest, "ground"), Is.True);
            long queries = nav.TotalPathQueryCount;
            Finish(movement);
            Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            Assert.That(movement.State.anchorUVH, Is.EqualTo(latest));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidReplacementIsAtomicAndStopCancelsActiveRoute(bool stair)
        {
            var movement = Create(stair);
            movement.Advance(.5f);
            string before = JsonUtility.ToJson(movement.State);
            Assert.That(movement.Move(new Vector3(-100, -100), "ground"), Is.False);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
            Assert.That(movement.Stop(), Is.True);
            before = JsonUtility.ToJson(movement.State);
            Assert.That(movement.Move(new Vector3(-100, -100), "ground"), Is.False);
            movement.Advance(.5f);
            Assert.That(JsonUtility.ToJson(movement.State), Is.EqualTo(before));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WallOrGroundContinuationKeepsAllOriginalMembersAndCanReturn(bool casualty)
        {
            var movement = Create(true);
            Finish(movement);
            var members = movement.State.members.ToArray();
            if (casualty)
                movement.RemoveMember(members[7].memberId);
            Assert.That(movement.Move(new Vector3(38, 24, 4), wall.instanceId + ":top"), Is.True);
            Finish(movement);
            Assert.That(movement.Stop(), Is.True);
            Assert.That(movement.Move(new Vector3(10, 14), "ground"), Is.True);
            Finish(movement);
            Assert.That(movement.State.members, Is.EqualTo(members));
        }

        [Test]
        public void EntireRegimentDeathInsideGateReleasesOnlyBodyAndPendingClosure()
        {
            var movement = Create(false);
            for (int i = 0; i < 500 && !movement.InTransit; i++)
                movement.Advance(.05f);
            Assert.That(movement.InTransit, Is.True);
            Assert.That(nav.RequestGateStatus(key, GateStatus.Closed), Is.False);
            foreach (var member in movement.State.members.ToArray())
                Assert.That(movement.RemoveMember(member.memberId), Is.True);
            Assert.That(passages.RegisteredBodyCount, Is.Zero);
            Assert.That(nav.State.gates[key].status, Is.EqualTo(GateStatus.Closed));
            Assert.That(movement.Mode, Is.EqualTo(SquadMovementMode.Dead));
            Assert.That(movement.Stop(), Is.False);
            Assert.That(movement.Move(new Vector3(22, 31), "ground"), Is.False);
        }

        [Test]
        public void DestroyedGateRefreshesWholeRouteWithoutReplacingLivingMembers()
        {
            var movement = Create(false);
            var members = movement.State.members.ToArray();
            Assert.That(nav.RequestGateStatus(key, GateStatus.Destroyed), Is.True);
            Finish(movement);
            Assert.That(movement.NavigationRefreshes, Is.EqualTo(1));
            Assert.That(movement.State.members, Is.EqualTo(members));
        }

        [Test]
        public void RedirectInsideGateReleasesRegimentWhenBackOutside()
        {
            var movement = Create(false);
            for (int i = 0; i < 500 && !movement.InTransit; i++)
                movement.Advance(.05f);
            Assert.That(movement.InTransit, Is.True);
            Assert.That(passages.RegisteredBodyCount, Is.EqualTo(1));
            var outside = new Vector3(22, 18, 0);
            Assert.That(movement.Move(outside, "ground"), Is.True, movement.LastReason);
            Finish(movement);
            Assert.That(movement.State.anchorUVH, Is.EqualTo(outside));
            Assert.That(movement.InTransit, Is.False);
            Assert.That(passages.Occupancy(key), Is.Zero);
            Assert.That(passages.Owner(key), Is.Null);
        }
    }
}
