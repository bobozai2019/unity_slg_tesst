#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class GMSystemTests : IsolatedCityFixture
    {
        private GMManager gm;
        private GMItem Item(string key) => gm.Items.Single(i => i.key == key);
        private bool Set(string key, string value) => gm.Execute(Item(key), value);
        private const string Scene = "Assets/Game/Scenes/FourBiomesWorld.unity";

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(Scene,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            gm = GMManager.Instance;
            Assert.IsTrue(gm);
            Assert.IsFalse(gm.Suppressed);
            gm.GetComponent<Camera>().aspect = 9f / 16;
        }

        [UnityTest]
        public IEnumerator TouchEntryAndWorldControls()
        {
            var original = InputSystem.settings;
            var settings = Object.Instantiate(original);
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = settings;
            var touch = InputSystem.AddDevice<Touchscreen>();
            try
            {
                touch.MakeCurrent();
                var world = gm.GetComponent<BiomeWorldStreaming>();
                for (int i = 0; i < 240 && world.InFlight; i++) yield return null;
                Assert.IsNotNull(gm.Reason(Item("battle.pause")));
                yield return CaptureGameView("gm", "entry");
                var center = gm.EntryRect.center;
                var pixel = new Vector2(center.x, Screen.height - center.y);
                void Finger(UnityEngine.InputSystem.TouchPhase phase) =>
                    InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, position = pixel, phase = phase });
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                yield return null;
                Assert.IsTrue(gm.Open);
                Assert.IsFalse(gm.GetComponent<WorldTroops>().Dragging);
                yield return CaptureGameView("gm", "drawer");
                var drawer = gm.DrawerRect;
                float scale = WorldHudLayout.Current.Scale;
                Vector2 At(float x, float y) => new(drawer.x + x * scale, Screen.height - drawer.y - y * scale);
                // Slide from the last visible tab to reach performance. A scroll must not zoom the world.
                float width = drawer.width / scale;
                var camera = gm.GetComponent<Camera>();
                float size = camera.orthographicSize;
                pixel = At(width - 35, 72);
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                pixel = At(42, 72);
                Finger(UnityEngine.InputSystem.TouchPhase.Moved);
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                yield return null;
                pixel = At(width - 35, 72);
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                yield return null;
                Assert.AreEqual("performance", typeof(GMManager).GetField("category",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(gm));
                Assert.AreEqual(size, camera.orthographicSize, .001f);
                pixel = new Vector2(drawer.xMax - 28 * scale, Screen.height - drawer.y - 26 * scale);
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.IsFalse(gm.Open);
                Assert.IsFalse(gm.GetComponent<WorldTroops>().Dragging);
                Assert.IsFalse(Set("map.locate","858,0"));
                Assert.IsTrue(Set("map.locate","660,480"), gm.Status);
                for (int i = 0; i < 360 && world.InFlight; i++) yield return null;
                Assert.That(world.Focus.x, Is.EqualTo(660).Within(10));
                Assert.That(world.Focus.z, Is.EqualTo(480).Within(10));
                Assert.IsTrue(Set("map.grid","true"));
                Assert.IsTrue(gm.Overlay("map.grid"));
                Assert.IsTrue(Set("map.grid","false"));
                Assert.IsFalse(Set("city.upgrade","3"));
                gm.Open = false;
            }
            finally
            {
                InputSystem.RemoveDevice(touch);
                InputSystem.settings = original;
                Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator NewModuleRegistersAndDisposesWithoutChangingBuiltInItems()
        {
            var sample = new GMItem { key = "example.add", module = "example", moduleName = "示例",
                id = "add", name = "累加", scope = "Global", enabled = true, kind = "Command",
                type = "Number", valueType = "Int", applyMode = "Submit", min = "1", max = "3" };
            gm.Items.Add(sample);
            int total = 0;
            using (var reg = gm.Register("example"))
            {
                reg.Command<int>("add", n => total += n);
                Assert.IsNull(gm.Reason(sample));
                gm.Read(sample);
                Assert.IsFalse(gm.Execute(sample, "4"));
                Assert.Zero(total);
                Assert.IsTrue(gm.Execute(sample, "2"));
                Assert.AreEqual(2, total);
                using (var duplicate = gm.Register("example"))
                {
                    duplicate.Command<int>("add", n => total += n);
                    Assert.IsFalse(gm.Execute(sample, "2"));
                }
                Assert.IsNull(gm.Reason(sample));
            }
            Assert.IsFalse(gm.Execute(sample, "1"));
            Assert.AreEqual(2, total);
            yield return null;
        }

        [UnityTest]
        public IEnumerator OldConfirmationCannotFireReplacementCommand()
        {
            var row = new GMItem { key = "example.add", module = "example", moduleName = "示例",
                id = "add", name = "增加", scope = "Global", enabled = true, kind = "Command",
                type = "Number", valueType = "Int", applyMode = "Submit", confirm = true, defaultValue = "1" };
            gm.Items.Add(row);
            gm.Open = true;
            yield return null;
            yield return null;
            int original = 0, replacement = 0;
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            void Edit() => typeof(GMManager).GetMethod("StartEdit", flags).Invoke(gm, new object[] { row });
            void Submit() => typeof(GMManager).GetMethod("SubmitInput", flags).Invoke(gm, null);
            using (var a = gm.Register("example"))
            {
                a.Command<int>("add", n => original += n);
                Edit();
                Submit();
                Assert.Zero(original);
            }
            using (var b = gm.Register("example"))
            {
                b.Command<int>("add", n => replacement += n);
                Submit();
                Assert.Zero(original);
                Assert.Zero(replacement);
                StringAssert.Contains("变化", gm.Status);
            }
        }

        [UnityTest]
        public IEnumerator HiddenBenchmarkKeepsGmOffWhenConfigIsInvalid()
        {
            var run = AddBattle();
            yield return null;
            var read = typeof(LocalBattleBootstrap).GetMethod("ReadBenchmark",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(read);
            bool Parse(string query) => (bool)read.Invoke(run, new object[] { "http://localhost/?" + query });
            Assert.IsTrue(Parse("otherbenchmark=1&hud=0"));
            Assert.IsFalse(run.hidePanel);
            Assert.IsTrue(Parse("benchmark=1&otherhud=0"));
            Assert.IsFalse(run.hidePanel);
            LogAssert.Expect(LogType.Error, "[LocalBattle] InvalidConfig config");
            Assert.IsFalse(Parse("benchmark=1&hud=0&config"));
            Assert.AreEqual("InvalidConfig", run.Error);
            Assert.IsTrue(run.hidePanel && gm.Suppressed);
            Assert.IsFalse(Set("battle.pause","true"));
        }

        private LocalBattleBootstrap AddBattle()
        {
            var run = gm.gameObject.AddComponent<LocalBattleBootstrap>();
            const string folder = "Assets/Game/Content/Shared/LocalBattle/";
            run.frames = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "LocalArmsFrames.json");
            run.atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "LocalArms.png");
            run.shader = AssetDatabase.LoadAssetAtPath<Shader>(folder + "LocalArms.shader");
            run.arenaFile = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Definitions/LocalBattle/Arena.json");
            run.expectedTerrain = JsonUtility.FromJson<Data.LocalBattleArena>(run.arenaFile.text).hash;
            run.config.redSquads = 2;
            return run;
        }

        [UnityTest]
        public IEnumerator PauseAfterCompletedSampleStartsFreshCaptureOnResume()
        {
            var run = AddBattle();
            run.config.warmup = 0;
            run.config.duration = .01f;
            for (int i = 0; i < 80 && run.LastSample == null; ++i) yield return null;
            var first = run.LastSample;
            Assert.NotNull(first);
            Assert.IsTrue(Set("battle.pause","false"));
            Assert.AreSame(first, run.LastSample);
            Assert.IsTrue(Set("battle.pause","true"));
            Assert.IsNull(run.LastSample);
            int tick = run.Session.Tick;
            yield return null;
            Assert.AreEqual(tick, run.Session.Tick);
            Assert.IsTrue(Set("battle.pause","false"));
            for (int i = 0; i < 80 && run.LastSample == null; ++i) yield return null;
            Assert.NotNull(run.LastSample);
            Assert.AreNotSame(first, run.LastSample);
            Assert.IsTrue(Set("battle.lod","true"));
            Assert.IsNull(run.LastSample);
        }

        [UnityTest]
        public IEnumerator BattleBatchAndExit()
        {
            var run = AddBattle();
            yield return null;
            yield return null;
            Assert.IsNull(run.Error);
            gm.Open = true;
            Assert.IsTrue(Set("battle.pause", "true"), gm.Status);
            Assert.IsTrue(Set("battle.pause", "true"));
            Assert.IsTrue(run.Paused);
            StringAssert.Contains("自定义", gm.Read(Item("battle.squadCount")));
            int before = run.RunVersion;
            Assert.IsTrue(Set("battle.holdStrength", "true"));
            Assert.IsFalse(run.config.holdStrength);
            gm.Discard();
            Assert.IsFalse(gm.Dirty);
            Assert.IsTrue(Set("battle.holdStrength", "true"));
            Assert.IsTrue(gm.Apply(), gm.Status);
            Assert.AreEqual(2, run.config.redSquads);
            Assert.AreEqual(1, run.config.blueSquads);
            Assert.IsTrue(Set("battle.squadCount", "5"));
            Assert.IsTrue(Set("battle.holdStrength", "false"));
            Assert.IsTrue(Set("battle.lod", "true"));
            yield return CaptureGameView("gm-battle", "pending");
            string hash = run.expectedTerrain;
            run.expectedTerrain = "stale";
            Assert.IsFalse(gm.Apply());
            Assert.IsNotNull(run.Session);
            run.expectedTerrain = hash;
            Assert.IsTrue(gm.Apply(), gm.Status);
            Assert.AreEqual(before + 2, run.RunVersion);
            Assert.AreEqual(10, run.Session.units.Length);
            Assert.IsTrue(run.Paused && run.config.lod && !run.config.holdStrength);
            int prior = run.RunVersion;
            Assert.IsTrue(Set("battle.squadCount","10"));
            Assert.IsTrue(Set("battle.holdStrength","true"));
            Assert.IsTrue(Set("battle.load","1"));
            Assert.IsNull(gm.Pending(Item("battle.holdStrength")), "仅绘制模式必须移除锁兵力草稿");
            Assert.AreEqual("10", gm.Pending(Item("battle.squadCount")));
            Assert.IsTrue(Set("battle.load","0"));
            Assert.IsNull(gm.Pending(Item("battle.squadCount")));
            Assert.IsTrue(gm.Apply(), gm.Status);
            Assert.AreEqual(prior + 1, run.RunVersion);
            Assert.AreEqual(5, run.config.redSquads);
            Assert.IsFalse(run.config.holdStrength);
            Assert.IsNull(run.Session);
            Assert.IsNull(run.Error);
            Assert.IsNotNull(gm.Reason(Item("battle.holdStrength")));
            Assert.IsTrue(Set("battle.load","2"));
            Assert.IsTrue(gm.Apply());
            Assert.IsNotNull(gm.Reason(Item("battle.lod")));
            Assert.IsTrue(Set("battle.load","1"));
            Assert.IsTrue(gm.Apply());
            Assert.IsNotNull(gm.Reason(Item("battle.holdStrength")));
            run.hidePanel = true;
            Assert.IsTrue(gm.Suppressed);
            Assert.IsFalse(Set("battle.pause", "false"));
            run.hidePanel = false;
            Assert.IsTrue(Set("battle.exit",""));
            yield return null;
            yield return null;
            Assert.IsNotNull(gm.Reason(Item("battle.pause")));
            Assert.IsFalse(gm.Dirty);
        }
    }

    public sealed class GMSandboxTests : IsolatedCityFixture
    {
        protected override bool ExpectStorageReads => false;

        [UnityTest]
        public IEnumerator IsolatedUpgradeDoesNotTouchNormalSave()
        {
            SessionState.SetBool("Sanguo.GM.Sandbox", true);
            try
            {
                yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
                yield return null;
                var gm = GMManager.Instance;
                var city = gm.GetComponent<PlayerCity>();
                city.ReturnHome();
                for (int i = 0; i < 360 && !city.Inside; i++) yield return null;
                var upgrade = gm.Items.Single(i => i.key == "city.upgrade");
                Assert.IsTrue(gm.Execute(upgrade, "3"), gm.Status);
                Assert.AreEqual(3, city.LayoutSnapshot.level);
                Assert.AreEqual(12, city.LayoutSnapshot.innerRadius);
                Assert.IsFalse(gm.Execute(upgrade, "1"));
            }
            finally { SessionState.EraseBool("Sanguo.GM.Sandbox"); }
        }
    }
}
#endif
