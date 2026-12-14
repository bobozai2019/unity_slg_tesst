"""Read-only comparison with the FourBiomesWorld art guide, revision 1.10.

Uses the active Unity import target and saved scene. No Play Mode or player build needed.
"""
import re
import subprocess
import sys

from four_biomes_inventory import (CITY_MASKS, CONSTRUCTION, FRONTIER_MODELS, GAME, REGIONAL_CITIES,
                                   ROOT, SCENE, TROOP, capture, validate_frontier_meshes,
                                   disk_paths, inspect, load, regions_for_tiles, require,
                                   validate_characters, canopy_palette, vegetation)

CITY = "Shared/PlayerCity/"
UNIT = "Shared/LocalBattle/"
ART = "Shared/Frontier/Resources/FourBiomesFrontier/"
LOOK = "Shared/TerrainLook/"
WORLD = "Biomes/FourBiomesWorld/"
# Type -> (width, height, template size). Footprints are defined separately in HexHomeLayout.
SIZES = {1: (1024, 888, 9), 7: (512, 442, 6), 9: (512, 490, 7), 14: (512, 390, 5),
         15: (512, 429, 6), 29: (400, 372, 3), 51: (333, 256, 3), 52: (304, 209, 3),
         53: (398, 281, 3)}
SIZES.update({n: (512, 512, 6) if n < 36 else (256, 256, 3) for n in CONSTRUCTION})
MASKS = CITY_MASKS
CONTENT = GAME + "Content/"

# Pass only the small non-tile path list. Keep the command under Windows command-line limits.
QUERY = r"""
using System.Linq;
using UnityEngine;
using UnityEditor;
var root = "Assets/Game/Content/";
var look = "Shared/TerrainLook/";
var world = "Biomes/FourBiomesWorld/";
var paths = new System.Collections.Generic.List<string> { __EXTRAS__ };
var errors = new System.Collections.Generic.List<string>();
var buildTypes = Enumerable.Range(Sanguo.Data.HexHomeLayout.FirstBuildType, Sanguo.Data.HexHomeLayout.BuildTypeCount)
    .Select(n => n + ":" + Sanguo.Data.HexHomeLayout.Size(n)).ToArray();
void Bind(string file, string slot, string wanted) {
    var m = AssetDatabase.LoadAssetAtPath<Material>(root+file);
    if (!m || !m.HasProperty(slot) || AssetDatabase.GetAssetPath(m.GetTexture(slot)) != root+wanted)
        errors.Add(file+" "+slot+" expected "+wanted);
}
bool CurrentFinish(Vector4 value) => value == new Vector4(0f,.8f,.75f,0f);
if (CurrentFinish(new Vector4(.65f,.8f,.75f,0f)))
    errors.Add("Legacy ground finish incorrectly accepted");
int shoreTiles=0;
for (int i=0; i<80; ++i) {
    var dir = world+"tile-"+i/10+"-"+i%10+"/";
    paths.Add(dir+"Land.asset");
    paths.Add(dir+"Shade.asset");
    if (!AssetDatabase.GetDependencies(root+dir+"Landscape.prefab", false).Contains(root+dir+"Land.mat"))
        errors.Add(dir+"Landscape.prefab missing local Land.mat");
    var shore = AssetDatabase.LoadAssetAtPath<Mesh>(root+dir+"ShoreCover.asset");
    if (shore) {
        shoreTiles++;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(root+dir+"Landscape.prefab");
        var lod = prefab.GetComponent<Sanguo.Streaming.BiomeTileLod>();
        var sections = new SerializedObject(lod).FindProperty("nearSections");
        var reed = prefab.GetComponentsInChildren<MeshRenderer>(true).SingleOrDefault(r=>r.name=="ShoreCover");
        if (!reed || reed.GetComponent<MeshFilter>().sharedMesh != shore ||
            AssetDatabase.GetAssetPath(reed.sharedMaterial)!=root+look+"Foliage.mat" ||
            !Enumerable.Range(0,sections.arraySize).Any(n=>sections.GetArrayElementAtIndex(n).objectReferenceValue==reed))
            errors.Add(dir+"ShoreCover expected local mesh, Foliage.mat and nearSections");
    }
    var paint = AssetDatabase.LoadAssetAtPath<Material>(root+dir+"Land.mat");
    if (!paint || paint.shader.name!="Sanguo/TerrainLab/Baked" ||
        !paint.HasProperty("_Finish") || !CurrentFinish(paint.GetVector("_Finish")))
        errors.Add(dir+"Land.mat expected LabGround _Finish=(0,0.8,0.75,0)");
    Bind(dir+"Land.mat", "_Map", dir+"Land.asset");
    Bind(dir+"Land.mat", "_Shade", dir+"Shade.asset");
    Bind(dir+"Land.mat", "_Brush", look+"SurfaceDetail.asset");
}
if (shoreTiles==0) errors.Add("Missing ShoreCover layer");
Bind(look+"Foliage.mat", "_Atlas", look+"Canopy.asset");
Bind(world+"Overview.mat", "_MainTex", world+"Overview.asset");
var textures = paths.Select(path => {
    var t = AssetDatabase.LoadAssetAtPath<Texture2D>(root+path);
    if (!t) return new []{path, "missing"};
    var wrap = t.wrapModeU == t.wrapModeV ? t.wrapModeU.ToString() : "mixed";
    return new []{path, t.width+"x"+t.height, t.isDataSRGB?"sRGB":"linear",
                  t.mipmapCount.ToString(), t.filterMode.ToString(), wrap,
                  t.isReadable?"readable":"GPU", t.format.ToString()};
}).ToArray();
var models = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith(root+"Shared/Frontier/Resources/FourBiomesFrontier/") && p.EndsWith(".fbx"));
var definitions = AssetDatabase.LoadAssetAtPath<TextAsset>(root+"Definitions/SystemCity/Frontier.json");
var cities = Sanguo.Data.SystemCityRoster.Read(definitions.text)
    .Select(plan => new Sanguo.Data.SystemCityGeometry(plan)).ToDictionary(c => c.Art ?? "Frontier");
var meshes = models.SelectMany(fbx => AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().Select(m => {
    string key = System.IO.Path.GetFileNameWithoutExtension(fbx);
    if (!m.isReadable || !m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)
        || !m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0))
        errors.Add(fbx+" "+m.name+" needs Read/Write, vertex colors and UV0");
    else if (m.name=="Citadel") {
        // Test the same FBX axis and scale mapping as FrontierView.Project against each walkable polygon.
        var city = cities[key];
        var vertices = m.vertices;
        foreach (var part in city.Parts) {
            if (part.Kind!=Sanguo.Data.RegionKind.Wall && part.Kind!=Sanguo.Data.RegionKind.Stair) continue;
            foreach (var point in part.Polygon) {
                var local = (city.Center-point)/city.HorizontalScale;
                float h = part.Kind==Sanguo.Data.RegionKind.Wall ? 4f : (part.Height(point)>2 ? 4.002f : .065f);
                var expected = new Vector3(local.x,h,local.y);
                if (!vertices.Any(v => (v-expected).sqrMagnitude<1e-6f))
                    errors.Add(key+" no imported vertex at "+part.Id+" "+expected);
            }
        }
    }
    return new { model=key, name=m.name, triangles=(long)m.GetIndexCount(0)/3 };
})).ToArray();
return new {target=EditorUserBuildSettings.activeBuildTarget.ToString(),textures,meshes,buildTypes,errors=errors.ToArray()};
"""


def expected_textures(tiles):
    # PNG compression is platform dependent. Native map assets have an explicit format.
    result = {}

    def add(path, w, h, color="sRGB", filtering="Bilinear", wrap="Clamp", fmt=None, mip=True):
        levels = max(w, h).bit_length() if mip else 1
        spec = [f"{w}x{h}", color, str(levels), filtering, wrap, "GPU"]
        result[path] = spec + ([fmt] if fmt else [])

    add(WORLD + "Overview.asset", 768, 1280, filtering="Trilinear", fmt="RGB565")
    add(LOOK + "Canopy.asset", 1024, 256, fmt="RGBA32")
    add(LOOK + "SurfaceDetail.asset", 512, 512, "linear", "Trilinear", "Repeat", "RGBA32")
    for model in FRONTIER_MODELS:
        add(ART + model + "Paint.png", 1024, 1024, filtering="Trilinear")
    add(UNIT + "LocalArms.png", 1024, 1024, mip=False)
    add(UNIT + "LocalArchers.png", 1024, 1024, mip=False)
    add(CITY + "MapIcons.png", 256, 192)
    for n, (w, h, _) in SIZES.items():
        add(f"{CITY}{n}.png", w, h)
        if n in MASKS:
            add(f"{CITY}Team{n}.png", w, h, "linear")
    for tile in tiles:
        add(WORLD + tile + "/Land.asset", 384, 512, fmt="RGBA32")
        add(WORLD + tile + "/Shade.asset", 192, 256, "linear", fmt="RGBA32")
    return result


def check_imports(data, expected):
    errors = list(data["errors"])
    if data["buildTypes"] != [f"{n}:{SIZES[n][2]}" for n in CONSTRUCTION]:
        errors.append(f"Unexpected build menu types or sizes: {data['buildTypes']}")
    validate_frontier_meshes(data["meshes"])
    actual = {path: row for path, *row in data["textures"]}
    require(len(actual) == len(data["textures"]), "Duplicate texture in Unity response")
    require(not (actual.keys() - expected.keys()), "Unexpected texture in Unity response")
    for path, want in expected.items():
        got = actual.get(path, ["missing"])
        if got[:len(want)] != want or len(got) != 7:
            errors.append(f"{path} expected {' '.join(want)}, found {' '.join(got)}")
    require(not errors, "\n".join(errors))


def check_saved_scene(scene, extras):
    # Match actual array indices, including empty slots. A GUID elsewhere is insufficient.
    files = {}
    for name, spec in extras.items():
        if name.endswith(".png"):
            row = inspect(CONTENT + name)
            require(row["spec"].replace(" × ", "x") == spec[0], "PNG canvas " + name)
            files[row["path"]] = row
    for key, slots in (("art", {n: f"{CITY}{n}.png" for n in SIZES}),
                       ("teamMasks", {n: f"{CITY}Team{n}.png" for n in MASKS})):
        block = re.search(rf"^  {key}:\n((?:  - .+\n)+)", scene, re.M)
        require(block, "Missing array " + key)
        rows = block[1].splitlines()
        for i, name in slots.items():
            item = files[CONTENT + name]
            require(i < len(rows) and f"fileID: 2800000, guid: {item['guid']}," in rows[i],
                    f"{key}[{i}] expected {name}")
            item["state"] = 2  # Same scene dependency classification as the inventory.
        require(all(i in slots or row.strip() == "- {fileID: 0}" for i, row in enumerate(rows)),
                f"Unspecified non-empty {key} slot. Review the guide and bindings.")
    for key, name in (("initial", CITY + "Initial.json"), ("mapIcons", CITY + "MapIcons.png"),
                      ("frontier", "Definitions/SystemCity/Frontier.json"),
                      ("atlas", UNIT + "LocalArms.png"), ("frames", UNIT + "LocalArmsFrames.json")):
        row = files.get(CONTENT + name) or inspect(CONTENT + name)
        file_id = "2800000" if name.endswith(".png") else "4900000"
        binding = re.findall(rf"^  {key}: .*?fileID: (\d+), guid: (\w+),", scene, re.M)
        require(binding == [(file_id, row["guid"])], f"{key} expected {name}")
    plan = load(CONTENT + "Definitions/SystemCity/Frontier.json")
    cities = plan["regionalCities"]
    require(len(cities) == len(REGIONAL_CITIES) and {c["art"]: c["displayName"] for c in cities} == REGIONAL_CITIES,
            "Regional city names or art keys do not match the three imported models")
    require((plan.get("horizontalScale"), plan["gateWidth"], plan["stairLength"], plan["stairWidth"])
            == (2, 2.4, 5.6, 2), "Frontier art requires XZ scale 2 on the original gate and stairs")
    for row in load(CONTENT + CITY + "Initial.json")["buildings"]:
        n = row["type"]
        require(n in (*SIZES, 6, 8) and row["size"] == (0 if n in (6, 8) else SIZES[n][2]),
                f"Initial.json type {n} size {row['size']}")
    files.update({p: inspect(p) for p in disk_paths(TROOP) if p.endswith((".png", ".tpsheet"))})
    actors = validate_characters(files)
    require(set(actors["types"]) | set(actors["constructible"]) == set(SIZES),
            "Visible building types differ from the guide")


def check_saved_trees(tiles):
    colors = canopy_palette()
    trees = near = far = 0
    for key in tiles:
        folder = CONTENT + WORLD + key + "/"
        prefab = (ROOT / folder / "Landscape.prefab").read_text(encoding="utf-8")
        specs = {}
        for mesh in (ROOT / folder).glob("*.asset"):
            if mesh.name.startswith(("Grove", "TreeSilhouettes", "GroundCover", "ShoreCover")):
                row = inspect(folder + mesh.name)
                require("guid: " + row["guid"] + "," in prefab, "Unbound mesh " + row["path"])
                specs[mesh.name] = row["spec"]
        x, z = map(int, key.split("-")[1:])
        seen, _, count, _ = vegetation(folder, x // 4 + 2 * (z // 5), specs, colors, require_marked=True)
        trees += sum(seen)
        near += count
        far += specs["TreeSilhouettes.asset"]
    return trees, near, far


def main():
    scene = (ROOT / SCENE).read_text(encoding="utf-8-sig")
    tiles = regions_for_tiles(scene)
    require(set(tiles) == {f"tile-{x}-{z}" for x in range(8) for z in range(10)},
            "Expected 8 x 10 Landscape tiles")
    paths = re.findall(r"^\s*prefabPath: (\S+)", scene, re.M)
    require(sorted(paths) == sorted(f"Assets/Game/Content/{WORLD}{tile}/Landscape.prefab" for tile in tiles),
            "Unexpected Landscape prefab path or duplicate tile")
    extras = expected_textures([])
    data = capture(QUERY.replace("__EXTRAS__", ", ".join(f'"{p}"' for p in extras)))
    expected = expected_textures(tiles)
    check_imports(data, expected)
    check_saved_scene(scene, extras)
    trees, near, far = check_saved_trees(tiles)
    print(f"PASS {data['target']}: {len(expected)} textures, {len(tiles)} tile materials, "
          f"2 additional texture bindings, {len(data['meshes'])} Frontier meshes, {len(SIZES)} building types, "
          f"{len(MASKS)} masks, 240 frames.")
    print("Saved assets only. Check visuals, device performance and distribution rights separately.")
    print(f"Verified {trees} marked roots, {near} near and {far} matching far canopy triangles.")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    try:
        main()
    except (KeyError, OSError, RuntimeError, TypeError, ValueError, subprocess.SubprocessError) as exc:
        sys.exit(f"FAIL: {exc}")
