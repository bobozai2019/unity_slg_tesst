#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class FourBiomesLandscapeTests : IsolatedCityFixture
    {
        [UnityTest]
        public IEnumerator OverviewDragStartsLeadingRowBeforeFingerRelease()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            world.GetComponent<Camera>().aspect = 9f / 16;
            // The projected centre after a 36-unit drag is z=272, inside row 3.
            var start = new Vector3(330, 0, 440);
            world.FlyTo(start, 111);
            for (int i = 0; i < 450 && world.InFlight; i++) yield return null;
            Assert.IsTrue(world.OverviewOnly);
            // The fixture supplies the drag. Don't overwrite it with the editor mouse.
            world.GetComponent<Sanguo.Presentation.AutumnFoothillsCamera>().enabled = false;
            yield return new WaitForSecondsRealtime(BiomeWorldStreaming.KeepSeconds + .1f);
            for (int i = 0; i < 12 && world.CachedTiles > 0; i++) yield return null;
            Assert.Zero(world.CachedTiles);
            Assert.Less(Vector3.Distance(world.Focus, start), .2f);
            var requests = new System.Collections.Generic.List<string>();
            var replies = new System.Collections.Generic.List<System.Action<GameObject, string>>();
            world.TileLoaderForTests = (path, callback) =>
            {
                requests.Add(path);
                replies.Add(callback);
            };
            world.HoldingMap = true;
            world.transform.position += Vector3.back * 8;
            yield return null;
            Assert.IsEmpty(requests);
            world.transform.position += Vector3.back * 28;
            yield return null;
            Assert.AreEqual(2, requests.Count, $"{world.Focus} {string.Join(",", requests)}");
            Assert.IsTrue(requests.Any(path => path.Contains("tile-3-3/")));
            Assert.IsTrue(requests.Any(path => path.Contains("tile-4-3/")));
            Assert.Zero(world.LoadedTiles);
            // Both leading requests are still outstanding after the hint cooldown.
            yield return new WaitForSecondsRealtime(.6f);
            world.transform.position += Vector3.back * 260;
            yield return null;
            Assert.AreEqual(2, requests.Count, "Outer tiles competed with the first pair during drag");
            world.BeginPinch(Vector2.one * .5f);
            world.Pinch(.8f, Vector2.one * .5f, 0);
            yield return null;
            Assert.AreEqual(4, requests.Count, "Zoom must release the bandwidth reservation");
            Assert.IsTrue(requests.Any(path => path.Contains("tile-4-2/")));
            for (int i = 0; i < replies.Count; i++)
                replies[i](UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(requests[i]), null);
            world.HoldingMap = false;
            world.TileLoaderForTests = null;
        }

        [UnityTest]
        public IEnumerator LongVerticalDragWithWarmCentreRequestsExitEdgesBeforeRelease()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            world.GetComponent<Camera>().aspect = 9f / 16;
            world.FlyTo(new Vector3(330, 0, 440), 111);
            for (int i = 0; i < 450 && world.InFlight; i++) yield return null;
            Assert.IsTrue(world.OverviewOnly);
            world.GetComponent<Sanguo.Presentation.AutumnFoothillsCamera>().enabled = false;
            yield return new WaitForSecondsRealtime(BiomeWorldStreaming.KeepSeconds + .1f);
            for (int i = 0; i < 12 && world.CachedTiles > 0; i++) yield return null;
            Assert.Zero(world.CachedTiles);
            var paths = new System.Collections.Generic.List<string>();
            world.TileLoaderForTests = (path, complete) =>
            {
                paths.Add(path);
                complete(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path), null);
            };
            world.HoldingMap = true;
            world.transform.position += Vector3.back * 36;
            yield return null;
            Assert.AreEqual(2, paths.Count);
            Assert.IsTrue(paths.All(p => p.Contains("-3/Landscape.prefab")));
            yield return new WaitForSecondsRealtime(.6f);
            // z=334. The short-drag footprint still stops in row 3.
            world.transform.position += Vector3.back * 70;
            yield return null;
            Assert.AreEqual(4, paths.Count, string.Join(",", paths));
            Assert.IsTrue(paths.Any(p => p.Contains("tile-3-2/")));
            Assert.IsTrue(paths.Any(p => p.Contains("tile-4-2/")));
            world.HoldingMap = false;
            yield return new WaitForSecondsRealtime(.6f);
            world.BeginPinch(Vector2.one * .5f);
            world.HoldingMap = true;
            // One contact can move a frame before the other. This stays
            // inside overview and must not renew the four-request budget.
            var camera = world.GetComponent<Camera>();
            float before = camera.orthographicSize;
            camera.orthographicSize = 99;
            yield return null;
            Assert.IsTrue(world.OverviewOnly);
            camera.orthographicSize = before;
            yield return null;
            world.transform.position += Vector3.back * 144;
            yield return null;
            Assert.IsFalse(paths.Any(p => p.Contains("-1/Landscape.prefab")), string.Join(",", paths));
            Assert.Zero(world.LoadedTiles);
            world.HoldingMap = false;
            world.TileLoaderForTests = null;
        }

        [UnityTest]
        public IEnumerator OverviewReusesJunctionAndPrefetchesBeforeDetailAfterEviction()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            world.GetComponent<Camera>().aspect = 9f / 16;
            var junction = new Vector3(330, 0, 480);
            world.FlyTo(junction, 28);
            for (int i = 0; i < 450 && (!world.ViewReady || world.Requests + world.Prepared > 0); i++)
                yield return null;
            Assert.IsTrue(world.ViewReady);
            int installed = world.Installed;
            world.FlyTo(junction, 155);
            for (int i = 0; i < 450 && !world.OverviewOnly; i++) yield return null;
            Assert.IsTrue(world.OverviewOnly);
            Assert.Zero(world.LoadedTiles);
            Assert.AreEqual(4, world.CachedTiles);
            world.FlyTo(junction, 28);
            for (int i = 0; i < 450 && world.OverviewOnly; i++) yield return null;
            Assert.IsFalse(world.ShowingOverview, "The first detail frame must already be covered.");
            Assert.AreEqual(installed, world.Installed);
            Assert.Zero(world.Requests);

            world.FlyTo(junction, 160);
            for (int i = 0; i < 450 && world.InFlight; i++) yield return null;
            yield return new WaitForSecondsRealtime(BiomeWorldStreaming.KeepSeconds + .1f);
            for (int i = 0; i < 12 && world.CachedTiles > 0; i++) yield return null;
            Assert.Zero(world.CachedTiles);
            Assert.Zero(world.Requests);
            Assert.AreEqual(world.Installed, world.Released);

            var pending = new System.Collections.Generic.List<System.Action>();
            world.TileLoaderForTests = (path, callback) => pending.Add(() =>
                callback(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path), null));
            world.FlyTo(junction, 120);
            for (int i = 0; i < 100 && pending.Count == 0; i++) yield return null;
            Assert.IsTrue(world.OverviewOnly);
            Assert.AreEqual(4, pending.Count);
            world.TileLoaderForTests = null;
            foreach (var complete in pending) complete();
            world.FlyTo(junction, 28);
            for (int i = 0; i < 450 && !world.ViewReady; i++)
            {
                int before = world.Installed;
                yield return null;
                Assert.LessOrEqual(world.Installed - before, 1);
            }
            Assert.IsTrue(world.ViewReady);
            Assert.Zero(world.Failures);
        }

        [UnityTest]
        public IEnumerator RiceShoreRetainsReedsAfterLowGrassIsHidden()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            var camera = world.GetComponent<Camera>();
            camera.aspect = 9f / 16;
            var center = new Vector3(0,0,960);
            foreach (float half in new[] { 28f, 43f, 60f, 43f, 28f })
            {
                world.FlyTo(center,half);
                for (int frame=0; frame<450; frame++)
                {
                    yield return null;
                    if (world.ViewReady && !world.InFlight && Vector3.Distance(world.Focus,center)<.1f &&
                        Mathf.Abs(camera.orthographicSize-half)<.1f) break;
                }
                Assert.IsTrue(world.ViewReady);
                Assert.Less(Vector3.Distance(world.Focus,center),.1f);
                Assert.AreEqual(half,camera.orthographicSize,.1f);
                var renderers=Object.FindObjectsByType<BiomeTileLod>(FindObjectsSortMode.None)
                    .SelectMany(tile=>tile.GetComponentsInChildren<MeshRenderer>()).ToArray();
                var reeds=renderers.Where(r=>r.name=="ShoreCover").ToArray();
                Assert.IsNotEmpty(reeds);
                Assert.IsTrue(reeds.All(r=>r.enabled==(half<51)));
                Assert.AreEqual(half<38,renderers.Any(r=>r.enabled && r.name=="GroundCover"));
            }
        }

        [UnityTest]
        public IEnumerator JunctionZoomAndReturnRestoresLandscapeLayers()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/Game/Scenes/FourBiomesWorld.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var world = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            var camera = world.GetComponent<Camera>();
            camera.aspect = 9f / 16;
            foreach (float half in new[] { 28f, 43f, 60f, 130f, 28f })
            {
                world.FlyTo(new Vector3(330,0,480), half);
                for (int frame = 0; frame < 450; frame++)
                {
                    yield return null;
                    if (world.InFlight || Mathf.Abs(camera.orthographicSize-half) > .3f) continue;
                    if (half > 104 ? world.OverviewOnly && world.LoadedTiles == 0 :
                        !world.ShowingOverview && world.LoadedTiles >= 4) break;
                }
                yield return null;
                Assert.That(camera.orthographicSize, Is.EqualTo(half).Within(.3f));
                Assert.AreEqual(half > 104, world.ShowingOverview);
                if (half > 104)
                {
                    Assert.Zero(world.LoadedTiles);
                    continue;
                }
                var tiles = Object.FindObjectsByType<BiomeTileLod>(FindObjectsSortMode.None);
                Assert.GreaterOrEqual(tiles.Length, 4);
                var renderers = tiles.SelectMany(tile => tile.GetComponentsInChildren<MeshRenderer>()).ToArray();
                Assert.AreEqual(tiles.Length, renderers.Count(r => r.enabled &&
                    r.sharedMaterial.shader.name == "Sanguo/TerrainLab/Baked"));
                Assert.AreEqual(half < 38, renderers.Any(r => r.enabled && r.name == "GroundCover"));
                Assert.AreEqual(half < 51, renderers.Any(r => r.enabled && r.name.StartsWith("Grove")));
                Assert.AreEqual(half >= 51, renderers.Any(r => r.enabled && r.name == "TreeSilhouettes"));
            }
        }
    }
}
#endif
