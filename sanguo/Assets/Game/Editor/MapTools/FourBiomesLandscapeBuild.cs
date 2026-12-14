using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const string CombinedRoot = "Assets/Game/Content/Biomes/FourBiomesWorld";

        private static AssetBundleBuild WorldPalette(string path)
        {
            var palette = AssetDatabase.LoadAssetAtPath<Material>(path);
            var assets = new List<string> { path, AssetDatabase.GetAssetPath(palette.shader),
                AssetDatabase.GetAssetPath(palette.GetTexture("_PaintedDetail")) };
            foreach (string name in new[] { "LabGround.shader", "LabStone.shader", "LabTrees.shader",
                "LabFoliage.shader", "Stone.mat", "Trees.mat", "Foliage.mat", "SurfaceDetail.asset", "Canopy.asset" })
            {
                string file = LabRoot + "/" + name;
                if (!AssetDatabase.LoadMainAssetAtPath(file)) throw new FileNotFoundException(file);
                assets.Add(file);
            }
            return new AssetBundleBuild { assetBundleName = SharedBundle, assetNames = assets.ToArray() };
        }

        private static string BakeLandscapePrefab(BiomeSample sample, CombinedTile tile, CombinedLandscape world,
            string path, bool mapsOnly = false)
        {
            var original = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var ground = original.GetComponentsInChildren<MeshFilter>().Single(f =>
                f.sharedMesh.name == "Terrain" || f.sharedMesh.name == "Transition terrain" || f.sharedMesh.name == "Foothills");
            var previous = activeSample;
            try
            {
                activeSample = sample;
                string folder = path.Substring(0, path.LastIndexOf('/'));
                var look = new LookBake(ground.sharedMesh, tile, world);
                if (mapsOnly)
                {
                    string prefab = folder + "/Landscape.prefab";
                    string land = folder + "/Land.asset";
                    string shade = folder + "/Shade.asset";
                    var display = AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
                    var material = AssetDatabase.LoadAssetAtPath<Material>(folder + "/Land.mat");
                    if (!display || !material || AssetDatabase.GetAssetPath(material.GetTexture("_Map")) != land ||
                        AssetDatabase.GetAssetPath(material.GetTexture("_Shade")) != shade ||
                        !display.GetComponentsInChildren<MeshRenderer>(true).Any(r => r.sharedMaterial == material &&
                            r.GetComponent<MeshFilter>().sharedMesh == ground.sharedMesh))
                        throw new InvalidDataException("Run Update Four Biomes Landscape to rebuild " + prefab);

                    var maps = look.BakeSurfaceMaps();
                    PersistWorldAsset(maps.land, land);
                    PersistWorldAsset(maps.shade, shade);
                    return prefab;
                }
                return look.ExportWorld(original, ground, folder);
            }
            finally { activeSample = previous; }
        }

        // Upgrade only the visual manifest. The original terrain, battle inputs,
        // camera settings and scene components remain in place.
        [MenuItem("Sanguo/Map Workshop/Update Four Biomes Landscape")]
        public static void UpdateWorldLandscape() => BakeWorldDisplay(false);

        // Reuse all 80 saved display prefabs and their geometry for paint-only revisions.
        [MenuItem("Sanguo/Map Workshop/Update Four Biomes Surface Maps")]
        public static void UpdateWorldSurfaceMaps() => BakeWorldDisplay(true);

        // Reuse the saved 80 visual prefabs without touching their bundle records.
        [MenuItem("Sanguo/Map Workshop/Refresh Four Biomes Overview")]
        public static void RefreshWorldOverview()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(CombinedScene);
            var streamer = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            if (!streamer || streamer.DebugTiles.Length != 80 ||
                streamer.DebugTiles.Any(t => !t.prefabPath.EndsWith("/Landscape.prefab", StringComparison.Ordinal)))
                throw new InvalidDataException("Expected 80 saved landscape prefabs in " + CombinedScene);
            RefreshLandscapeOverview(streamer, streamer.DebugTiles,
                Environment.GetEnvironmentVariable("SANGUO_LANDSCAPE_REPORT"));
        }

        private static void RefreshLandscapeOverview(BiomeWorldStreaming streamer,
            IReadOnlyList<BiomeWorldStreaming.Tile> definitions, string evidence)
        {
            // CopySerialized can leave an unreadable mesh's old GPU buffers alive.
            // Reacquire the saved meshes before either camera renders this bake.
            AssetDatabase.SaveAssets();
            EditorUtility.UnloadUnusedAssetsImmediate();
            var bounds = new Rect(WorldBounds.min, WorldBounds.size*2);
            var overview = GameObject.Find("World overview").GetComponent<Renderer>();
            bool wasEnabled = overview.enabled;
            overview.enabled = false;
            try
            {
                var baked = BakeWorldOverview(CombinedRoot, bounds, definitions);
                overview.sharedMaterial = baked.sharedMaterial;
                overview.GetComponent<MeshFilter>().sharedMesh = baked.GetComponent<MeshFilter>().sharedMesh;
                Object.DestroyImmediate(baked.gameObject);
                AssetDatabase.SaveAssets();
                if (!string.IsNullOrEmpty(evidence)) CheckLandscape(streamer.GetComponent<Camera>(), definitions, evidence);
                streamer.ConfigureOverview(overview);
            }
            finally { overview.enabled = wasEnabled; }
        }

        private static void BakeWorldDisplay(bool mapsOnly)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string output = Environment.GetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB");
            string evidence = Environment.GetEnvironmentVariable("SANGUO_LANDSCAPE_REPORT");
            if (!string.IsNullOrEmpty(output) && Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
                throw new IOException("Select an empty WebGL output folder.");
            string palettePath = CombinedRoot + "/Palette.mat";
            var builds = new List<AssetBundleBuild> { WorldPalette(palettePath) };
            var palette = new BundleResourceDefinition { key = "palette", relativeFile = SharedBundle,
                assetName = palettePath.ToLowerInvariant() };
            var scene = EditorSceneManager.OpenScene(CombinedScene);
            var streamer = Object.FindAnyObjectByType<BiomeWorldStreaming>();
            var regions = new[] { Bamboo, RedOasis, RiceCountry, SnowPass }
                .Select((profile, i) => new CombinedRegion(profile, i % 2, i / 2)).ToArray();
            var landscape = new CombinedLandscape(regions);
            var definitions = new List<BiomeWorldStreaming.Tile>(80);
            for (int z = 0; z < 10; z++)
            for (int x = 0; x < 8; x++)
            {
                string key = $"tile-{x}-{z}";
                var region = regions[x / 4 + z / 5 * 2];
                var tile = region.tiles[x % 4, z % 5];
                string path = BakeLandscapePrefab(region.sample, tile, landscape, CombinedRoot+"/"+key+"/Tile.prefab", mapsOnly);
                var resource = new BundleResourceDefinition { key = key, relativeFile = key+".bundle",
                    assetName = path.ToLowerInvariant() };
                definitions.Add(new BiomeWorldStreaming.Tile { bounds = tile.bounds, prefabPath = path, resource = resource });
                builds.Add(new AssetBundleBuild { assetBundleName = resource.relativeFile, assetNames = new[] { path } });
                if (x == 7)
                {
                    AssetDatabase.SaveAssets();
                    Debug.Log($"[Landscape] Baked {definitions.Count}/80");
                }
            }

            RefreshLandscapeOverview(streamer, definitions, evidence);
            var bounds = new Rect(WorldBounds.min, WorldBounds.size*2);

            string staging = null;
            if (!string.IsNullOrEmpty(output))
            {
                staging = Path.Combine(Path.GetDirectoryName(output), "BiomeWorld");
                Directory.CreateDirectory(staging);
                var manifest = BuildPipeline.BuildAssetBundles(staging, builds.ToArray(),
                    BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.WebGL);
                if (!manifest) throw new InvalidOperationException("World bundle build failed.");
                DescribeBundle(palette,staging);
                foreach (var tile in definitions)
                {
                    DescribeBundle(tile.resource,staging);
                    var deps = manifest.GetAllDependencies(tile.resource.relativeFile);
                    if (deps.Length != 1 || deps[0] != SharedBundle) throw new InvalidDataException(tile.resource.key);
                }
                Debug.Log("[Landscape] Verified 80 tile dependencies and shared palette");
            }
            if (!mapsOnly || staging != null)
            {
                streamer.Configure(bounds,definitions.ToArray(),palette);
                EditorUtility.SetDirty(streamer);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException(CombinedScene);
            }
            if (!mapsOnly && !File.ReadAllText(BattleArenaPath).Contains(BattleTerrainHash())) BakeLocalArena();
            if (staging == null) return;
            BuildWebScene(output,CombinedScene,allowPreviewHttp:true,fastStart:true);
            string destination = Path.Combine(output,"StreamingAssets",BundleFolder);
            Directory.CreateDirectory(destination);
            foreach (var build in builds)
                File.Move(Path.Combine(staging,build.assetBundleName),Path.Combine(destination,build.assetBundleName));
            Debug.Log("[Landscape] Installed 81 bundles in "+destination);
        }

        private static void CheckLandscape(Camera camera, IReadOnlyList<BiomeWorldStreaming.Tile> tiles, string folder)
        {
            Directory.CreateDirectory(folder);
            var position = camera.transform.position;
            float size = camera.orthographicSize;
            float aspect = camera.aspect;
            var views = new List<GameObject>();
            try
            {
                foreach (var tile in tiles)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(tile.prefabPath);
                    var view = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    var lod = view.GetComponent<BiomeTileLod>();
                    var renderers = view.GetComponentsInChildren<MeshRenderer>();
                    if (renderers.Any(r => !r.sharedMaterial || !r.GetComponent<MeshFilter>().sharedMesh))
                        throw new InvalidDataException(tile.prefabPath);
                    foreach (int level in new[] { 0, 1, 2, 0 })
                    {
                        lod.Apply(level);
                        foreach (var renderer in renderers)
                        {
                            bool expected = renderer.name == "GroundCover" ? level == 0 :
                                renderer.name == "TreeSilhouettes" ? level == 2 :
                                renderer.name.StartsWith("Grove") || renderer.name == "RaisedRocks" ||
                                renderer.name == "ShoreCover" ? level < 2 : true;
                            if (renderer.enabled != expected)
                                throw new InvalidDataException(tile.prefabPath+" "+renderer.name);
                        }
                    }
                    if (tile.bounds.Contains(new Vector2(330,480)) ||
                        tile.bounds.Overlaps(new Rect(310,460,40,40))) views.Add(view);
                    else Object.DestroyImmediate(view);
                }
                camera.aspect = 540f/960;
                foreach (int half in new[] { 28, 43, 60 })
                {
                    camera.orthographicSize = half;
                    camera.transform.position = new Vector3(327,1,477)-camera.transform.forward*135;
                    foreach (var view in views) view.GetComponent<BiomeTileLod>().Apply(half<38 ? 0 : half<51 ? 1 : 2);
                    CaptureFrame(camera,Path.Combine(folder,"junction-"+half+".png"));
                }
                Debug.Log("[Landscape] Verified 80 prefabs, 0/1/2/0 LOD and four-way junction");
            }
            finally
            {
                foreach (var view in views) Object.DestroyImmediate(view);
                camera.orthographicSize = size;
                camera.aspect = aspect;
                camera.transform.position = position;
            }
        }
    }
}
