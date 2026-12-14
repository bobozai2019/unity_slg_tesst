using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Navigation;
using Sanguo.Simulation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Tests
{
    public sealed class SquadRoutingTests
    {
        private MapAuthoring source;
        private MapDefinition map;
        private SurfaceNavigator nav;
        private PassageCoordinator traffic;
        [SetUp]
        public void SetUp()
        {
            source = ScriptableObject.CreateInstance<MapAuthoring>();
            source.mapId = "squad-routing";
            MapEditing.AddChunk(source, Vector2Int.zero);
            map = MapCompiler.Build(source);
            Assert.That(map.validationIssues, Is.Empty);
            nav = new SurfaceNavigator(map);
            traffic = new PassageCoordinator();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(map);
            Object.DestroyImmediate(source);
        }

        [Test]
        public void TrafficSweepMatchesFullBodyDistanceOracleAcrossCellsAndLevels()
        {
            var random = new System.Random(613);
            var bodies = new List<(Vector3 position, float radius)>();
            float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);
            for (int i = 0; i < 240; i++)
            {
                var position = new Vector3(Range(-12, 12), Range(-12, 12), (i % 3) * 2);
                float radius = Range(.1f, .8f);
                bodies.Add((position, radius));
                traffic.Register(new MemberState { memberId = "other:" + i, positionUVH = position }, radius, "other");
            }
            // Exact grid boundaries, zero-length sweeps and height transitions
            // supplement random short sweeps and the long-sweep fallback.
            bodies.Add((new Vector3(-2, 0, 0), .25f));
            traffic.Register(new MemberState { memberId = "boundary", positionUVH = new Vector3(-2, 0, 0) }, .25f, "other");
            var snapshot = traffic.CaptureOtherSquads("own");
            for (int sample = 0; sample < 1500; sample++)
            {
                var from = new Vector3(Range(-15, 15), Range(-15, 15), Range(0, 5));
                var to = sample % 5 == 0 ? new Vector3(Range(-15, 15), Range(-15, 15), Range(0, 5)) : from + new Vector3(Range(-2, 2), Range(-2, 2), Range(-1, 1));
                if (sample % 7 == 0)
                    to = from;
                if (sample % 11 == 0)
                    from = to = new Vector3(-2, 0, sample % 3);
                float radius = Range(.1f, 1.2f);
                Vector2 delta = (Vector2)to - (Vector2)from;
                bool clear = true;
                foreach (var body in bodies)
                {
                    float t = delta.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot((Vector2)body.position - (Vector2)from, delta) / delta.sqrMagnitude) : 0;
                    if (Mathf.Abs(body.position.z - Mathf.Lerp(from.z, to.z, t)) <= .5f && Vector2.Distance(body.position, (Vector2)from + delta * t) < radius + body.radius + .005f)
                    {
                        clear = false;
                        break;
                    }
                }
                Assert.That(snapshot.CanSweep(from, to, radius), Is.EqualTo(clear), "Sweep " + sample);
            }
        }

        [Test]
        public void RegimentPlansAroundStationaryRegimentWithoutMemberReplanning()
        {
            var moving = new SquadMovement(nav, traffic, "moving", new Vector3(4, 5), "ground", Vector2.right, new FormationLayout(1, 1, .64f));
            var parked = new SquadMovement(nav, traffic, "parked", new Vector3(8, 5), "ground", Vector2.up, new FormationLayout(3, 3, .64f));
            Assert.That(moving.Move(new Vector3(12, 5), "ground"), Is.True, moving.LastReason);
            long queries = nav.TotalPathQueryCount;
            for (int tick = 0; tick < 300 && !moving.Arrived; tick++)
            {
                moving.Advance(.05f);
                Assert.That(nav.TotalPathQueryCount, Is.EqualTo(queries));
                Assert.That(Vector2.Distance(moving.State.anchorUVH, parked.State.anchorUVH), Is.GreaterThanOrEqualTo(1f));
            }

            Assert.That(moving.Arrived, Is.True, moving.LastReason);
        }

        [Test]
        public void EachRegimentQueryUsesFreshImmutableTrafficSnapshot()
        {
            var own = new SquadMovement(nav, traffic, "own", new Vector3(4, 5), "ground", Vector2.right, new FormationLayout(1, 1, .64f));
            var other = new SquadMovement(nav, traffic, "other", new Vector3(8, 5), "ground", Vector2.up, new FormationLayout(1, 1, .64f));
            Vector3 goal = new Vector3(12, 5);
            var before = traffic.CaptureOtherSquads("own");
            Assert.That(before.CanSweep(own.State.anchorUVH, goal, .25f), Is.False);
            Assert.That(other.Move(new Vector3(8, 10), "ground"), Is.True, other.LastReason);
            for (int tick = 0; tick < 300 && !other.Arrived; tick++)
                other.Advance(.05f);
            Assert.That(other.Arrived, Is.True);
            Assert.That(traffic.CaptureOtherSquads("own").CanSweep(own.State.anchorUVH, goal, .25f), Is.True);
            Assert.That(before.CanSweep(own.State.anchorUVH, goal, .25f), Is.False, "Old planning snapshots must not change underneath a query");
        }

    }
}
