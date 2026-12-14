#if UNITY_EDITOR
using System.Collections;
using System.IO;
using NUnit.Framework;
using Sanguo.Data;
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
    public sealed class PlayerCityTests : IsolatedCityFixture
    {
        private const string Key = "FourBiomesWorld.city.v1";
        private const string Scene = "Assets/Game/Scenes/FourBiomesWorld.unity";
        private InputSettings settings;
        private Touchscreen touch;
        private Camera camera;
        private PlayerCity city;
        private BiomeWorldStreaming world;

        [UnitySetUp]
        public IEnumerator Open()
        {
            settings = InputSystem.settings;
            var test = Object.Instantiate(settings);
            test.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            test.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = test;
            yield return Load();
        }

        private IEnumerator Load()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(Scene,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            city = Object.FindAnyObjectByType<PlayerCity>();
            camera = city.GetComponent<Camera>();
            camera.aspect = 9f / 16;
            world = city.GetComponent<BiomeWorldStreaming>();
            for (int i = 0; i < 15; i++) yield return null;
        }

        [TearDown]
        public void Restore()
        {
            if (touch != null && touch.added) InputSystem.RemoveDevice(touch);
            var test = InputSystem.settings;
            InputSystem.settings = settings;
            Object.Destroy(test);
        }

        private void Capture(string name)
        {
            string folder = Output("city");
            if (!string.IsNullOrEmpty(folder))
                CameraEvidenceCapture.Save(camera, Path.Combine(folder, name + ".png"), 540, 960);
        }

        private IEnumerator Arrive()
        {
            float end = Time.realtimeSinceStartup + 8;
            while (world.InFlight && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsFalse(world.InFlight);
            yield return null;
        }

        private static float[] CityZoomTrace()
        {
            float[] stops = { CityZoomLens.Home, 90, 240, 290, 260, 230, 760, 1190, 1510, 5400, 450, 260, 242, 180 };
            const int framesPerLeg = 32;
            var values = new float[(stops.Length - 1) * framesPerLeg + 1];
            values[0] = stops[0];
            for (int leg = 1; leg < stops.Length; leg++)
                for (int frame = 1; frame <= framesPerLeg; frame++)
                    values[(leg - 1) * framesPerLeg + frame] =
                        Mathf.SmoothStep(stops[leg - 1], stops[leg], (float)frame / framesPerLeg);
            return values;
        }

        #if UNITY_EDITOR_WIN
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern System.IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint pid);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(System.IntPtr window);

        [UnityTest, Explicit("Run in a focused editor")]
        public IEnumerator ForegroundLensTrace()
        {
            string destination = Output("lens");
            Assert.IsFalse(Application.isBatchMode);
            var game = UnityEditor.EditorWindow.GetWindow(typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            using var editor = System.Diagnostics.Process.GetCurrentProcess();
            SetForegroundWindow(editor.MainWindowHandle);
            game.Focus();
            city.ReturnHome();
            yield return Arrive();
            var values = CityZoomTrace();
            var times = new double[values.Length];
            var focus = new bool[values.Length];
            var overview = new bool[values.Length];
            var tiles = new int[values.Length];
            uint pid = (uint)editor.Id;
            Debug.Log($"LensTrace {Screen.width}x{Screen.height} aspect={camera.aspect} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} target={Application.targetFrameRate} vsync={QualitySettings.vSyncCount} gpu={SystemInfo.graphicsDeviceName} runtime={typeof(PlayerCity).Module.ModuleVersionId} map={UnityEditor.AssetDatabase.GetAssetDependencyHash(Scene)}");
            float timeout = Time.realtimeSinceStartup + 25;
            int warmup = 0;
            while (warmup < 60 && Time.realtimeSinceStartup < timeout)
            {
                yield return null;
                GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
                warmup = active == pid && Application.isFocused && UnityEditor.EditorWindow.focusedWindow == game
                    && UnityEditorInternal.InternalEditorUtility.isApplicationActive ? warmup + 1 : 0;
            }
            Assert.AreEqual(60, warmup, "Foreground warmup interrupted");
            double previous = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < values.Length; i++)
            {
                world.ZoomToDxf(values[i], Vector2.one * .5f, city.Position.y);
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                times[i] = (now - previous) * 1000;
                previous = now;
                GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
                focus[i] = active == pid && Application.isFocused && UnityEditor.EditorWindow.focusedWindow == game
                    && UnityEditorInternal.InternalEditorUtility.isApplicationActive;
                overview[i] = world.ShowingOverview;
                tiles[i] = world.LoadedTiles;
            }
            using var log = new StreamWriter(Path.Combine(destination, "timing.csv"));
            log.WriteLine("frame,dxf,ms,focused,overview,tiles");
            for (int i = 0; i < values.Length; i++)
                log.WriteLine(System.FormattableString.Invariant($"{i},{values[i]},{times[i]},{focus[i]},{overview[i]},{tiles[i]}"));
            Assert.IsTrue(System.Array.TrueForAll(focus, active => active), "Focus was interrupted");
        }
        #endif

        [UnityTest]
        public IEnumerator ReplayCityZoom()
        {
            city.ReturnHome();
            yield return Arrive();
            string destination = Output("lens");
            int frame = 0;
            using var measurements = string.IsNullOrEmpty(destination) ? null :
                new StreamWriter(Path.Combine(destination, "camera.csv"));
            measurements?.WriteLine("frame,dxf,expectedSize,size,offsetPx,inside");
            using var movie = System.Environment.GetEnvironmentVariable("CITY_MOVIE") == "1" && destination != null
                ? File.Create(Path.Combine(destination, "zoom.mjpg")) : null;
            bool opened = true;
            foreach (float dxf in CityZoomTrace())
            {
                world.ZoomToDxf(dxf, Vector2.one * .5f, city.Position.y);
                yield return null;
                Vector3 point = camera.WorldToViewportPoint(city.Position);
                float offset = Vector2.Scale(new Vector2(point.x, point.y) - Vector2.one * .5f, new Vector2(540, 960)).magnitude;
                float expected = CityZoomLens.Size(dxf);
                measurements?.WriteLine(System.FormattableString.Invariant($"{frame},{dxf},{expected},{camera.orthographicSize},{offset},{city.Inside}"));
                string row = $"frame {frame}, DXF {dxf}";
                Assert.AreEqual(expected, camera.orthographicSize, .001f, row);
                Assert.Less(offset, 2, row);
                opened = opened ? dxf < CityZoomLens.Exit : dxf <= CityZoomLens.Inside;
                Assert.AreEqual(opened, city.Inside, row);
                if (movie != null)
                {
                    Texture2D image = CameraEvidenceCapture.Capture(camera, 540, 960);
                    byte[] jpeg = image.EncodeToJPG(94);
                    movie.Write(jpeg, 0, jpeg.Length);
                    Object.Destroy(image);
                }
                frame++;
            }
        }

        [UnityTest]
        public IEnumerator ThresholdsAndReversals()
        {
            city.ReturnHome();
            yield return Arrive();
            Transform root = GameObject.Find("Player City 1").transform;
            Transform hall = null;
            foreach (Transform child in root)
                if (child.name.EndsWith(" type 1")) hall = child;
            bool opened = true;
            foreach (float dxf in new[] { 300, 260, 245, 260, 280, CityZoomLens.Inside, CityZoomLens.Inside + .01f, CityZoomLens.Exit,  1000, 1000.01f, 3000, 3000.01f, 5200, CityZoomLens.Tactical, 5200, 3000, 1000, CityZoomLens.Inside })
            {
                world.ZoomToDxf(dxf, Vector2.one * .5f, city.Position.y);
                yield return null;
                opened = opened ? dxf < CityZoomLens.Exit : dxf <= CityZoomLens.Inside;
                Assert.AreEqual(opened, city.Inside);
                Assert.AreEqual(opened, root.Find("Fortifications").gameObject.activeInHierarchy);
                Assert.AreEqual(!opened, root.Find("World marker").gameObject.activeInHierarchy);
                Assert.AreEqual(opened, hall.gameObject.activeInHierarchy);
                if (dxf == CityZoomLens.Inside)
                {
                    city.Tap(camera.WorldToScreenPoint(root.TransformPoint(city.LayoutSnapshot.buildings[4].Center)));
                    Assert.AreEqual(4, city.Selected);
                }
                else if (!opened) Assert.AreEqual(-1, city.Selected);
            }
        }

        [UnityTest]
        public IEnumerator ZoomSelectMoveRelocateAndReload()
        {
            Capture("map");
            Vector3 original = city.Position;
            city.Tap(camera.WorldToScreenPoint(original));
            yield return Arrive();
            Assert.IsTrue(city.Inside);
            Assert.AreEqual(PlayerCity.HomeSize, camera.orthographicSize, .001f);
            Capture("home");
            world.FlyTo(city.Position, 2.4f);
            yield return Arrive();
            Capture("close");
            city.ReturnHome();
            yield return Arrive();
            Transform root = GameObject.Find("Player City 1").transform;
            Vector2 hall = camera.WorldToScreenPoint(root.TransformPoint(city.LayoutSnapshot.buildings[4].Center));
            city.Tap(hall);
            Assert.AreEqual(4, city.Selected);
            Vector3 occupied = root.TransformPoint(city.LayoutSnapshot.buildings[1].Center);
            city.Drag(hall, camera.WorldToScreenPoint(occupied));
            Assert.IsFalse(city.Valid);
            city.Confirm();
            Assert.IsFalse(CityStorage.Current.HasKey(Key));
            city.Cancel();
            Vector2 small = camera.WorldToScreenPoint(root.TransformPoint(city.LayoutSnapshot.buildings[7].Center));
            city.Tap(small);
            Assert.AreEqual(7, city.Selected);
            var requested = new LocalHex(new HexCoord(4, -4));
            city.Drag(small, camera.WorldToScreenPoint(root.TransformPoint(HexHomeLayout.Center(requested))));
            Assert.IsTrue(city.Valid);
            city.Confirm();
            yield return null;
            Capture("moved");
            yield return CaptureGameView("city", "moved");
            world.FlyTo(original, 9);
            yield return Arrive();
            Capture("transition");
            city.ReturnHome();
            yield return Arrive();
            float buttonScale = WorldHudLayout.Current.Scale;
            Assert.IsTrue(city.PressButton(Screen.safeArea.min + new Vector2(54, 36) * buttonScale));
            yield return Arrive();
            Assert.AreEqual(PlayerCity.TacticalSize, camera.orthographicSize, .001f);
            Assert.IsFalse(city.Inside);
            Assert.AreEqual(-1, city.Selected);
            float scale = WorldHudLayout.Current.Scale;
            Vector2 button = Screen.safeArea.min + new Vector2(155, 36) * scale;
            Assert.IsTrue(city.PressButton(button));
            city.PreviewSite(new Vector3(858, 0, 1440));
            Assert.IsFalse(city.Valid);
            city.Confirm();
            Assert.AreEqual(original, city.Position);
            city.PreviewSite(new Vector3(319, 0, 477));
            Assert.IsTrue(city.Valid);
            yield return null;
            Capture("placement");
            city.EndDrag();
            Assert.IsTrue(city.PressButton(button));
            yield return Load();
            Assert.AreEqual(319, city.Position.x);
            yield return Arrive();
            Capture("relocated");
            yield return CaptureGameView("city", "relocated");
            var units = city.GetComponent<WorldTroops>().Session.units;
            Debug.Log($"Relocation {city.Position} strengths={string.Join(",", System.Array.ConvertAll(units, u => u.count))}");
            var saved = city.LayoutSnapshot;
            Assert.AreEqual(2, saved.schemaVersion);
            Assert.IsFalse(CityStorage.Current.HasKey(Key));
            Assert.IsTrue(CityStorage.Current.HasKey(CitySaveStore.Prefix + "commit.B"));
            Assert.AreEqual(requested.cell, System.Array.Find(saved.buildings, b => b.id == 8).localHex.cell);
            Assert.AreEqual(26, saved.buildings.Length);
        }

        private void Finger(int id, Vector2 position, TouchPhase phase)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, position = position, phase = phase });
        }

        [UnityTest]
        public IEnumerator MarketAndGardenRespectWallAndCancelAtDetailZoom()
        {
            city.ReturnHome();
            yield return Arrive();
            var root = GameObject.Find("Player City 1").transform;
            Vector2 At(Vector3 local) => camera.WorldToScreenPoint(root.TransformPoint(local));
            var rules = new HexHomeLayout(JsonUtility.FromJson<PlayerCityLayout>(city.initial.text));
            var layout = city.LayoutSnapshot;
            foreach (int type in new[] { 30, 39 })
            {
                var legal = rules.NewBuilding(layout, type, default);
                Assert.IsTrue(city.BeginConstruction(type));
                Assert.IsTrue(city.Valid);
                city.Tap(At(legal.Center));
                Assert.IsTrue(city.Drag(At(legal.Center), At(layout.buildings[4].Center)));
                city.EndDrag();
                Assert.IsFalse(city.Valid);
                city.Tap(At(HexHomeLayout.Center(new LocalHex(new HexCoord(9, 0)))));
                Assert.IsFalse(city.Valid);
                city.Confirm();
                Assert.AreEqual(26, city.LayoutSnapshot.buildings.Length);
                city.Tap(At(legal.Center));
                Assert.IsTrue(city.Valid);
                world.ZoomToDxf(50, Vector2.one * .5f, city.Position.y);
                yield return null;
                if (type == 30) yield return CaptureGameView("construction", "market");
                city.Cancel();
                yield return null;
                Assert.AreEqual(-1, city.Selected);
                Assert.IsNull(root.Find($"Building {1000 + type} type {type}"));
                Assert.AreEqual(26, city.LayoutSnapshot.buildings.Length);
            }
            world.FlyCity(city.Position, false);
            yield return Arrive();
            Assert.IsFalse(city.Inside);
            world.FlyTo(city.Position, 8, BiomeWorldStreaming.FocusTarget.SystemCity);
            yield return Arrive();
            world.ZoomToDxf(30, Vector2.one * .5f, city.Position.y);
            Assert.AreEqual(CityZoomLens.Hard, world.CurrentDxf);
        }

        [UnityTest]
        public IEnumerator BuildDragSaveAndReopenTenTypes()
        {
            city.ReturnHome();
            yield return Arrive();
            touch = InputSystem.AddDevice<Touchscreen>();
            touch.MakeCurrent();
            var hud = WorldHudLayout.Current;
            Vector2 ScreenPoint(Rect r) => new(r.center.x, Screen.height - r.center.y);
            IEnumerator Press(Rect r)
            {
                Vector2 p = ScreenPoint(r);
                Assert.IsTrue(city.OverButton(p));
                Finger(1, p, TouchPhase.Began);
                yield return null;
                yield return null;
                Finger(1, p, TouchPhase.Ended);
                yield return null;
                yield return null;
            }
            var session = city.GetComponent<WorldTroops>().Session;
            var root = GameObject.Find("Player City 1").transform;
            Vector2 At(Vector3 local) => camera.WorldToScreenPoint(root.TransformPoint(local));
            yield return Press(hud.ManagementButton(3));
            Assert.IsTrue(city.CatalogOpen);
            yield return CaptureGameView("construction", "catalog");
            yield return Press(hud.BuildingCard(7));
            Assert.IsTrue(city.Constructing && city.Valid);
            Assert.AreEqual(26, city.LayoutSnapshot.buildings.Length);
            city.Tap(At(city.LayoutSnapshot.buildings[4].Center));
            Assert.IsFalse(city.Valid);
            city.Confirm();
            Assert.AreEqual(26, city.LayoutSnapshot.buildings.Length);
            yield return Press(hud.CityButton(0));
            Assert.IsFalse(city.Constructing);
            Assert.IsNull(root.Find("Building 1037 type 37"));
            yield return Press(hud.ManagementButton(3));
            yield return Press(hud.BuildingCard(7));
            InterruptNextWrite();
            yield return Press(hud.CityButton(1));
            Assert.IsTrue(city.Constructing);
            Assert.AreEqual(26, city.LayoutSnapshot.buildings.Length);
            yield return Press(hud.CityButton(1));
            var saved = city.LayoutSnapshot;
            Assert.AreEqual(27, saved.buildings.Length);
            Assert.AreEqual(37, saved.buildings[26].type);
            Assert.IsFalse(city.BeginConstruction(37));
            world.ZoomToDxf(50, Vector2.one * .5f, city.Position.y);
            yield return null;
            var start = At(saved.buildings[26].Center);
            var end = new LocalHex(new HexCoord(4, -4));
            var finish = At(HexHomeLayout.Center(end));
            Assert.Greater(Vector2.Distance(start, finish), 10);
            Finger(1, start, TouchPhase.Began);
            yield return null;
            yield return null;
            Finger(1, finish, TouchPhase.Moved);
            yield return null;
            yield return null;
            Finger(1, finish, TouchPhase.Ended);
            yield return null;
            yield return null;
            Assert.AreEqual(26, city.Selected);
            Assert.IsTrue(city.Valid);
            yield return Press(hud.CityButton(1));
            Assert.AreEqual(end.cell, city.LayoutSnapshot.buildings[26].localHex.cell);
            for (int type = 30; type < 40; type++)
            {
                if (type == 37) continue;
                Assert.IsTrue(city.BeginConstruction(type), type.ToString());
                Assert.IsTrue(city.Valid);
                city.Confirm();
            }
            yield return Arrive();
            Assert.AreSame(session, city.GetComponent<WorldTroops>().Session);
            Assert.AreEqual(36, city.LayoutSnapshot.buildings.Length);
            Assert.AreEqual(11, city.LayoutSnapshot.layoutRevision);
            Assert.IsTrue(city.PreviewUpgrade(false));
            city.Confirm();
            yield return Load();
            Assert.AreEqual(36, city.LayoutSnapshot.buildings.Length);
            Assert.AreEqual(end.cell, city.LayoutSnapshot.buildings[26].localHex.cell);
            Assert.AreEqual(2, city.LayoutSnapshot.level);
            city.ReturnHome();
            yield return Arrive();
            world.ZoomToDxf(CityZoomLens.DetailRest, Vector2.one * .5f, city.Position.y);
            yield return null;
            Assert.IsTrue(city.Inside);
            Assert.Less(camera.orthographicSize, 1);
            yield return CaptureGameView("construction", "close");
            Capture("detail");
            yield return Press(hud.ManagementButton(3));
            yield return CaptureGameView("construction", "built");
            yield return Press(hud.BuildingCard(7));
            Assert.AreEqual(26, city.Selected);
            Assert.IsFalse(city.Constructing);
        }

        private void Pair(Vector2 p, float span, TouchPhase phase)
        {
            Finger(1, p - Vector2.right * span, phase);
            Finger(2, p + Vector2.right * span, phase);
        }

        [UnityTest]
        public IEnumerator OffCenterPinchAndRebase()
        {
            touch = InputSystem.AddDevice<Touchscreen>();
            touch.MakeCurrent();
            city.ReturnHome();
            yield return Arrive();
            var errors = new System.Collections.Generic.List<float>();
            foreach (float x in new[] { .3f, .7f })
            foreach (float y in new[] { .3f, .7f })
            {
                Vector2 origin = camera.ViewportToScreenPoint(new Vector2(x, y));
                Ray ray = camera.ScreenPointToRay(origin);
                Vector3 fixedPoint = ray.GetPoint((city.Position.y - ray.origin.y) / ray.direction.y);
                Vector2 center = origin;
                Pair(center, 50, TouchPhase.Began);
                yield return null;
                yield return null;
                float start = world.CurrentDxf;
                Pair(center, 50.4f, TouchPhase.Moved);
                yield return null;
                Assert.AreEqual(start, world.CurrentDxf);
                for (int i = 1; i <= 24; i++)
                {
                    int k = i <= 12 ? i : 24 - i;
                    center = origin + new Vector2(k, k);
                    Pair(center, 50 + 2 * k, TouchPhase.Moved);
                    yield return null;
                    yield return null;
                    Vector2 viewport = camera.WorldToViewportPoint(fixedPoint);
                    Vector2 target = camera.ScreenToViewportPoint(center);
                    errors.Add(Vector2.Scale(viewport - target, new Vector2(540, 960)).magnitude);
                    Assert.AreEqual(start * 50 / (50 + 2 * k), world.CurrentDxf, .005f);
                }
                Finger(3, center, TouchPhase.Began);
                yield return null;
                Pair(center, 70, TouchPhase.Moved);
                yield return null;
                Finger(3, center, TouchPhase.Ended);
                yield return null;
                yield return null;
                Assert.AreEqual(start, world.CurrentDxf, .005f);
                Pair(center, 70, TouchPhase.Ended);
                yield return null;
                yield return null;
            }
            errors.Sort();
            Debug.Log($"Pinch 540x960 n={errors.Count} P95={errors[91]} max={errors[95]}");
            Assert.LessOrEqual(errors[91], 1);
            Assert.LessOrEqual(errors[95], 2);

            Vector2 button = Screen.safeArea.min + new Vector2(54, 36) * WorldHudLayout.Current.Scale;
            Finger(1, button, TouchPhase.Began);
            Finger(2, camera.pixelRect.center, TouchPhase.Began);
            yield return null;
            Finger(2, camera.pixelRect.center + Vector2.up * 50, TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.AreEqual(CityZoomLens.Home, world.CurrentDxf, .005f);
            Assert.IsFalse(world.InFlight);
            Finger(1, button, TouchPhase.Ended);
            Finger(2, camera.pixelRect.center + Vector2.up * 50, TouchPhase.Ended);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FlightSamplesUseElapsedDxf()
        {
            foreach (bool entering in new[] { true, false })
            {
                if (!entering) camera.transform.position += Vector3.right * 3;
                float start = world.CurrentDxf;
                float target = entering ? CityZoomLens.Home : CityZoomLens.Tactical;
                world.FlyCity(city.Position, entering);
                float elapsed = 0;
                while (world.InFlight && elapsed < 2)
                {
                    float step = Time.unscaledDeltaTime;
                    elapsed += step;
                    yield return null;
                    float t = Mathf.Clamp01(entering ? (elapsed - .4f) / .2f : elapsed / .3f);
                    float weight = t <= .7f ? t * t / .7f : .7f + Mathf.Sqrt(.3f * (t - .7f));
                    Assert.AreEqual(Mathf.Lerp(start, target, weight), world.CurrentDxf, .01f);
                    if (!world.InFlight)
                    {
                        Assert.AreEqual(entering ? .6f : .5f, elapsed, step + .001f);
                        Assert.Less(Vector2.Distance(camera.WorldToViewportPoint(city.Position), Vector2.one * .5f), .001f);
                        Debug.Log($"Flight entering={entering} elapsed={elapsed} step={step}");
                    }
                }
                Assert.IsFalse(world.InFlight);
                Assert.AreEqual(target, world.CurrentDxf, .001f);
            }
        }

        [UnityTest]
        public IEnumerator PinchUsesCurrentSpanAndSuppressesSingleFingerTap()
        {
            city.ReturnHome();
            yield return Arrive();
            touch = InputSystem.AddDevice<Touchscreen>();
            touch.MakeCurrent();
            Vector2 center = camera.pixelRect.center;
            Pair(center, 50, TouchPhase.Began);
            yield return null;
            yield return null;
            Pair(center, 60, TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.AreEqual(CityZoomLens.Home * 100f / 120f, world.CurrentDxf, .001f);
            Pair(center, 75, TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.AreEqual(CityZoomLens.Home * 100f / 150f, world.CurrentDxf, .001f);
            Finger(2, center + Vector2.right * 75, TouchPhase.Ended);
            yield return null;
            var position = camera.transform.position;
            Finger(1, center, TouchPhase.Moved);
            yield return null;
            yield return null;
            Finger(1, center, TouchPhase.Ended);
            yield return null;
            yield return null;
            Assert.AreEqual(position, camera.transform.position);
            Assert.AreEqual(-1, city.Selected);
        }

        [UnityTest]
        public IEnumerator WheelAndElasticRelease()
        {
            city.ReturnHome();
            yield return Arrive();
            world.RequestZoom(120, Vector2.one * .5f, city.Position.y);
            Assert.AreEqual(CityZoomLens.Home / 1.1f, world.CurrentDxf, .001f);
            touch = InputSystem.AddDevice<Touchscreen>();
            touch.MakeCurrent();
            Vector2 center = camera.pixelRect.center;
            Pair(center, 30, TouchPhase.Began);
            yield return null;
            yield return null;
            Pair(center, 150, TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.AreEqual(CityZoomLens.DetailHard, world.CurrentDxf);
            Pair(center, 150, TouchPhase.Ended);
            float elapsed = 0, delay = 0, longest = 0;
            for (int i = 0; i < 300 && world.CurrentDxf < CityZoomLens.DetailRest; i++)
            {
                yield return null;
                if (world.CurrentDxf == CityZoomLens.DetailHard) delay += Time.unscaledDeltaTime;
                else
                {
                    elapsed += Time.unscaledDeltaTime;
                    longest = Mathf.Max(longest, Time.unscaledDeltaTime);
                }
            }
            Assert.AreEqual(CityZoomLens.DetailRest, world.CurrentDxf);
            Assert.Less(camera.orthographicSize, 1f);
            Debug.Log($"Release delay={delay} rebound={elapsed} longestStep={longest}");
            Assert.AreEqual(.5f, elapsed, longest + .001f);
        }

        [UnityTest]
        public IEnumerator PinchAnchorAndInterrupt()
        {
            // The field camera frames the city on startup. Measure the gesture from a settled lens.
            yield return Arrive();
            touch = InputSystem.AddDevice<Touchscreen>();
            touch.MakeCurrent();
            Vector2 center = camera.WorldToScreenPoint(city.Position);
            float initial = world.CurrentDxf;
            Pair(center, 30, TouchPhase.Began);
            yield return null;
            yield return null;
            center += Vector2.up * 14;
            Pair(center, 60, TouchPhase.Moved);
            yield return null;
            yield return null;
            Assert.That(world.CurrentDxf, Is.EqualTo(initial / 2).Within(.02f));
            Assert.Less(Vector2.Distance(center, camera.WorldToScreenPoint(city.Position)), 2);
            Pair(center, 60, TouchPhase.Ended);
            yield return null;
            city.ReturnHome();
            yield return null;
            world.RequestZoom(-120, Vector2.one * .5f);
            Assert.IsFalse(world.InFlight);
            world.FlyTo(city.Position, 10000);
            yield return Arrive();
            Assert.Greater(camera.orthographicSize, 900);
            Capture("world");
            city.ReturnHome();
            yield return Arrive();
            Assert.IsTrue(city.Inside);
        }
    }
}
#endif
