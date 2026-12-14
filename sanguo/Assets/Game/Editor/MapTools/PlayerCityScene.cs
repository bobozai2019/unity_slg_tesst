using System.Linq;
using System.IO;
using System.Security.Cryptography;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        // Preview the saved scene without regenerating its terrain or replacing scene edits.
        private static string[] SavedWorldBundles(string explicitFolder)
        {
            string root = Path.GetFullPath("../artifacts/builds/web");
            var folders = string.IsNullOrWhiteSpace(explicitFolder)
                ? Directory.GetDirectories(root,"*-world-landscape").OrderByDescending(path => path)
                    .Select(path => Path.Combine(path,CombinedId,"StreamingAssets",BundleFolder))
                : new[] { explicitFolder }.AsEnumerable();
            var scene = File.ReadAllText(CombinedScene);
            using var sha = SHA256.Create();
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                var files = Directory.GetFiles(folder,"*.bundle");
                if (files.Length != 81) continue;
                bool current = true;
                foreach (string file in files)
                {
                    using var stream = File.OpenRead(file);
                    string hash = System.BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
                    if (scene.Contains("sha256: " + hash)) continue;
                    current = false;
                    break;
                }
                if (current) return files;
            }
            throw new InvalidDataException("Rebuild the 81 bundles for the current FourBiomesWorld scene.");
        }

        public static void BuildPlayerCityPreview()
        {
            string output = System.Environment.GetEnvironmentVariable("SANGUO_COMBINED_BIOME_WEB");
            string bundles = System.Environment.GetEnvironmentVariable("SANGUO_CITY_BUNDLES");
            if (string.IsNullOrWhiteSpace(output))
                throw new System.InvalidOperationException("Set SANGUO_COMBINED_BIOME_WEB.");
            BuildSavedWorldWeb(output, bundles);
        }

        public static void InstallWorldTroops()
        {
            var scene = EditorSceneManager.OpenScene(CombinedScene);
            BindWorldTroops(Object.FindAnyObjectByType<BiomeWorldStreaming>().GetComponent<Camera>());
            if (!EditorSceneManager.SaveScene(scene)) throw new System.IO.IOException(CombinedScene);
        }

        private static void BindWorldTroops(Camera camera)
        {
            const string folder = "Assets/Game/Content/Shared/LocalBattle/";
            var troops = camera.GetComponent<WorldTroops>();
            if (!troops) troops = camera.gameObject.AddComponent<WorldTroops>();
            troops.atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "LocalArms.png");
            troops.frames = AssetDatabase.LoadAssetAtPath<TextAsset>(folder + "LocalArmsFrames.json");
            troops.template = AssetDatabase.LoadAssetAtPath<Material>(folder + "LocalArms.mat");
            if (!troops.atlas || !troops.frames || !troops.template) throw new System.IO.IOException(folder);
            EditorUtility.SetDirty(troops);
        }

        public static void InstallCity()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Game/Content/Shared/PlayerCity" }))
            {
                if (AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) is not TextureImporter importer)
                    continue;
                if (importer.textureType == TextureImporterType.Default && importer.mipmapEnabled &&
                    importer.maxTextureSize == 1024) continue;
                importer.textureType = TextureImporterType.Default;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = true;
                if (importer.assetPath.Contains("/Team")) importer.sRGBTexture = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaIsTransparency = true;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
            }
            var scene = EditorSceneManager.OpenScene(CombinedScene);
            AttachPlayerCity(Object.FindAnyObjectByType<BiomeWorldStreaming>().GetComponent<Camera>());
            if (!EditorSceneManager.SaveScene(scene)) throw new System.IO.IOException(CombinedScene);
        }

        private static void AttachPlayerCity(Camera camera)
        {
            const string folder = "Assets/Game/Content/Shared/PlayerCity/";
            T Load<T>(string file) where T : Object =>
                AssetDatabase.LoadAssetAtPath<T>(folder + file) ?? throw new System.IO.FileNotFoundException(file);
            var city = camera.GetComponent<PlayerCity>();
            if (!city) city = camera.gameObject.AddComponent<PlayerCity>();
            camera.GetComponent<BiomeWorldStreaming>().EnableCityZoom();
            city.initial = Load<TextAsset>("Initial.json");
            city.sites = Load<TextAsset>("Sites.bytes");
            city.navigation=AssetDatabase.LoadAssetAtPath<Sanguo.Navigation.PrebakedNavigationCatalog>(BiomeRegionBuilder.Catalog)
                ?? throw new FileNotFoundException(BiomeRegionBuilder.Catalog);
            city.frontier = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Definitions/SystemCity/Frontier.json")
                ?? throw new FileNotFoundException("Frontier.json");
            city.font = Load<Font>("NotoSansSC-Medium.ttf");
            city.surface = Load<Shader>("City.shader");
            city.mapIcons = Load<Texture2D>("MapIcons.png");
            city.teamMasks = new Texture2D[40];
            foreach (int type in new[] { 1, 7, 9, 14 })
                city.teamMasks[type] = Load<Texture2D>($"Team{type}.png");
            city.art = new Texture2D[54];
            foreach (int type in new[] { 1, 7, 9, 14, 15, 29, 51, 52, 53 })
                city.art[type] = Load<Texture2D>(type + ".png");
            foreach (int type in Enumerable.Range(Sanguo.Data.HexHomeLayout.FirstBuildType, Sanguo.Data.HexHomeLayout.BuildTypeCount))
            {
                city.art[type] = Load<Texture2D>(type + ".png");
                city.teamMasks[type] = Load<Texture2D>($"Team{type}.png");
            }
            EditorUtility.SetDirty(city);
            BindWorldTroops(camera);
        }
    }
}
