using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Tests
{
    public class SurfaceNavigationTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "navigation-fixture";
            source.chunkSizeUV = 8;
            MapEditing.AddChunk(source, Vector2Int.zero);
        }

        [TearDown]
        public void TearDown()
        {
            if (map != null)
                Object.DestroyImmediate(map);
            Object.DestroyImmediate(source);
        }

        private SurfaceNavigator Build(IEnumerable<NavigationAgentProfile> profiles = null)
        {
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            return new SurfaceNavigator(map, customProfiles: profiles);
        }

        private static PathResult Path(SurfaceNavigator nav, Vector3 start, Vector3 goal, string from = "ground", string to = "ground") => nav.FindPath(start, from, goal, to, "infantry", nav.NavRevision);
        [Test]
        public void RepeatedSearchDoesNotMutateEarlierPathResults()
        {
            var nav = Build();
            var first = Path(nav, new Vector3(1.5f, 1.5f), new Vector3(6.5f, 6.5f));
            string saved = JsonUtility.ToJson(first);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(Path(nav, new Vector3(6.5f, 1.5f), new Vector3(1.5f, 6.5f)).status, Is.EqualTo(PathStatus.Success));
                Assert.That(Path(nav, new Vector3(-1, -1), new Vector3(1.5f, 1.5f)).status, Is.Not.EqualTo(PathStatus.Success));
            }
            Assert.That(JsonUtility.ToJson(first), Is.EqualTo(saved));
            Assert.That(JsonUtility.ToJson(Path(nav, new Vector3(1.5f, 1.5f), new Vector3(6.5f, 6.5f))), Is.EqualTo(saved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReentrantSearchAndObserverFailureLeaveOuterAndLaterSearchesIndependent(bool throwAfterNested)
        {
            for (int y = 0; y < 8; y++) MapEditing.Paint(source, new Vector2Int(4, y), TerrainKind.Water, null);
            var root = Build();
            var nav = root.ForSquad("query-owner", new PassageCoordinator());
            var localStart = new Vector3(1.5f, 1.5f); var localGoal = new Vector3(2.5f, 6.5f);
            string expected = JsonUtility.ToJson(Path(nav, localStart, localGoal));
            int nested = 0;
            nav.QueryTimingObserver = (phase, _) =>
            {
                if (phase != "unity-navmesh-query" || nested != 0) return;
                nested++;
                Assert.That(JsonUtility.ToJson(Path(nav, localStart, localGoal)), Is.EqualTo(expected));
                if (throwAfterNested) throw new System.InvalidOperationException("observer-test");
            };
            if (throwAfterNested)
                Assert.Throws<System.InvalidOperationException>(() => Path(nav, localStart, new Vector3(6.5f, 6.5f)));
            else
                Assert.That(Path(nav, localStart, new Vector3(6.5f, 6.5f)).status, Is.EqualTo(PathStatus.UNREACHABLE));
            nav.QueryTimingObserver = null;
            Assert.That(nested, Is.EqualTo(1));
            Assert.That(JsonUtility.ToJson(Path(nav, localStart, localGoal)), Is.EqualTo(expected));
            Assert.That(Path(nav, localStart, new Vector3(6.5f, 6.5f)).status, Is.EqualTo(PathStatus.UNREACHABLE));
        }

        [Test]
        public void PathQueryGeometryReuseEndsBeforeNextUnscopedQuery()
        {
            var nav = Build();
            Vector3 start = new Vector3(1.5f, 1.5f), goal = new Vector3(6.5f, 6.5f);
            Assert.That(Path(nav, start, goal).status, Is.EqualTo(PathStatus.Success));
            Assert.That(nav.TotalGeometryCoreHits, Is.GreaterThan(0));
            // Endpoint checks must see fresh authored geometry even without a
            // revision change; a completed query cannot retain its answers.
            int cellIndex = map.terrainCells.FindIndex(x => x.coord == Vector2Int.one);
            TerrainCell cell = map.terrainCells[cellIndex];
            cell.terrain = TerrainKind.Water;
            map.terrainCells[cellIndex] = cell;
            Assert.That(Path(nav, start, goal).status, Is.EqualTo(PathStatus.BLOCKED));
        }

        [Test]
        public void PathQueryJoinsCallerGeometryScopeWithoutDisposingIt()
        {
            var nav = Build();
            using (var scope = nav.BeginGeometryQueries())
            {
                Assert.That(Path(nav, new Vector3(1.5f, 1.5f), new Vector3(6.5f, 6.5f)).status, Is.EqualTo(PathStatus.Success));
                long hits = scope.SweepHits;
                Assert.That(nav.CanSweep("ground", new Vector3(1.5f, 1.5f), new Vector3(6.5f, 6.5f)), Is.True);
                Assert.That(scope.SweepHits, Is.GreaterThan(hits));
                Assert.That(scope.StoredEntries, Is.GreaterThan(0));
            }
        }

        [Test]
        public void GeometryBatchMatchesUncachedQueriesWithMutableProfileAndReleasesOnDispose()
        {
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), new Vector2(2, 2), 0);
            var nav = Build();
            var reference = new NavigationDomain(map, nav.State);
            var profile = new NavigationAgentProfile
            {
                profileId = "same-id",
                radius = .18f
            };
            var random = new System.Random(8021);
            using (var scope = nav.BeginGeometryQueries())
            {
                Assert.That(nav.Domain.CanWalk("ground", new Vector2(1.5f, 1.5f), profile), Is.True);
                for (int i = 0; i < 1200; i++)
                {
                    var a = new Vector2((float)random.NextDouble() * 8, (float)random.NextDouble() * 8);
                    var b = i % 3 == 0 ? a : new Vector2((float)random.NextDouble() * 8, (float)random.NextDouble() * 8);
                    foreach (float radius in new[]
                    {
                        .18f,
                        .4f,
                        .8f
                    }

                    )
                    {
                        profile.radius = radius;
                        profile.movementMedium = i % 4 == 0 ? "water" : "land";
                        bool expected = reference.CanSweep("ground", a, b, profile);
                        Assert.That(nav.Domain.CanSweep("ground", a, b, profile), Is.EqualTo(expected));
                        Assert.That(nav.Domain.CanSweep("ground", a, b, profile), Is.EqualTo(expected));
                    }
                }

                Assert.That(scope.CoreHits, Is.GreaterThan(0));
                Assert.That(scope.SweepHits, Is.GreaterThan(0));
                Assert.That(scope.StoredEntries, Is.LessThanOrEqualTo(32768));
            }

            int cellIndex = map.terrainCells.FindIndex(x => x.coord == Vector2Int.one);
            TerrainCell cell = map.terrainCells[cellIndex];
            cell.terrain = TerrainKind.Water;
            map.terrainCells[cellIndex] = cell;
            profile.radius = .18f;
            profile.movementMedium = "land";
            Assert.That(nav.Domain.CanWalk("ground", new Vector2(1.5f, 1.5f), profile), Is.False);
            using (var next = nav.BeginGeometryQueries())
            {
                Assert.That(nav.Domain.CanWalk("ground", new Vector2(1.5f, 1.5f), profile), Is.False);
                Assert.That(next.SweepMisses, Is.EqualTo(1));
            }
        }

        [Test]
        public void GeometryBatchSeparatesGateChangesEvenWithoutRevisionAndReplacementObjects()
        {
            var gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(4, 4), new Vector2(4, 1.28f), 0);
            var nav = Build();
            string passage = gate.instanceId + ":passage";
            var point = new Vector2(4, 4);
            var profile = new NavigationAgentProfile
            {
                profileId = "infantry",
                radius = .18f
            };
            using (var scope = nav.BeginGeometryQueries())
            {
                Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.False);
                nav.State.gates[gate.instanceId].status = GateStatus.Open;
                Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.True);
                nav.State.gates[gate.instanceId] = new GateState
                {
                    gateId = gate.instanceId,
                    status = GateStatus.Closed
                };
                Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.False);
                nav.State.gates[gate.instanceId].status = GateStatus.Open;
                Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.True);
                Assert.That(scope.SweepMisses, Is.EqualTo(2));
                Assert.That(scope.SweepHits, Is.EqualTo(2));
            }
        }

        [Test]
        public void GeometryBatchNestingSharesResultsAndRejectsOutOfOrderDispose()
        {
            var nav = Build();
            var outer = nav.BeginGeometryQueries();
            Assert.That(nav.IsWalkable(new Vector3(2, 2), "ground"), Is.True);
            var inner = nav.BeginGeometryQueries();
            Assert.Throws<System.InvalidOperationException>(() => outer.Dispose());
            Assert.That(nav.IsWalkable(new Vector3(2, 2), "ground"), Is.True);
            inner.Dispose();
            Assert.That(outer.SweepHits, Is.EqualTo(1));
            outer.Dispose();
            outer.Dispose();
            Assert.That(nav.TotalGeometrySweepHits, Is.EqualTo(1));
            using (var next = nav.BeginGeometryQueries())
            {
                Assert.That(nav.IsWalkable(new Vector3(2, 2), "ground"), Is.True);
                Assert.That(next.SweepHits, Is.Zero);
                Assert.That(next.SweepMisses, Is.EqualTo(1));
            }
        }

        [TestCase(.18f)]
        [TestCase(.5f)]
        public void PortalSupportBatchMatchesFreshGeometryAcrossGateAndProfileChanges(float radius)
        {
            var gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(4, 4), new Vector2(4, 1.28f), 0);
            var nav = Build();
            var reference = new NavigationDomain(map, nav.State);
            string passage = gate.instanceId + ":passage";
            var connector = map.connectors.First(c => c.gateId == gate.instanceId);
            var point = (Vector2)connector.exitUVH + Vector2.up * .02f;
            var profile = new NavigationAgentProfile { profileId = "infantry", radius = radius };
            nav.State.gates[gate.instanceId].status = GateStatus.Open;
            using (nav.BeginGeometryQueries())
            {
                Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.True, "Portal support is needed near the passage edge");
                foreach (var status in new[] { GateStatus.Open, GateStatus.Closed, GateStatus.Open, GateStatus.Destroyed })
                {
                    nav.State.gates[gate.instanceId] = new GateState { gateId = gate.instanceId, status = status };
                    foreach (var id in new[] { "infantry", "denied-profile" })
                        foreach (var medium in new[] { "land", "water" })
                            foreach (float footprint in new[] { radius, 3f })
                            {
                                profile.profileId = id;
                                profile.movementMedium = medium;
                                profile.radius = footprint;
                                for (int i = 0; i < 12; i++)
                                {
                                    var from = point + Vector2.right * ((i - 6) * .05f);
                                    var to = from + Vector2.up * .02f;
                                    Assert.That(nav.Domain.CanSweep(passage, from, to, profile),
                                        Is.EqualTo(reference.CanSweep(passage, from, to, profile)));
                                }
                            }
                }
            }
            // No portal geometry survives the transaction. An authored width
            // edit must be visible to the next uncached query, without a bake.
            profile.profileId = "infantry";
            profile.movementMedium = "land";
            profile.radius = radius;
            connector.width = 0;
            Assert.That(nav.Domain.CanWalk(passage, point, profile), Is.False);
        }

        [TestCase(false, 4.4f, false)]
        [TestCase(false, 4.6f, true)]
        [TestCase(true, 7.6f, true)]
        [TestCase(true, 8.4f, false)]
        public void PortalFootprintKeepsWaterAndMissingChunkBoundaries(bool missingChunk, float u, bool expected)
        {
            ModuleInstance gate;
            Vector2 point;
            if (missingChunk)
            {
                MapEditing.AddChunk(source, new Vector2Int(1, 0));
                MapEditing.AddChunk(source, new Vector2Int(0, 1));
                gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(8, 7), new Vector2(4, 1.28f), 0);
                point = new Vector2(u, 7.62f);
            }
            else
            {
                MapEditing.Paint(source, new Vector2Int(3, 3), TerrainKind.Water, null);
                gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(4, 4), new Vector2(4, 1.28f), 0);
                point = new Vector2(u, 3.38f);
            }
            var nav = Build();
            nav.State.gates[gate.instanceId].status = GateStatus.Open;
            var profile = new NavigationAgentProfile { profileId = "infantry", radius = .5f };
            using (nav.BeginGeometryQueries())
                Assert.That(nav.Domain.CanWalk(gate.instanceId + ":passage", point, profile), Is.EqualTo(expected));
        }

        [Test]
        public void RockDetour_UsesFootprintSafeSegmentsNotStraightThroughObstacle()
        {
            var rock = MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), new Vector2(2, 2), 0);
            var nav = Build();
            PathResult path = Path(nav, new Vector3(1, 4, 0), new Vector3(7, 4, 0));
            Assert.That(path.status, Is.EqualTo(PathStatus.Success));
            Assert.That(path.waypoints.Any(x => Mathf.Abs(x.uvh.y - 4) > 1.18f), Is.True);
            var polygon = MapCompiler.Rectangle(MapCompiler.Bounds(rock));
            for (int i = 1; i < path.waypoints.Count; i++)
                Assert.That(NavGeometry.CapsuleIntersectsPolygon(path.waypoints[i - 1].uvh, path.waypoints[i].uvh, 0.18f, polygon), Is.False);
        }

        [Test]
        public void DiagonalNearRockCorner_RejectsSweptFootprintEvenWhenBothEndsAreLegal()
        {
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 4), new Vector2(2, 2), 0);
            var nav = Build();
            Vector3 a = new Vector3(2.7f, 3.2f, 0), b = new Vector3(3.2f, 2.7f, 0);
            Assert.That(nav.IsWalkable(a, "ground"), Is.True);
            Assert.That(nav.IsWalkable(b, "ground"), Is.True);
            Assert.That(nav.CanSweep("ground", a, b), Is.False);
        }

        [Test]
        public void ProjectedOverlap_DoesNotConnectGroundToWallWithoutStairs()
        {
            MapEditing.AddChunk(source, new Vector2Int(1, 1));
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(4, 4), new Vector2(4, 1), 0);
            var nav = Build();
            var top = map.surfaces.Single(x => x.role == SurfaceRole.WallTop);
            float shift = MapCompiler.WallHeight * Mathf.Sqrt(1.5f);
            var ground = new Vector3(4 + shift, 4 + shift, 0);
            Assert.That(Path(nav, ground, new Vector3(4, 4, MapCompiler.WallHeight), "ground", top.surfaceId).status, Is.EqualTo(PathStatus.UNREACHABLE));
            Assert.That(Path(nav, ground, new Vector3(4, 4, MapCompiler.WallHeight)).status, Is.EqualTo(PathStatus.INVALID_SURFACE));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GroundStairWallRoute_IsBidirectionalAndHasContinuousHeight(bool reverse)
        {
            var stair = MapEditing.PlaceModule(source, ModuleKind.Stair, new Vector2(3.5f, 4), new Vector2(3, 1), 0);
            var wall = MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(6.5f, 4), new Vector2(3, 1), 0);
            var nav = Build();
            var a = new Vector3(1, 4, 0);
            var b = new Vector3(6.5f, 4, MapCompiler.WallHeight);
            PathResult result = reverse ? Path(nav, b, a, wall.instanceId + ":top", "ground") : Path(nav, a, b, "ground", wall.instanceId + ":top");
            Assert.That(result.status, Is.EqualTo(PathStatus.Success), result.reason);
            Assert.That(result.waypoints.Any(x => x.surfaceId == stair.instanceId + ":stair"), Is.True);
            foreach (PathWaypoint point in result.waypoints.Where(x => x.surfaceId == stair.instanceId + ":stair"))
                Assert.That(point.uvh.z, Is.EqualTo((point.uvh.x - 2) * MapCompiler.WallHeight / 3f).Within(0.0001f));
            for (int i = 1; i < result.waypoints.Count; i++)
                if (result.waypoints[i].surfaceId != result.waypoints[i - 1].surfaceId)
                {
                    Assert.That(result.waypoints[i].connectorId, Is.Not.Null);
                    Assert.That(Vector3.Distance(result.waypoints[i].uvh, result.waypoints[i - 1].uvh), Is.LessThan(0.001f));
                }
        }

        private ModuleInstance BarrierGate()
        {
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(1.5f, 4), new Vector2(3, 1), 0);
            var gate = MapEditing.PlaceModule(source, ModuleKind.Gate, new Vector2(4, 4), new Vector2(2, 1), 0);
            MapEditing.PlaceModule(source, ModuleKind.Wall, new Vector2(6.5f, 4), new Vector2(3, 1), 0);
            return gate;
        }

        [Test]
        public void GateClosedOpenDestroyed_ChangesGroundRouteButNotWallTopConnectivity()
        {
            ModuleInstance gate = BarrierGate();
            var nav = Build();
            Assert.That(Path(nav, new Vector3(4, 2, 0), new Vector3(4, 6, 0)).status, Is.EqualTo(PathStatus.UNREACHABLE));
            var tops = map.surfaces.Where(x => x.role == SurfaceRole.WallTop).ToArray();
            Assert.That(Path(nav, new Vector3(1.5f, 4, MapCompiler.WallHeight), new Vector3(6.5f, 4, MapCompiler.WallHeight), tops[0].surfaceId, tops[2].surfaceId).status, Is.EqualTo(PathStatus.Success));
            int oldRevision = nav.NavRevision;
            Assert.That(nav.RequestGateStatus(gate.instanceId, GateStatus.Open), Is.True);
            Assert.That(nav.FindPath(new Vector3(4, 2, 0), "ground", new Vector3(4, 6, 0), "ground", "infantry", oldRevision).status, Is.EqualTo(PathStatus.STALE_NAV));
            PathResult path = Path(nav, new Vector3(4, 2, 0), new Vector3(4, 6, 0));
            Assert.That(path.status, Is.EqualTo(PathStatus.Success), path.reason);
            Assert.That(path.waypoints.Any(x => x.surfaceId == gate.instanceId + ":passage"), Is.True);
            nav.RequestGateStatus(gate.instanceId, GateStatus.Destroyed);
            Assert.That(Path(nav, new Vector3(4, 2, 0), new Vector3(4, 6, 0)).status, Is.EqualTo(PathStatus.Success));
            Assert.That(nav.RequestGateStatus(gate.instanceId, GateStatus.Closed), Is.False);
        }

        [Test]
        public void OccupiedGate_DefersClosingAndDeadMemberReleasesIt()
        {
            ModuleInstance gate = BarrierGate();
            var nav = Build();
            nav.RequestGateStatus(gate.instanceId, GateStatus.Open);
            var squad = new SquadState
            {
                squadId = "one",
                agentProfileId = "infantry",
                hp = 100
            };
            squad.members.Add(new MemberState { memberId = "member", positionUVH = new Vector3(4, 4, 0), surfaceId = gate.instanceId + ":passage" });
            nav.State.squads.Add(squad.squadId, squad);
            Assert.That(nav.RequestGateStatus(gate.instanceId, GateStatus.Closed), Is.False);
            Assert.That(nav.State.gates[gate.instanceId].pendingClose, Is.True);
            Assert.That(nav.State.gates[gate.instanceId].status, Is.EqualTo(GateStatus.Open));
            squad.members[0].localState = SquadStatus.Dead;
            nav.UpdatePendingGates();
            Assert.That(nav.State.gates[gate.instanceId].status, Is.EqualTo(GateStatus.Closed));
        }

        [Test]
        public void OccupantOnWallTop_DoesNotPreventGroundGateClosing()
        {
            ModuleInstance gate = BarrierGate();
            var nav = Build();
            nav.RequestGateStatus(gate.instanceId, GateStatus.Open);
            nav.State.squads.Add("guard", new SquadState { squadId = "guard", hp = 100, anchorUVH = new Vector3(4, 4, MapCompiler.WallHeight), anchorSurfaceId = gate.instanceId + ":top" });
            Assert.That(nav.RequestGateStatus(gate.instanceId, GateStatus.Closed), Is.True);
        }

        private void Rooms(float width = 1, bool bidirectional = true)
        {
            source.authoredSurfaces.Add(new NavigationSurface { surfaceId = "A", role = SurfaceRole.GatePassage, walkPolygonUV = MapCompiler.Rectangle(new Rect(1, 1, 2, 2)), heightModel = new HeightModel { baseHeight = 1 } });
            source.authoredSurfaces.Add(new NavigationSurface { surfaceId = "B", role = SurfaceRole.GatePassage, walkPolygonUV = MapCompiler.Rectangle(new Rect(3, 1, 2, 2)), heightModel = new HeightModel { baseHeight = 1 } });
            source.authoredConnectors.Add(new ConnectorDefinition { connectorId = "A-B", fromSurfaceId = "A", toSurfaceId = "B", entryUVH = new Vector3(3, 2, 1), exitUVH = new Vector3(3, 2, 1), width = width, bidirectional = bidirectional });
        }

        [Test]
        public void PortalJointFootprint_PassesOpeningWithoutShrinkingEachRoomClosed()
        {
            Rooms(0.4f);
            var nav = Build();
            Assert.That(Path(nav, new Vector3(2, 2, 1), new Vector3(4, 2, 1), "A", "B").status, Is.EqualTo(PathStatus.Success));
        }

        [Test]
        public void PortalTooNarrowAndUnknownProfile_AreRejected()
        {
            Rooms(0.3f);
            var nav = Build();
            Assert.That(Path(nav, new Vector3(2, 2, 1), new Vector3(4, 2, 1), "A", "B").status, Is.EqualTo(PathStatus.UNREACHABLE));
            Assert.That(nav.FindPath(new Vector3(2, 2, 1), "A", new Vector3(4, 2, 1), "B", "unknown", nav.NavRevision).status, Is.EqualTo(PathStatus.PROFILE_DENIED));
        }

        [Test]
        public void DirectedPortal_ProvidesSupportButDoesNotGrantReverseTravel()
        {
            Rooms(bidirectional: false);
            var nav = Build();
            Assert.That(Path(nav, new Vector3(2, 2, 1), new Vector3(4, 2, 1), "A", "B").status, Is.EqualTo(PathStatus.Success));
            Assert.That(Path(nav, new Vector3(4, 2, 1), new Vector3(2, 2, 1), "B", "A").status, Is.EqualTo(PathStatus.UNREACHABLE));
        }

        [Test]
        public void MissingDiagonalChunks_DoNotAllowCornerTeleport()
        {
            MapEditing.AddChunk(source, new Vector2Int(1, 1));
            var nav = Build();
            Assert.That(Path(nav, new Vector3(7, 7, 0), new Vector3(9, 9, 0)).status, Is.EqualTo(PathStatus.UNREACHABLE));
        }

        [Test]
        public void NegativeChunkExpansion_HasContinuousCrossSeamRoute()
        {
            MapEditing.AddChunk(source, new Vector2Int(-1, 0));
            var nav = Build();
            Assert.That(Path(nav, new Vector3(-5, 2, 0), new Vector3(5, 2, 0)).status, Is.EqualTo(PathStatus.Success));
            Assert.That(nav.IsWalkable(new Vector3(0, 2, 0), "ground"), Is.True);
            Assert.That(Path(nav, new Vector3(-9, 2, 0), new Vector3(5, 2, 0)).status, Is.EqualTo(PathStatus.OUTSIDE_MAP));
        }

        [Test]
        public void RoadPaint_DoesNotMakeWaterWalkable()
        {
            for (int v = 0; v < 8; v++)
                MapEditing.Paint(source, new Vector2Int(4, v), TerrainKind.Water, RoadKind.Stone);
            var nav = Build();
            Assert.That(Path(nav, new Vector3(2, 4, 0), new Vector3(6, 4, 0)).status, Is.EqualTo(PathStatus.UNREACHABLE));
        }

        [Test]
        public void EditedSourceOrOldCompilerSnapshot_CannotStartNavigation()
        {
            var nav = Build();
            MapEditing.Paint(source, Vector2Int.one, TerrainKind.Water, null);
            Assert.Throws<System.InvalidOperationException>(() => SurfaceNavigator.FromSource(source, map));
            map.compilerVersion = MapCompiler.Version - 1;
            Assert.Throws<System.ArgumentException>(() => new SurfaceNavigator(map));
        }

        [Test]
        public void RoadCost_PrefersASafeCheaperRoadDetour()
        {
            MapEditing.FillRect(source, new Vector2Int(1, 3), new Vector2Int(6, 3), null, RoadKind.Stone);
            var nav = Build();
            PathResult result = Path(nav, new Vector3(1, 4.5f, 0), new Vector3(7, 4.5f, 0));
            Assert.That(result.status, Is.EqualTo(PathStatus.Success));
            float roadY = result.waypoints.Min(x => x.uvh.y);
            // Native area boundaries are quantized by the 5cm bake voxel. Compare
            // against the same geometry without the road, rather than grid-node centres.
            for (int cellIndex = 0; cellIndex < source.terrainCells.Count; cellIndex++)
            {
                TerrainCell cell = source.terrainCells[cellIndex];
                cell.road = RoadKind.None;
                source.terrainCells[cellIndex] = cell;
            }
            source.sourceRevision++;
            var plainMap = MapCompiler.Build(source);
            var plainNav = new SurfaceNavigator(plainMap);
            try
            {
                var plain = Path(plainNav, new Vector3(1, 4.5f), new Vector3(7, 4.5f));
                Assert.That(plain.status, Is.EqualTo(PathStatus.Success));
                Assert.That(roadY, Is.LessThan(plain.waypoints.Min(x => x.uvh.y) - .25f));
            }
            finally
            {
                nav.ReleaseNativeNavigation(); plainNav.ReleaseNativeNavigation();
                Object.DestroyImmediate(plainMap);
            }
        }

        [Test]
        public void RebuiltAssetObject_InvalidatesAnExistingNavigatorAndItsFollower()
        {
            var nav = Build();
            var start = new Vector3(1, 1, 0);
            var follower = new PathFollower(nav, "owner", "member", start, "ground");
            Assert.That(follower.Assign(Path(nav, start, new Vector3(7, 1, 0))), Is.True);
            MapEditing.PlaceModule(source, ModuleKind.Rock, new Vector2(4, 1), Vector2.one, 0);
            var rebuilt = MapCompiler.Build(source);
            try
            {
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(rebuilt), map);
                Assert.That(nav.HasCurrentDefinition, Is.False);
                Assert.That(Path(nav, start, new Vector3(7, 1, 0)).status, Is.EqualTo(PathStatus.STALE_NAV));
                follower.Advance(1);
                Assert.That(follower.Status, Is.EqualTo(PathExecutionStatus.NeedsReplan));
                Assert.That(follower.Member.positionUVH, Is.EqualTo(start));
            }
            finally
            {
                Object.DestroyImmediate(rebuilt);
            }
        }
    }
}
