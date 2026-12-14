using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const int WorldMinX = -1, WorldMaxX = 2, WorldMinZ = -2, WorldMaxZ = 2;
        private const string BundleFolder = "BiomeWorld";
        private const string SharedBundle = "palette.bundle";
        private static readonly Rect WorldBounds = Rect.MinMaxRect(
            (WorldMinX-.5f)*MapSize,(WorldMinZ-.5f)*MapDepth,
            (WorldMaxX+.5f)*MapSize,(WorldMaxZ+.5f)*MapDepth);

        [MenuItem("Sanguo/Map Workshop/Create Expanded Reference Biomes")]
        public static void BuildExpandedBiomes()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            foreach (BiomeSample sample in new[] { Bamboo,SnowPass }) BuildExpandedBiome(sample,null);
        }

        public static void BuildExpandedBiomePreviews()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_REFERENCE_BIOMES_WEB");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Set SANGUO_REFERENCE_BIOMES_WEB.");
            foreach (BiomeSample sample in new[] { Bamboo,SnowPass })
                BuildExpandedBiome(sample,Path.Combine(output,sample.Id));
        }

        public static void RebuildExpandedBiomePlayers()
        {
            string output = Environment.GetEnvironmentVariable("SANGUO_REFERENCE_BIOMES_WEB");
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("Set SANGUO_REFERENCE_BIOMES_WEB.");
            foreach (BiomeSample sample in new[] { Bamboo,SnowPass })
            {
                string scene = $"Assets/Game/Scenes/{sample.Id}World.unity";
                EditorSceneManager.OpenScene(scene);
                string bundles = WorldBundleStaging(sample);
                string[] files = Directory.GetFiles(bundles,"*.bundle");
                if (files.Length!=21) throw new IOException("Expected twenty tile bundles and a palette in "+bundles);
                BuildExpandedPlayer(Path.Combine(output,sample.Id),scene,files);
            }
        }

        private static void BuildExpandedBiome(BiomeSample sample,string webOutput)
        {
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(sample.Scene)) BuildSample(sample);
            activeSample = sample;
            try
            {
                string root = EnsureWorldFolder(SampleAssets,"World");
                EditorSceneManager.OpenScene(sample.Scene);
                Camera original = Camera.main;
                Vector3 cameraPosition = original.transform.position;
                Quaternion cameraRotation = original.transform.rotation;
                float cameraSize = original.orthographicSize;
                Color background = original.backgroundColor;
                string centerFolder = EnsureWorldFolder(root,"Center");
                var center = new GameObject("Origin");
                foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                {
                    var clone = UnityEngine.Object.Instantiate(renderer.gameObject,center.transform);
                    clone.name = renderer.gameObject.name;
                }
                var groundReference = AssetDatabase.LoadAssetAtPath<Material>(SampleAssets+"/Foothills.mat");
                var groveReference = AssetDatabase.LoadAssetAtPath<Material>(SampleAssets+"/AutumnGroves.mat");
                var originProxy = new FacetedMesh(sharedFacets:true);
                foreach (TreePlacement tree in PlanBiomeTrees())
                    AddDistantBiomeTree(originProxy,tree,Height(tree.Point.x,tree.Point.y));
                if (IsSnow) AddCreekIce(originProxy);
                else if (!IsRiceCountry && !IsOasis) AddBambooStands(originProxy);
                Renderer originFar = AddWorldMesh(center.transform,originProxy.ToMesh("Distant scenery"),groveReference,centerFolder);
                center.AddComponent<BiomeTileLod>().Configure(
                    center.transform.Find("Autumn groves and rocks").GetComponent<Renderer>(),originFar,
                    center.transform.Find("Meadow details").GetComponent<Renderer>(),
                    center.transform.Find("Leaf litter and scree").GetComponent<Renderer>());
                string centerPath = SaveWorldPrefab(center,centerFolder);
                var centerMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SampleAssets+"/Foothills.asset");
                var control = AssetDatabase.LoadAssetAtPath<Texture2D>(SampleAssets+"/GroundWeights.asset");
                var dressing = AssetDatabase.LoadAssetAtPath<Texture2D>(SampleAssets+"/GroundDressing.asset");
                var seam = new WorldOriginEdges(centerMesh,control,dressing);

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
                var definitions = new List<BiomeWorldStreaming.Tile>();
                var builds = new List<AssetBundleBuild>();
                string palettePath = root+"/Palette.mat";
                // Own the common texture and shader in a single bundle across all 20 areas.
                var paletteMaterial = new Material(groundReference.shader);
                var painted = LoadPaintedDetail();
                paletteMaterial.SetTexture("_PaintedDetail",painted);
                PersistWorldAsset(paletteMaterial,palettePath);
                builds.Add(new AssetBundleBuild { assetBundleName=SharedBundle,
                    assetNames=new[] { palettePath,AssetDatabase.GetAssetPath(groundReference.shader),AssetDatabase.GetAssetPath(painted) } });

                for (int z=WorldMinZ;z<=WorldMaxZ;z++)
                    for (int x=WorldMinX;x<=WorldMaxX;x++)
                    {
                        string key = $"tile-{x-WorldMinX}-{z-WorldMinZ}";
                        Vector2 tileCenter = new Vector2(x*MapSize,z*MapDepth);
                        var bounds = new Rect(tileCenter-new Vector2(MapSize,MapDepth)*.5f,new Vector2(MapSize,MapDepth));
                        string path = x==0 && z==0 ? centerPath : BuildExtensionPrefab(
                            EnsureWorldFolder(root,key),bounds,seam,groundReference,groveReference,x,z);
                        string bundle = key+".bundle";
                        definitions.Add(new BiomeWorldStreaming.Tile { bounds=bounds,prefabPath=path,
                            resource=new BundleResourceDefinition { key=key,relativeFile=bundle,assetName=path.ToLowerInvariant() } });
                        builds.Add(new AssetBundleBuild { assetBundleName=bundle,assetNames=new[] { path } });
                    }
                AssetDatabase.SaveAssets();
                var palette = new BundleResourceDefinition { key="palette",relativeFile=SharedBundle,assetName=palettePath.ToLowerInvariant() };
                string bundleRoot = null;
                if (webOutput!=null)
                {
                    bundleRoot = WorldBundleStaging(sample);
                    Directory.CreateDirectory(bundleRoot);
                    var manifest = BuildPipeline.BuildAssetBundles(bundleRoot,builds.ToArray(),
                        BuildAssetBundleOptions.ChunkBasedCompression|BuildAssetBundleOptions.StrictMode,BuildTarget.WebGL);
                    if (!manifest) throw new InvalidOperationException("Biome world bundle build failed.");
                    DescribeBundle(palette,bundleRoot);
                    foreach (var tile in definitions)
                    {
                        DescribeBundle(tile.resource,bundleRoot);
                        var deps = manifest.GetAllDependencies(tile.resource.relativeFile);
                        if (deps.Length!=1 || deps[0]!=SharedBundle)
                            throw new InvalidOperationException("Unexpected bundle dependencies for "+tile.resource.relativeFile);
                    }
                }

                Camera camera = new GameObject("Portrait Camera",typeof(Camera),typeof(AutumnFoothillsCamera),
                    typeof(BiomeWorldStreaming)).GetComponent<Camera>();
                camera.tag = "MainCamera";
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = background;
                camera.orthographic = true;
                camera.orthographicSize = cameraSize;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.transform.SetPositionAndRotation(cameraPosition,cameraRotation);
                camera.GetComponent<BiomeWorldStreaming>().Configure(WorldBounds,definitions.ToArray(),palette);
                string scenePath = $"Assets/Game/Scenes/{sample.Id}World.unity";
                if (!EditorSceneManager.SaveScene(scene,scenePath)) throw new IOException("Could not save "+scenePath);
                if (webOutput==null) return;

                BuildExpandedPlayer(webOutput,scenePath,builds.Select(build=>Path.Combine(bundleRoot,build.assetBundleName)));
            }
            finally { activeSample = null; }
        }

        private static string WorldBundleStaging(BiomeSample sample) =>
            Path.GetFullPath(Path.Combine(Application.dataPath,"../../.tmp/biome-world-bundles",sample.Id));

        private static void BuildExpandedPlayer(string output,string scene,IEnumerable<string> files,bool fastStart = false)
        {
            BuildWebScene(output,scene,allowPreviewHttp:true,fastStart:fastStart);
            string destination = Path.Combine(output,"StreamingAssets",BundleFolder);
            Directory.CreateDirectory(destination);
            var versions = new List<string>();
            using var sha = SHA256.Create();
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                string copy = Path.Combine(destination, name);
                File.Copy(file, copy, true);
                using var stream = File.OpenRead(copy);
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                versions.Add("'" + Uri.EscapeDataString(name) + "?v=" + hash + "'");
            }
            // UnityCache otherwise revalidates every bundle even when HTTP permits reuse.
            string index = Path.Combine(output, "index.html");
            string html = File.ReadAllText(index);
            // Each URL changes independently. A map-only update can reuse the runtime.
            var startup = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(output, "Build")))
            {
                string name = Path.GetFileName(file);
                string literal = "\"/" + name + "\"";
                if (!html.Contains(literal) || !(name.EndsWith(".wasm") || name.EndsWith(".data") ||
                    name.EndsWith(".loader.js") || name.EndsWith(".framework.js"))) continue;
                using var stream = File.OpenRead(file);
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                string versioned = name + "?v=" + hash;
                html = html.Replace(literal, "\"/" + versioned + "\"");
                startup.Add("'Build/" + versioned + "'");
            }
            if (startup.Count != 4) throw new InvalidDataException("Expected four versioned Unity startup files");
            const string hook = "script.onload = () => {";
            if (!html.Contains(hook)) throw new InvalidDataException("Missing WebGL loader hook");
            string cache = "const bundles = new Set([" + string.Join(",", versions) + @"]);
      const startup = new Set([" + string.Join(",", startup) + @"].map(path => new URL(path, document.baseURI).href));
      config.cacheControl = url => {
        const asset = new URL(url, document.baseURI);
        if (startup.has(asset.href)) return 'immutable';
        const root = new URL('StreamingAssets/" + BundleFolder + @"/', document.baseURI).href;
        if (asset.href.startsWith(root) && bundles.has(asset.href.slice(root.length))) return 'immutable';
        return /\.(data|bundle)$/.test(asset.pathname) ? 'must-revalidate' : 'no-store';
      };
      ";
            File.WriteAllText(index, html.Replace(hook, cache + hook));
        }

        private static void DescribeBundle(BundleResourceDefinition resource,string directory)
        {
            string path = Path.Combine(directory,resource.relativeFile);
            using var file = File.OpenRead(path);
            using var hash = SHA256.Create();
            resource.sha256 = BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant();
            if (!BuildPipeline.GetCRCForAssetBundle(path,out resource.crc))
                throw new IOException("Could not read CRC for "+path);
        }

        private static string EnsureWorldFolder(string parent,string name)
        {
            string path = parent+"/"+name;
            if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent,name);
            return path;
        }

        private static T PersistWorldAsset<T>(T asset,string path) where T : UnityEngine.Object
        {
            T previous = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!previous)
            {
                AssetDatabase.CreateAsset(asset,path);
                return asset;
            }
            EditorUtility.CopySerialized(asset,previous);
            EditorUtility.SetDirty(previous);
            UnityEngine.Object.DestroyImmediate(asset);
            return previous;
        }

        private static string SaveWorldPrefab(GameObject root,string folder)
        {
            string path = folder+"/Tile.prefab";
            if (!PrefabUtility.SaveAsPrefabAsset(root,path)) throw new IOException("Could not save "+path);
            UnityEngine.Object.DestroyImmediate(root);
            return path;
        }

        private static Renderer AddWorldMesh(Transform tile,Mesh mesh,Material material,string folder)
        {
            var view = new GameObject(mesh.name,typeof(MeshFilter),typeof(MeshRenderer));
            view.transform.SetParent(tile,false);
            view.GetComponent<MeshFilter>().sharedMesh = folder==null ? mesh : PersistWorldAsset(mesh,folder+"/"+mesh.name+".asset");
            var renderer = view.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }
    }
}
