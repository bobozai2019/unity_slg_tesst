#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Sanguo.Tests
{
    public sealed class WorldTroopsTests : IsolatedCityFixture
    {
        private InputSettings original;
        private Touchscreen touch;
        private Mouse mouse;
        private WorldTroops field;
        private Camera view;
        private TextAsset obstacleSites;
        private TextAsset localFrontier;

        private void InjectObstacle(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "FourBiomesWorld") return;
            var samples = new string((char)23, 528 * 960).ToCharArray();
            // A single steep sample at world (327,471), local (32,26).
            samples[475 * 528 + 262] = (char)40;
            obstacleSites = new TextAsset(new string(samples));
            var playerCity=Object.FindAnyObjectByType<PlayerCity>();
            playerCity.UseFixtureTerrain=true;
            // The custom obstacle fixture compiles just a 64 x 64 window.
            localFrontier = new TextAsset(JsonUtility.ToJson(new Sanguo.Data.SystemCityPlan()));
            playerCity.frontier = localFrontier;
            playerCity.sites=obstacleSites;
        }


        [UnitySetUp]
        public IEnumerator Load()
        {
            original = InputSystem.settings;
            var settings = Object.Instantiate(original);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = settings;
            if (TestContext.CurrentContext.Test.MethodName == nameof(InvalidObstacleAndPinchCancelThenMapStillPans))
                SceneManager.sceneLoaded += InjectObstacle;
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            field = Object.FindAnyObjectByType<WorldTroops>();
            Assert.IsNotNull(field);
            view = field.GetComponent<Camera>();
            view.aspect = 9f / 16;
            var world = field.GetComponent<BiomeWorldStreaming>();
            float timeout = Time.realtimeSinceStartup + 12;
            while (world.InFlight && Time.realtimeSinceStartup < timeout) yield return null;
            Assert.IsFalse(world.InFlight);
            Assert.AreEqual(7, field.Session.units.Length);
            touch = InputSystem.AddDevice<Touchscreen>();
            mouse = InputSystem.AddDevice<Mouse>();
            touch.MakeCurrent();
            mouse.MakeCurrent();
            yield return null;
        }

        [TearDown]
        public void Restore()
        {
            SceneManager.sceneLoaded -= InjectObstacle;
            if (localFrontier) Object.Destroy(localFrontier);
            if (obstacleSites) Object.Destroy(obstacleSites);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            if (touch != null) InputSystem.RemoveDevice(touch);
            var settings = InputSystem.settings;
            InputSystem.settings = original;
            Object.Destroy(settings);
        }

        private Vector2 Pixel(Vector3 p) => view.WorldToScreenPoint(field.WorldPoint(p));

        private void Finger(int id, Vector2 p, TouchPhase phase)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, position = p, phase = phase });
        }

        private void Pointer(Vector2 p, bool held)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(MouseButton.Left, held));
        }

        [UnityTest]
        public IEnumerator DragAttackAndMoveSecondIndependently()
        {
            var session = field.Session;
            var a = session.units[0];
            var b = session.units[1];
            var enemy = session.units[2];
            var bStart = b.position;
            var cameraStart = view.transform.position;
            Assert.AreEqual(36, a.count);
            Assert.AreEqual(36, b.count);
            Assert.AreEqual(18, enemy.count);
            var target = Pixel(enemy.position);
            Pointer(Pixel(a.position), true);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            Pointer(target, true);
            yield return null;
            yield return null;
            long queries = session.nav.TotalPathQueryCount;
            Pointer(target + Vector2.one, true);
            yield return null;
            yield return null;
            Assert.AreEqual(queries, session.nav.TotalPathQueryCount);
            yield return CaptureGameView("orders", "attack");
            Pointer(target, false);
            yield return null;
            yield return null;
            Assert.IsFalse(field.Dragging);
            Assert.IsFalse(a.motor.Arrived);
            Assert.AreEqual(bStart, b.position);
            Assert.AreEqual(cameraStart, view.transform.position);
            Vector2 goal = Pixel(b.position + Vector3.down * 5);
            Finger(1, Pixel(b.position), TouchPhase.Began);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            Finger(1, goal, TouchPhase.Moved);
            yield return null;
            yield return null;
            Finger(1, goal, TouchPhase.Ended);
            yield return null;
            yield return null;
            Assert.IsFalse(b.motor.Arrived);
            for (int i = 0; i < 150 && enemy.count == 18; i++) session.Step();
            Assert.Less(enemy.count, 18);
            Assert.Less(a.count, 36);
            Assert.AreEqual(2, a.action);
            Assert.Greater(Vector3.Distance(bStart, b.position), 3);
            Assert.AreEqual(36, b.count);
            for (int i = 0; i < 150; i++) session.Step();
            Assert.Zero(enemy.count);
            Assert.AreEqual(6, session.traffic.RegisteredBodyCount);
            Assert.AreEqual(0, a.action);
        }

        [UnityTest]
        public IEnumerator FirstCardLeftEdgeDragsFirstSquadWithoutRelocatingCity()
        {
            var city = field.GetComponent<PlayerCity>();
            var first = field.Session.units[0];
            var second = field.Session.units[1];
            Vector3 cityStart = city.Position;
            Vector3 secondStart = second.position;
            Rect card = WorldHudLayout.Current.TroopCard(0);
            var press = new Vector2(card.xMin + 1, Screen.height - card.center.y);
            var destination = new Vector3(32.5f, 32.5f);
            Vector2 target = Pixel(destination);
            Assert.IsTrue(city.HitsMarker(target));
            Assert.IsFalse(city.OverButton(press));

            Finger(1, press, TouchPhase.Began);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            Assert.IsTrue(city.HitsMarker(target), "The marker is disabled during relocation");
            Finger(1, target, TouchPhase.Moved);
            yield return null;
            yield return null;
            yield return CaptureGameView("hud", "first-card");
            Finger(1, target, TouchPhase.Ended);
            yield return null;
            yield return null;

            Assert.IsFalse(field.Dragging);
            Assert.AreEqual(destination, first.destination);
            Assert.IsFalse(first.motor.Arrived);
            Assert.AreEqual(secondStart, second.position);
            Assert.AreEqual(cityStart, city.Position);
            Assert.IsTrue(city.HitsMarker(target));
            yield return CaptureGameView("hud", "released");
        }

        [UnityTest]
        public IEnumerator SecondCardDragsOnlySecondSquad()
        {
            var session = field.Session;
            var a = session.units[0];
            var b = session.units[1];
            Vector3 start = a.position;
            float scale = WorldHudLayout.Current.Scale;
            Vector2 card = new Vector2(Screen.safeArea.xMax - 45 * scale, Screen.safeArea.yMin + 37 * scale);
            Vector2 goal = Pixel(b.position + Vector3.down * 5);
            Pointer(card, true);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            Pointer(goal, true);
            yield return null;
            yield return null;
            Pointer(goal, false);
            yield return null;
            yield return null;
            Assert.IsFalse(field.Dragging);
            Assert.IsFalse(b.motor.Arrived);
            Assert.AreEqual(start, a.position);
            Assert.IsTrue(a.motor.Arrived);
        }

        [UnityTest]
        public IEnumerator DragOntoCityMovesSquadAndTapReturnsHome()
        {
            var session = field.Session;
            var unit = session.units[0];
            var city = field.GetComponent<PlayerCity>();
            var center = new Vector3(32.5f, 32.5f);
            var target = Pixel(center);
            Assert.IsTrue(city.HitsMarker(target));
            Pointer(Pixel(unit.position), true);
            yield return null;
            yield return null;
            Pointer(target, true);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            yield return CaptureGameView("passage", "center");
            Pointer(target, false);
            yield return null;
            yield return null;
            Assert.AreEqual(center, unit.destination);
            Assert.IsFalse(unit.motor.Arrived);
            Assert.IsFalse(city.Inside);
            for (int i = 0; i < 160 && !unit.motor.Arrived; i++) session.Step();
            Assert.AreEqual(center, unit.position);
            Pointer(target, true);
            yield return null;
            yield return null;
            Pointer(target, false);
            yield return null;
            yield return null;
            var world = field.GetComponent<BiomeWorldStreaming>();
            float end = Time.realtimeSinceStartup + 8;
            while (world.InFlight && Time.realtimeSinceStartup < end) yield return null;
            yield return null;
            Assert.IsTrue(city.Inside);
            Assert.AreSame(session, field.Session);
        }

        [UnityTest]
        public IEnumerator InvalidObstacleAndPinchCancelThenMapStillPans()
        {
            var session = field.Session;
            var a = session.units[0];
            var start = a.position;
            Vector2 p = Pixel(start);
            Pointer(p, true);
            yield return null;
            yield return null;
            var solid = new Vector3(32.5f, 26.5f);
            Assert.IsFalse(session.nav.IsWalkable(solid, "ground"));
            Pointer(Pixel(solid), true);
            yield return null;
            yield return null;
            yield return CaptureGameView("orders", "blocked");
            Pointer(Pixel(solid), false);
            yield return null;
            yield return null;
            Assert.IsTrue(a.motor.Arrived);
            Finger(1, p, TouchPhase.Began);
            yield return null;
            yield return null;
            Assert.IsTrue(field.Dragging);
            // Cancel a visible preview, including the caption/route draw state.
            bool drawn = false;
            field.PreviewPainted = (position, accepted, reason) => drawn = true;
            Finger(1, Pixel(solid), TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.IsTrue(drawn);
            Finger(2, p + Vector2.right * 60, TouchPhase.Began);
            yield return null;
            yield return null;
            Assert.IsFalse(field.Dragging);
            drawn = false;
            yield return CaptureGameView("orders", "cancelled");
            Assert.IsFalse(drawn);
            field.PreviewPainted = null;
            Finger(1, p, TouchPhase.Ended);
            Finger(2, p + Vector2.right * 60, TouchPhase.Ended);
            yield return null;
            yield return null;
            Assert.AreEqual(start, a.position);
            var cameraStart = view.transform.position;
            Vector2 blank = view.ViewportToScreenPoint(new Vector3(.5f, .86f));
            Pointer(blank, true);
            yield return null;
            yield return null;
            Pointer(blank + Vector2.down * 60, true);
            yield return null;
            yield return null;
            Pointer(blank + Vector2.down * 60, false);
            yield return null;
            Assert.AreNotEqual(cameraStart, view.transform.position);
        }
    }
}
#endif
