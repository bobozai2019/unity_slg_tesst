// Run from sanguo with unity command script eval --file ../tools/art/capture_ground_candidates.cs --timeout 300
// Branches are swapped only inside this preview's world instance. No prefabs or assets are saved.
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Sanguo.Editor;
using Object = UnityEngine.Object;

var outRoot = Path.GetFullPath("../artifacts/tests/" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-ground-comparison");
var sources = Path.GetFullPath("../asset-sources/Terrain/FourBiomesWorld/GroundNoise");
var categories = new[] { "Macro", "Meadow", "Sand", "Snow", "Rock" };
const int last = 8;
var builder = typeof(AutumnFoothillsBuilder);
var flags = BindingFlags.Static | BindingFlags.NonPublic;
var instance = BindingFlags.Instance | BindingFlags.NonPublic;
var capture = builder.GetMethod("CaptureFrame", flags);
var active = builder.GetField("activeSample", flags);
var saved = active.GetValue(null);
var rt = builder.GetNestedType("CombinedRegion", BindingFlags.NonPublic);
var lookType = builder.GetNestedType("LookBake", BindingFlags.NonPublic);
var regionNames = new[] { "Bamboo", "RedOasis", "RiceCountry", "SnowPass" };
var tiles = new[] { new[]{(6,4),(6,5)}, new[]{(1,2)}, new[]{(6,4)}, new[]{(6,5)}, new[]{(5,2)} };
var views = new[] { (660f,480f,33f), (-16f,-18f,21f), (653f,382f,22f), (662f,598f,22f), (493f,9f,10f) };
var oldRoad = Shader.GetGlobalFloat("_HillRoadActive");
var records = new List<string>();
if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
    throw new InvalidOperationException("Wait for the editor to become idle.");
var preview = EditorSceneManager.NewPreviewScene();
var allocated = new List<Object>();
try
{
    Shader.SetGlobalFloat("_HillRoadActive", 0);
    var go = EditorUtility.CreateGameObjectWithHideFlags("Ground view", HideFlags.HideAndDontSave, typeof(Camera));
    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, preview);
    var cam = go.GetComponent<Camera>();
    cam.enabled = false;
    cam.scene = preview;
    cam.clearFlags = CameraClearFlags.SolidColor;
    cam.backgroundColor = Color.magenta;
    cam.orthographic = true;
    cam.aspect = 1;
    cam.allowHDR = cam.allowMSAA = false;
    cam.transform.rotation = Quaternion.LookRotation(new Vector3(-29,-46.9f,44));
    var regions = Array.CreateInstance(rt, 4);
    for (int k = 0; k < 4; k++)
        regions.SetValue(Activator.CreateInstance(rt, builder.GetField(regionNames[k], flags).GetValue(null), k%2, k/2), k);
    var world = Activator.CreateInstance(builder.GetNestedType("CombinedLandscape", BindingFlags.NonPublic), new object[]{regions});
    var maps = world.GetType().GetProperty("NoiseMaps").GetValue(world);
    foreach (string category in categories)
    {
        var folder = Path.Combine(outRoot, category);
        Directory.CreateDirectory(folder);
        var idx = Array.IndexOf(categories, category);
        var (cx, cz, half) = views[idx];
        cam.orthographicSize = half;
        cam.transform.position = new Vector3(cx, 1, cz) - cam.transform.forward * 185;
        var field = (byte[])maps.GetType().GetField(category.ToLowerInvariant(), instance).GetValue(maps);
        var original = (byte[])field.Clone();
        var subset = new List<(GameObject view, Material mat, object look, object profile)>();
        foreach (var (x,z) in tiles[idx])
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Game/Content/Biomes/FourBiomesWorld/tile-{x}-{z}/Landscape.prefab");
            var view = (GameObject)PrefabUtility.InstantiatePrefab(asset, preview);
            var parts = view.GetComponentsInChildren<MeshRenderer>();
            var ground = parts.Single(r => r.sharedMaterial.shader.name == "Sanguo/TerrainLab/Baked");
            foreach (var r in parts) r.enabled = r == ground;
            var mat = new Material(ground.sharedMaterial);
            allocated.Add(mat);
            mat.SetVector("_Canopy", Vector4.zero);
            ground.sharedMaterial = mat;
            var region = regions.GetValue(x/4 + z/5*2);
            var profile = rt.GetField("sample").GetValue(region);
            active.SetValue(null, profile);
            var source = ((Array)rt.GetField("tiles").GetValue(region)).GetValue(x%4, z%5);
            var look = Activator.CreateInstance(lookType, ground.GetComponent<MeshFilter>().sharedMesh, source, world);
            lookType.GetMethod("BuildWorldGeometry", instance).Invoke(look, null);
            subset.Add((view,mat,look,profile));
        }
        for (int number = 0; number <= last; ++number)
        {
            if (number > 0)
            {
                string path = Path.Combine(sources, "Candidates", category, $"{number:00}.png");
                var png = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    if (!png.LoadImage(File.ReadAllBytes(path)) || png.width != 512 || png.height != 512)
                        throw new InvalidDataException(path);
                    var values = png.GetPixels32();
                    for (int n = 0; n < field.Length; n++) field[n] = values[n].r;
                }
                finally { Object.DestroyImmediate(png); }
            }
            foreach (var item in subset)
            {
                active.SetValue(null, item.profile);
                foreach (string channel in new[]{"Land","Shade"})
                {
                    var tex = (Texture2D)lookType.GetMethod("Bake"+channel, instance).Invoke(item.look, null);
                    allocated.Add(tex);
                    item.mat.SetTexture(channel=="Land" ? "_Map" : "_Shade", tex);
                }
            }
            var dest = Path.Combine(folder, $"{number:00}.png");
            if (File.Exists(dest)) throw new IOException("Duplicate capture " + dest);
            capture.Invoke(null, new object[]{cam,dest,480,480});
        }
        original.CopyTo(field,0);
        foreach (var item in subset) Object.DestroyImmediate(item.view);
        foreach (var obj in allocated) Object.DestroyImmediate(obj);
        allocated.Clear();
        records.Add($"{category} ({cx},{cz}) H={half} n={last+1}");
    }
}
finally
{
    active.SetValue(null, saved);
    Shader.SetGlobalFloat("_HillRoadActive",oldRoad);
    EditorSceneManager.ClosePreviewScene(preview);
    foreach (var obj in allocated) if (obj) Object.DestroyImmediate(obj);
}
return new { outRoot, records };
