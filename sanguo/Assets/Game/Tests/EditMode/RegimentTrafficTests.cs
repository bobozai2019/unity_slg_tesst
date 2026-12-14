using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public sealed class RegimentTrafficTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator traffic;
        private SquadMovement first, second;
        private const float Center = 24.25f;
        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>(); source.mapId = "whole-body-traffic";
            for (int x = 0; x < 3; x++) for (int y = 0; y < 3; y++) MapEditing.AddChunk(source, new Vector2Int(x, y));
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2((Center - .64f) / 2, 24), new Vector2(Center - .64f, 16), 0);
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2((48 + Center + .64f) / 2, 24), new Vector2(48 - Center - .64f, 16), 0);
            map = MapCompiler.Build(source); Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map); traffic = new PassageCoordinator();
            first = new SquadMovement(nav, traffic, "first", new Vector3(Center, 12), "ground", Vector2.up);
            second = new SquadMovement(nav, traffic, "second", new Vector3(Center, 36), "ground", Vector2.down);
            first.PrepareNavigation(null); second.PrepareNavigation(null);
            Assert.That(first.Move(new Vector3(Center + 3, 40), "ground"), Is.True, first.LastReason);
            Assert.That(second.Move(new Vector3(Center - 3, 8), "ground"), Is.True, second.LastReason);
        }
        private void Step(bool reverse)
        {
            foreach (var unit in reverse ? new[] { second, first } : new[] { first, second }) unit.Advance(.05f);
            if (first.Mode != SquadMovementMode.Dead && second.Mode != SquadMovementMode.Dead &&
                (first.State.anchorSurfaceId == second.State.anchorSurfaceId || Mathf.Abs(first.State.anchorUVH.z - second.State.anchorUVH.z) <= .5f))
                Assert.That(Vector2.Distance(first.State.anchorUVH, second.State.anchorUVH), Is.GreaterThanOrEqualTo(1));
            foreach (var unit in new[] { first, second })
            {
                foreach (var member in unit.State.members.Where(m => m.localState != SquadStatus.Dead))
                {
                    Assert.That(Vector3.Distance(member.positionUVH, unit.State.anchorUVH + (Vector3)unit.Layout.Offset(member.slotIndex, unit.State.headingUV)), Is.LessThan(.00001f));
                    Assert.That(member.surfaceId, Is.EqualTo(unit.State.anchorSurfaceId));
                }
            }
        }
        private void Finish(bool reverse)
        {
            for (int i = 0; i < 1000 && (!first.Arrived || !second.Arrived); i++) Step(reverse);
            Assert.That(first.Arrived && second.Arrived, Is.True, first.LastReason + "/" + second.LastReason);
        }
        [TestCase(false)] [TestCase(true)]
        public void OpposingRegimentsWaitBeforeEnteringAndBothReachTheirDestinations(bool reverse)
        {
            var initial = second.State.anchorUVH;
            long queries = nav.TotalPathQueryCount;
            for (int i = 0; i < 40; i++) Step(reverse);
            Assert.That(second.State.anchorUVH, Is.EqualTo(initial));
            Assert.That(second.LastReason, Is.EqualTo("REGIMENT_TRAFFIC_WAIT"));
            Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            Finish(reverse);
            Assert.That(first.State.anchorUVH, Is.EqualTo(new Vector3(Center + 3, 40)));
            Assert.That(second.State.anchorUVH, Is.EqualTo(new Vector3(Center - 3, 8)));
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(2));
        }
        [TestCase(false)] [TestCase(true)]
        public void WaitingStopWithdrawsIntentAndPartialCasualtyKeepsOneBody(bool reverse)
        {
            Step(reverse); var stopped = second.State.anchorUVH; Assert.That(second.Stop(), Is.True);
            var member = first.State.members[0]; var death = member.positionUVH; first.RemoveMember(member.memberId);
            for (int i = 0; i < 600 && !first.Arrived; i++)
            {
                Step(reverse); Assert.That(second.State.anchorUVH, Is.EqualTo(stopped)); Assert.That(member.positionUVH, Is.EqualTo(death));
            }
            Assert.That(first.Arrived, Is.True, first.LastReason);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(2));
            Assert.That(second.Move(new Vector3(Center - 3, 8), "ground"), Is.True);
            Finish(reverse);
        }
        [TestCase(false)] [TestCase(true)]
        public void StoppedOccupantCanRedirectOutBeforeQueuedOppositeRegiment(bool reverse)
        {
            for (int i = 0; i < 200 && first.State.anchorUVH.y < 24; i++) Step(reverse);
            Assert.That(first.Stop(), Is.True); var stopped = first.State.anchorUVH;
            var waiting = second.State.anchorUVH; long queries = nav.TotalPathQueryCount;
            for (int i = 0; i < 20; i++) { Step(reverse); Assert.That(first.State.anchorUVH, Is.EqualTo(stopped)); Assert.That(second.State.anchorUVH, Is.EqualTo(waiting)); }
            Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            Assert.That(first.Move(new Vector3(Center, 12), "ground"), Is.True, first.LastReason);
            Finish(reverse);
            Assert.That(first.State.anchorUVH, Is.EqualTo(new Vector3(Center, 12)));
        }
        [TestCase(false)] [TestCase(true)]
        public void OwnerDeathRemovesReservationAndLetsWaitingRegimentPass(bool reverse)
        {
            for (int i = 0; i < 120; i++) Step(reverse);
            foreach (var member in first.State.members.ToArray()) first.RemoveMember(member.memberId);
            var deaths = first.State.members.Select(m => m.positionUVH).ToArray();
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
            Finish(reverse);
            Assert.That(first.State.members.Select(m => m.positionUVH), Is.EqualTo(deaths));
        }
        [TestCase(false)] [TestCase(true)]
        public void FollowingRegimentWaitsOutsideAndThenTraversesWithoutMemberQueues(bool reverse)
        {
            nav = new SurfaceNavigator(map); traffic = new PassageCoordinator();
            first = new SquadMovement(nav, traffic, "leader", new Vector3(Center, 12), "ground", Vector2.up);
            second = new SquadMovement(nav, traffic, "follower", new Vector3(Center, 9), "ground", Vector2.up);
            Assert.That(first.Move(new Vector3(Center + 3, 40), "ground"), Is.True);
            Assert.That(second.Move(new Vector3(Center - 3, 37), "ground"), Is.True, second.LastReason);
            var waiting = second.State.anchorUVH; long queries = nav.TotalPathQueryCount;
            for (int i = 0; i < 100; i++) { Step(reverse); Assert.That(second.State.anchorUVH, Is.EqualTo(waiting)); }
            Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            Finish(reverse);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(2));
        }
        [TestCase(false)] [TestCase(true)]
        public void GroundAndElevatedNarrowRoutesCanMoveConcurrently(bool reverse)
        {
            source.authoredSurfaces.Add(new NavigationSurface { surfaceId = "bridge", role = SurfaceRole.WallTop,
                heightModel = new HeightModel { baseHeight = 4 }, walkPolygonUV = MapCompiler.Rectangle(new Rect(Center - .64f, 14, 1.28f, 20)) });
            Object.DestroyImmediate(map); map = MapCompiler.Build(source); Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map); traffic = new PassageCoordinator();
            first = new SquadMovement(nav, traffic, "ground", new Vector3(Center, 12), "ground", Vector2.up);
            second = new SquadMovement(nav, traffic, "bridge", new Vector3(Center, 18, 4), "bridge", Vector2.up);
            Assert.That(first.Move(new Vector3(Center, 40), "ground"), Is.True);
            Assert.That(second.Move(new Vector3(Center, 30, 4), "bridge"), Is.True);
            for (int i = 0; i < 20; i++) Step(reverse);
            Assert.That(first.State.anchorUVH.y, Is.GreaterThan(13));
            Assert.That(second.State.anchorUVH.y, Is.GreaterThan(19));
            Finish(reverse);
        }
        [TearDown]
        public void TearDown() { Object.DestroyImmediate(map); Object.DestroyImmediate(source); }
    }
}
