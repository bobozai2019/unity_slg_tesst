#if UNITY_EDITOR_WIN
using System.Collections;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexHomeScopeTests : LoadedCityFixture
    {
        private IEnumerator Arrive()
        {
            double end = Now + 6;
            while (world.InFlight && Now < end) yield return null;
            Assert.IsFalse(world.InFlight);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SameScreenFocusAndMask()
        {
            foreach (var focus in new[] { BiomeWorldStreaming.FocusTarget.SystemCity,
                BiomeWorldStreaming.FocusTarget.Empty, BiomeWorldStreaming.FocusTarget.Player })
            {
                world.FlyTo(city.Position + Vector3.right * .5f, CityZoomLens.Size(300), focus);
                yield return Arrive();
                foreach (float dxf in new[] { 300, 260, 245, 260, 280 })
                {
                    world.ZoomToDxf(dxf, Vector2.one * .5f, city.Position.y);
                    yield return null;
                    bool expected = focus == BiomeWorldStreaming.FocusTarget.Player && dxf <= 260 &&
                        (dxf == 245 || previous == 245);
                    Assert.AreEqual(expected, city.Inside, $"{focus} {dxf}");
                    Assert.AreEqual(expected, Shader.GetGlobalVector("_PlayerCitySite").z > 0);
                    previous = dxf;
                }
            }
            city.ReturnHome();
            yield return Arrive();
            var start = BuildingPoint();
            city.Tap(start);
            Assert.IsTrue(city.Drag(start, Destination()));
            city.GetComponent<AutumnFoothillsCamera>().SendMessage("OnApplicationFocus", false);
            city.Confirm();
            Assert.Zero(city.LayoutSnapshot.layoutRevision);
        }

        private float previous;
        private Transform Root => GameObject.Find("Player City 1").transform;
        private Vector2 BuildingPoint() => view.WorldToScreenPoint(Root.TransformPoint(city.LayoutSnapshot.buildings[7].Center));
        private Vector2 Destination() => view.WorldToScreenPoint(Root.TransformPoint(HexHomeLayout.Center(new LocalHex(new HexCoord(4, -4)))));
        private void MoveBuilding()
        {
            var start = BuildingPoint();
            city.Tap(start);
            Assert.IsTrue(city.Drag(start, Destination()));
            Assert.IsTrue(city.Valid);
            city.EndDrag();
            city.Confirm();
            Assert.AreEqual(1, city.LayoutSnapshot.layoutRevision);
        }

        [UnityTest]
        public IEnumerator SameTickMarch()
        {
            var session = troops.Session;
            var arena = troops.Arena;
            var unit = session.units[0];
            int tick = session.Tick;
            // (38,43) intersects the enlarged western stair. March through the gate to the court.
            var target = new Vector3(48.5f, 46);
            Assert.IsTrue(session.Order(0, target), unit.motor.LastReason);
            var destination = unit.destination;
            var origin = unit.position;
            var report = session.nav.LastBakeReport;
            int revision = session.nav.NavRevision;
            city.ReturnHome();
            yield return Arrive();
            MoveBuilding();
            Assert.IsTrue(city.PreviewUpgrade(false));
            city.Confirm();
            Assert.IsTrue(city.PreviewUpgrade(true));
            city.Cancel();
            world.FlyCity(city.Position, false);
            yield return Arrive();
            Assert.AreSame(session, troops.Session);
            Assert.AreSame(unit, session.units[0]);
            Assert.AreEqual(destination, unit.destination);
            Assert.AreNotEqual(origin, unit.position);
            Assert.AreSame(report, session.nav.LastBakeReport);
            Assert.AreEqual(revision, session.nav.NavRevision);
            int end = session.Tick;
            var position = unit.position;
            troops.enabled = false;
            using var control = LocalBattleSession.Deploy(arena);
            while (control.Tick < tick) control.Step();
            Assert.IsTrue(control.Order(0, target));
            while (control.Tick < end) control.Step();
            Assert.AreEqual(destination, control.units[0].destination);
            Assert.That(Vector3.Distance(position, control.units[0].position), Is.LessThan(.001f));
            Debug.Log($"tick={tick}..{end} order={destination} actual={position} control={control.units[0].position}");
        }
    }
}
#endif
