using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sanguo.Editor
{
    // Only the Web player copy of the saved scene gets the layered manifest.
    public sealed class WorldLayerBuild : IProcessSceneWithReport
    {
        [Serializable]
        internal sealed class Layers
        {
            public int version = 1;
            public BundleResourceDefinition shared;
            public BundleResourceDefinition[] surfaces = new BundleResourceDefinition[80];
            public BundleResourceDefinition[] decorations = new BundleResourceDefinition[80];
            public Vector3[] positions = new Vector3[80];
            public string[] meshes = new string[80];
        }

        internal static Layers Active;
        internal static string Version => Active == null ? "single" : Hash128.Compute(JsonUtility.ToJson(Active)).ToString();
        public int callbackOrder => -100;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (Active == null || report == null || scene.path != "Assets/Game/Scenes/FourBiomesWorld.unity")
                return;
            var stream = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<BiomeWorldStreaming>(true)).Single();
            var tiles = stream.DebugTiles;
            if (tiles.Length != Active.surfaces.Length)
                throw new BuildFailedException("FourBiomesWorld layer count mismatch");
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i].resource.key != Active.surfaces[i].key ||
                    tiles[i].prefabPath.ToLowerInvariant() != Active.decorations[i].assetName)
                    throw new BuildFailedException($"FourBiomesWorld layer order mismatch at {i}");
            }
            stream.ConfigureLayers(Active.shared, Active.surfaces, Active.decorations, Active.positions);
        }
    }

    public static partial class AutumnFoothillsBuilder
    {
        private static void BuildSavedWorldWeb(string output, string legacyFolder)
        {
            // An explicitly selected old pack remains usable with the saved single-layer scene.
            if (!string.IsNullOrWhiteSpace(legacyFolder))
            {
                BuildExpandedPlayer(output, CombinedScene, SavedWorldBundles(legacyFolder), fastStart: true);
                return;
            }
            const string staging = "Library/FourBiomesWorldLayers";
            Directory.CreateDirectory(staging);
            const string palettePath = CombinedRoot + "/Palette.mat";
            var layers = new WorldLayerBuild.Layers { shared = LayerResource("palette", palettePath) };
            var builds = new List<AssetBundleBuild> { WorldPalette(palettePath) };
            var meshes = new HashSet<string>();
            for (int i = 0; i < layers.surfaces.Length; i++)
            {
                string suffix = $"{i % 8}-{i / 8}";
                string key = "tile-" + suffix;
                string folder = CombinedRoot + "/" + key;
                string path = folder + "/Landscape.prefab";
                string paint = folder + "/Land.mat";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var material = AssetDatabase.LoadAssetAtPath<Material>(paint);
                if (!prefab || !material ||
                    AssetDatabase.GetAssetPath(material.GetTexture("_Map")) != folder + "/Land.asset" ||
                    AssetDatabase.GetAssetPath(material.GetTexture("_Shade")) != folder + "/Shade.asset")
                    throw new InvalidDataException("Missing surface maps for " + key);
                var terrain = prefab.GetComponentsInChildren<MeshRenderer>(true)
                    .Single(renderer => renderer.sharedMaterial == material);
                var mesh = terrain.GetComponent<MeshFilter>().sharedMesh;
                string meshPath = AssetDatabase.GetAssetPath(mesh);
                if (!mesh || !meshes.Add(meshPath) || terrain.sharedMaterials.Length != 1 ||
                    AssetDatabase.LoadAllAssetsAtPath(meshPath).OfType<Mesh>().Single() != mesh ||
                    AssetDatabase.LoadAllAssetsAtPath(paint).OfType<Material>().Single() != material)
                    throw new InvalidDataException("Expected one unique surface mesh and material for " + key);
                for (Transform node = terrain.transform; node; node = node.parent)
                {
                    if (node.localScale != Vector3.one || node.localRotation != Quaternion.identity)
                        throw new InvalidDataException("Unsupported terrain transform for " + key);
                }
                layers.positions[i] = terrain.transform.position;
                layers.meshes[i] = meshPath.ToLowerInvariant();
                string preview = WebGroundBuilder.Prepare(folder, material);
                layers.surfaces[i] = LayerResource(key, preview);
                layers.decorations[i] = LayerResource("detail-" + suffix, path);
                builds.Add(new AssetBundleBuild
                {
                    assetBundleName = layers.surfaces[i].relativeFile,
                    // The original material and full Land travel with Landscape.prefab.
                    // Both stages share the original terrain geometry and shadow data.
                    assetNames = new[] { preview, meshPath, folder + "/Shade.asset" }
                });
                builds.Add(new AssetBundleBuild
                {
                    assetBundleName = layers.decorations[i].relativeFile,
                    assetNames = new[] { path }
                });
            }
            var manifest = BuildPipeline.BuildAssetBundles(staging, builds.ToArray(),
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.WebGL);
            if (!manifest || manifest.GetAllAssetBundles().Length != builds.Count ||
                manifest.GetAllDependencies(SharedBundle).Length != 0)
                throw new InvalidDataException("Invalid layered Web bundle manifest");
            DescribeBundle(layers.shared, staging);
            for (int i = 0; i < layers.surfaces.Length; i++)
            {
                var surface = layers.surfaces[i];
                var detail = layers.decorations[i];
                if (!manifest.GetAllDependencies(surface.relativeFile).SequenceEqual(new[] { SharedBundle }) ||
                    !manifest.GetAllDependencies(detail.relativeFile).ToHashSet()
                        .SetEquals(new[] { SharedBundle, surface.relativeFile }))
                    throw new InvalidDataException("Unexpected layer dependencies for " + surface.key);
                DescribeBundle(surface, staging);
                DescribeBundle(detail, staging);
            }
            Debug.Log("[Landscape] Verified 80 surfaces and 80 decorations plus shared palette.");
            try
            {
                WorldLayerBuild.Active = layers;
                var files = builds.Select(build => Path.Combine(staging, build.assetBundleName));
                BuildExpandedPlayer(output, CombinedScene, files, fastStart: true);
                string index = Path.Combine(output, "StreamingAssets", BundleFolder, "layers.json");
                File.WriteAllText(index, JsonUtility.ToJson(layers, true));
            }
            finally
            {
                WorldLayerBuild.Active = null;
            }
        }

        private static BundleResourceDefinition LayerResource(string key, string path)
        {
            return new BundleResourceDefinition
            {
                key = key,
                relativeFile = key + ".bundle",
                assetName = path.ToLowerInvariant()
            };
        }
    }
}
