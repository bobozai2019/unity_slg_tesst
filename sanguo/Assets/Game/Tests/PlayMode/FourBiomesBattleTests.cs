#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class FourBiomesBattleTests : IsolatedCityFixture
    {
        [UnityTest]
        public IEnumerator PlayPauseRestartLodAndExit()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            Assert.IsNull(world.GetComponent<LocalBattleBootstrap>());
            var camera = world.GetComponent<Camera>();
            camera.aspect = 9f / 16;
            var run = world.gameObject.AddComponent<LocalBattleBootstrap>();
            const string path = "Assets/Game/Content/Shared/LocalBattle/";
            run.frames = AssetDatabase.LoadAssetAtPath<TextAsset>(path + "LocalArmsFrames.json");
            run.atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(path + "LocalArms.png");
            run.shader = AssetDatabase.LoadAssetAtPath<Shader>(path + "LocalArms.shader");
            run.arenaFile = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Definitions/LocalBattle/Arena.json");
            run.expectedTerrain = JsonUtility.FromJson<Sanguo.Data.LocalBattleArena>(run.arenaFile.text).hash;
            yield return null;
            Assert.IsNull(run.Error);
            Assert.IsNotNull(run.Session);
            run.TogglePause();
            int tick = run.Session.Tick;
            for (int i = 0; i < 180 && world.InFlight; i++) yield return null;
            yield return null;
            Assert.AreEqual(tick, run.Session.Tick);
            Assert.AreEqual(72, run.Troops.Drawn);
            camera.orthographicSize = 59;
            run.config.lod = true;
            yield return null;
            Assert.AreEqual(8, run.Troops.Drawn);
            Assert.AreEqual(tick, run.Session.Tick);
            uint hash = run.Session.StateHash();
            world.FlyTo(run.config.Center, 120);
            for (int i = 0; i < 300 && (world.InFlight || world.LoadedTiles > 0); i++) yield return null;
            yield return null;
            Assert.IsTrue(world.OverviewOnly);
            Assert.Zero(world.LoadedTiles);
            Assert.AreEqual(2, run.Troops.Flags);
            Assert.Zero(run.Troops.Drawn);
            world.FlyTo(run.config.Center + new Vector3(180, 0, 160), 25);
            for (int i = 0; i < 300 && world.InFlight; i++) yield return null;
            yield return null;
            Assert.Zero(run.Troops.Drawn);
            world.FlyTo(run.config.Center, 18);
            for (int i = 0; i < 300 && (world.InFlight || world.LoadedTiles == 0); i++) yield return null;
            yield return null;
            Assert.Greater(world.LoadedTiles, 0);
            Assert.AreEqual(72, run.Troops.Drawn);
            Assert.AreEqual(hash, run.Session.StateHash());
            Assert.AreEqual(2, run.Session.traffic.RegisteredBodyCount);
            run.TogglePause();
            yield return new WaitForSecondsRealtime(.25f);
            Assert.Greater(run.Session.Tick, tick);
            run.forceMesh = true;
            run.config.lod = false;
            run.StartRun();
            Assert.Zero(run.Session.Tick);
            Assert.AreEqual(2, run.Session.traffic.RegisteredBodyCount);
            run.TogglePause();
            yield return null;
            Assert.IsFalse(run.Troops.Instanced);
            Assert.AreEqual(72, run.Troops.Drawn);
            Assert.AreEqual(1, run.Troops.Batches);
            run.archerAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(path + "LocalArchers.png");
            run.archerFrames = AssetDatabase.LoadAssetAtPath<TextAsset>(path + "LocalArchersFrames.json");
            Assert.IsNotNull(run.archerAtlas);
            Assert.IsNotNull(run.archerFrames);
            run.volleyShader = AssetDatabase.LoadAssetAtPath<Shader>(path + "LocalVolley.shader");
            Assert.IsNotNull(run.volleyShader);
            Assert.IsTrue(run.volleyShader.isSupported);
            run.config.redArcherPercent = 100;
            run.config.holdStrength = true;
            run.StartRun();
            run.Session.Step();
            run.TogglePause();
            yield return null;
            Assert.AreEqual(1, run.Session.Volleys);
            Assert.AreEqual(72, run.Troops.Drawn);
            Assert.AreEqual(2, run.Troops.Batches);
            run.atlas = null;
            run.StartRun();
            Assert.AreEqual("ArtMissing", run.Error);
            Assert.IsNull(run.Session);
            run.expectedTerrain = "old";
            run.StartRun();
            Assert.AreEqual("ArenaStale", run.Error);
            Assert.IsNull(run.Session);
            Object.Destroy(run);
            yield return null;
            Assert.IsFalse(world.GetComponent<PlayerCity>().HideCityControls);
            Assert.AreEqual(2.2f, world.MinimumSize);
        }
    }
}
#endif
