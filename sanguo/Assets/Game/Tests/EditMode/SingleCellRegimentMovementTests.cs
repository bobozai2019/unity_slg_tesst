using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class SingleCellRegimentMovementTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator traffic;
        private string gate;

        private void Build(bool withGate = false)
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "one-cell-regiments";
            for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                    MapEditing.AddChunk(source, new Vector2Int(x, y));
            if (withGate)
            {
                MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(10, 24), new Vector2(20, 1.28f), 0);
                gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(22, 24), new Vector2(4, 1.28f), 0).instanceId;
                MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(36, 24), new Vector2(24, 1.28f), 0);
            }
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            traffic = new PassageCoordinator();
            if (withGate)
                nav.RequestGateStatus(gate, GateStatus.Open);
        }

        private static void AssertRigid(SquadMovement unit)
        {
            foreach (var member in unit.State.members.Where(m => m.localState != SquadStatus.Dead))
            {
                var expected = unit.State.anchorUVH + (Vector3)unit.Layout.Offset(member.slotIndex, unit.State.headingUV);
                Assert.That(Vector3.Distance(member.positionUVH, expected), Is.LessThan(.00001f));
                Assert.That(member.surfaceId, Is.EqualTo(unit.State.anchorSurfaceId));
                Assert.That(member.headingUV, Is.EqualTo(unit.State.headingUV));
            }
        }

        [TestCase(1, 1)]
        [TestCase(36, 6)]
        [TestCase(256, 16)]
        public void OneBodyAndOneQueryMoveEveryLivingMemberTogether(int count, int columns)
        {
            Build();
            var unit = new SquadMovement(nav, traffic, "army", new Vector3(8, 8), "ground", Vector2.up,
                new FormationLayout(count, columns, .64f));
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
            Assert.That(unit.State.movementFootprintRadius, Is.EqualTo(.5f));
            long before = nav.TotalPathQueryCount;
            Assert.That(unit.Move(new Vector3(15, 16), "ground"), Is.True, unit.LastReason);
            Assert.That(nav.TotalPathQueryCount - before, Is.EqualTo(1));
            long queries = nav.TotalPathQueryCount;
            for (int tick = 0; tick < 400 && !unit.Arrived; tick++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
                Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            }
            Assert.That(unit.Arrived, Is.True, unit.LastReason);
            Assert.That(unit.State.anchorUVH, Is.EqualTo(new Vector3(15, 16)));
        }

        [Test]
        public void VisibleMembersCanOverlapWallsWhileBodyAnchorRemainsLegal()
        {
            Build(true);
            var unit = new SquadMovement(nav, traffic, "army", new Vector3(10, 22.8f), "ground", Vector2.up);
            Assert.That(unit.State.members.Any(m => !nav.IsWalkable(m.positionUVH, m.surfaceId)), Is.True);
            Assert.That(unit.Move(new Vector3(15, 22.8f), "ground"), Is.True, unit.LastReason);
            for (int i = 0; i < 150 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
            }
            Assert.That(unit.Arrived, Is.True);
        }

        [Test]
        public void EntireRegimentCrossesGateWithoutAnyMemberDispatch()
        {
            Build(true);
            var unit = new SquadMovement(nav, traffic, "army", new Vector3(22, 18), "ground", Vector2.up);
            Assert.That(unit.Move(new Vector3(22, 31), "ground"), Is.True, unit.LastReason);
            bool crossed = false;
            for (int i = 0; i < 500 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
                crossed |= unit.State.anchorSurfaceId == gate + ":passage";
            }
            Assert.That(crossed, Is.True);
            Assert.That(unit.Arrived, Is.True, unit.LastReason);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
            Assert.That(unit.State.formationId, Is.EqualTo("6x6"));
        }

        [Test]
        public void StopInsideGateKeepsOneBodyOccupiedAndRedirectsWithoutRegrouping()
        {
            Build(true);
            var unit = new SquadMovement(nav, traffic, "army", new Vector3(22, 18), "ground", Vector2.up);
            Assert.That(unit.Move(new Vector3(22, 31), "ground"), Is.True);
            for (int i = 0; i < 300 && unit.State.anchorSurfaceId != gate + ":passage"; i++)
                unit.Advance(.05f);
            Assert.That(unit.State.anchorSurfaceId, Is.EqualTo(gate + ":passage"));
            Assert.That(unit.Stop(), Is.True);
            var stopped = unit.State.anchorUVH;
            Assert.That(nav.RequestGateStatus(gate, GateStatus.Closed), Is.False);
            for (int i = 0; i < 20; i++)
            {
                unit.Advance(.05f);
                Assert.That(unit.State.anchorUVH, Is.EqualTo(stopped));
                AssertRigid(unit);
            }
            Assert.That(unit.Move(new Vector3(22, 31), "ground"), Is.True, unit.LastReason);
            for (int i = 0; i < 300 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                nav.UpdatePendingGates();
                AssertRigid(unit);
            }
            Assert.That(unit.Arrived, Is.True, unit.LastReason);
            nav.UpdatePendingGates();
            Assert.That(nav.State.gates[gate].status, Is.EqualTo(GateStatus.Closed));
        }

        [Test]
        public void CasualtyStaysAtDeathPositionWhileLivingMembersMoveTogether()
        {
            Build();
            var unit = new SquadMovement(nav, traffic, "army", new Vector3(8, 8), "ground", Vector2.up);
            var casualty = unit.State.members[0];
            var death = casualty.positionUVH;
            Assert.That(unit.RemoveMember(casualty.memberId), Is.True);
            Assert.That(unit.Move(new Vector3(8, 14), "ground"), Is.True);
            for (int i = 0; i < 200 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
                Assert.That(casualty.positionUVH, Is.EqualTo(death));
            }
            Assert.That(unit.Arrived, Is.True);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StairTraversalKeepsOneAnchorLayerAndAllowsImmediateStopAndRedirect(bool returnToGround)
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "one-cell-stairs";
            for (int x = 0; x < 3; x++)
                for (int y = 0; y < 3; y++)
                    MapEditing.AddChunk(source, new Vector2Int(x, y));
            var wall = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(24, 24), new Vector2(32, 1.28f), 0);
            MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(10, 21.36f), new Vector2(1.28f, 4), 1);
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            traffic = new PassageCoordinator();
            var unit = new SquadMovement(nav, traffic, "stairs", new Vector3(10, 14), "ground", Vector2.up);
            Assert.That(unit.Move(new Vector3(36, 24, 4), wall.instanceId + ":top"), Is.True, unit.LastReason);
            for (int i = 0; i < 400 && unit.State.anchorUVH.z < 1; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
            }
            Assert.That(unit.State.anchorUVH.z, Is.InRange(1f, 3.9f));
            Assert.That(unit.Stop(), Is.True);
            var stopped = unit.State.anchorUVH;
            unit.Advance(.5f);
            Assert.That(unit.State.anchorUVH, Is.EqualTo(stopped));
            var target = returnToGround ? new Vector3(10, 14) : new Vector3(36, 24, 4);
            Assert.That(unit.Move(target, returnToGround ? "ground" : wall.instanceId + ":top"), Is.True, unit.LastReason);
            long queries = nav.TotalPathQueryCount;
            for (int i = 0; i < 800 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
            }
            Assert.That(unit.Arrived, Is.True, unit.LastReason);
            Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
            Assert.That(unit.State.anchorUVH, Is.EqualTo(target));
            Assert.That(unit.State.members.All(m => string.IsNullOrEmpty(m.transitionConnectorId)), Is.True);
        }

        [Test]
        public void InvalidReplacementPreservesCurrentRouteAndValidReplacementIsImmediate()
        {
            Build(true);
            var unit = new SquadMovement(nav, traffic, "redirect", new Vector3(8, 8), "ground", Vector2.up);
            Assert.That(unit.Move(new Vector3(8, 16), "ground"), Is.True);
            unit.Advance(.5f);
            Assert.That(unit.Move(new Vector3(10, 24), "ground"), Is.False);
            var before = unit.State.anchorUVH;
            unit.Advance(.5f);
            Assert.That(unit.State.anchorUVH.y, Is.GreaterThan(before.y));
            Assert.That(unit.Move(new Vector3(15, 9), "ground"), Is.True);
            Assert.That(unit.Mode, Is.EqualTo(SquadMovementMode.Regiment));
            Assert.That(unit.CurrentRoute, Is.Not.Null);
            for (int i = 0; i < 200 && !unit.Arrived; i++)
            {
                unit.Advance(.05f);
                AssertRigid(unit);
            }
            Assert.That(unit.State.anchorUVH, Is.EqualTo(new Vector3(15, 9)));
        }

        [Test]
        public void TwoProxiesBlockBodiesButAllowVisibleFormationsToOverlap()
        {
            Build();
            var first = new SquadMovement(nav, traffic, "one", new Vector3(8, 8), "ground", Vector2.up);
            var second = new SquadMovement(nav, traffic, "two", new Vector3(10, 8), "ground", Vector2.up);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(2));
            Assert.That(first.State.members.Any(a => second.State.members.Any(b =>
                Vector2.Distance(a.positionUVH, b.positionUVH) < .4f)), Is.True);
            Assert.That(first.PreviewMove(second.State.anchorUVH, "ground").accepted, Is.False);
            Assert.That(first.Move(new Vector3(10, 14), "ground"), Is.True, first.LastReason);
            for (int i = 0; i < 300 && !first.Arrived; i++)
            {
                first.Advance(.05f);
                Assert.That(Vector2.Distance(first.State.anchorUVH, second.State.anchorUVH), Is.GreaterThanOrEqualTo(1f));
                AssertRigid(first);
            }
            Assert.That(first.Arrived, Is.True);
        }

        [Test]
        public void ClosingGateAdmitsOnlyOriginalOccupantAndDeathReleasesClosure()
        {
            Build(true);
            var occupant = new SquadMovement(nav, traffic, "occupant", new Vector3(22, 24), gate + ":passage", Vector2.up);
            var incoming = new SquadMovement(nav, traffic, "incoming", new Vector3(22, 18), "ground", Vector2.up);
            Assert.That(incoming.Move(new Vector3(22, 31), "ground"), Is.True);
            Assert.That(nav.RequestGateStatus(gate, GateStatus.Closed), Is.False);
            Assert.That(nav.State.gates[gate].closingOccupants, Is.EquivalentTo(new[] { "occupant" }));
            Assert.That(incoming.PreviewMove(new Vector3(22, 31), "ground").accepted, Is.False);
            Assert.That(nav.State.gates[gate].status, Is.EqualTo(GateStatus.Open));
            for (int i = 0; i < 100; i++)
            {
                incoming.Advance(.05f);
                Assert.That(incoming.State.anchorSurfaceId, Is.EqualTo("ground"));
                Assert.That(incoming.State.anchorUVH.y, Is.LessThan(22.86f));
            }
            foreach (var member in occupant.State.members.ToArray())
                occupant.RemoveMember(member.memberId);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
            nav.UpdatePendingGates();
            Assert.That(nav.State.gates[gate].status, Is.EqualTo(GateStatus.Closed));
            Assert.That(incoming.PreviewMove(new Vector3(22, 31), "ground").accepted, Is.False);
            Assert.That(nav.RequestGateStatus(gate, GateStatus.Destroyed), Is.True);
            Assert.That(incoming.Move(new Vector3(22, 31), "ground"), Is.True, incoming.LastReason);
            for (int i = 0; i < 300 && !incoming.Arrived; i++)
            {
                incoming.Advance(.05f);
                AssertRigid(incoming);
            }
            Assert.That(incoming.Arrived, Is.True, incoming.LastReason);
        }

        [Test]
        public void OverlappingProxySpawnRejectsAtomicallyWhileOverlappingVisualsAreAllowed()
        {
            Build();
            new SquadMovement(nav, traffic, "first", new Vector3(8, 8), "ground", Vector2.up);
            Assert.Throws<System.ArgumentException>(() => new SquadMovement(nav, traffic, "blocked",
                new Vector3(8.9f, 8), "ground", Vector2.up));
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(1));
            Assert.That(nav.State.squads.ContainsKey("blocked"), Is.False);
            new SquadMovement(nav, traffic, "allowed", new Vector3(9.1f, 8), "ground", Vector2.up);
            Assert.That(traffic.RegisteredBodyCount, Is.EqualTo(2));
        }

        [TearDown]
        public void Cleanup()
        {
            if (map != null) Object.DestroyImmediate(map);
            if (source != null) Object.DestroyImmediate(source);
        }
    }
}
