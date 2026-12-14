"""Audit FourBiomesWorld from Unity dependencies and the preview terrain manifest. No Unity writes."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from datetime import date
import hashlib
import json
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys

from asset_lookup import ROOT, read_guid

sys.path.insert(0, str(ROOT / "tools/web"))
from launch_city import latest_landscape
from check_world_landscape import check as check_landscape

BASE = "Assets/Game/Content/"
GAME = "sanguo/Assets/Game/"
MAP = GAME + "Editor/MapTools/"
VIEW = GAME + "Runtime/Presentation/"
MASTER = "asset-sources/Terrain/FourBiomesWorld/"
CITY = "asset-sources/PlayerCity/"
TROOP = "asset-sources/Units/FourBiomesLocalBattle/"
INK = "asset-sources/Terrain/AutumnFoothills/"
SCENE = GAME + "Scenes/FourBiomesWorld.unity"
STATUS = ["主图地块", "共享包", "场景依赖", "动态资源", "着色器引用", "原始地块", "画质样板", "单境与样例", "待核用途", "制作与来源"]
REGIONS = ["溪谷林地", "赤岩绿洲", "秋水稻乡", "雪地山口"]
DIRS = ["BambooCreekValley", "RedMesaOasis", "AutumnRiceWaterways", "SnowboundMountainPass"]
TREES = ["阔叶", "黄绿树", "棕榈", "竹丛", "云杉", "落叶松", "枫树", "垂柳", "冷杉", "矮杉", "胡杨", "旱灌"]
GROUND = ["蕨", "青草", "芦苇", "枯草"]
TRIS = [89, 89, 48, 84, 80, 80, 89, 119, 80, 80, 47, 89]
BUILDINGS = {1: "市政厅", 7: "工人小屋", 9: "兵营", 14: "医院", 15: "仓库", 29: "公告牌",
             51: "绿植 A", 52: "绿植 B", 53: "绿植 C"}
CONSTRUCTION = {30: "集市", 31: "客栈", 32: "书院", 33: "磨坊", 34: "农庄", 35: "染坊",
                36: "茶亭", 37: "水井", 38: "鼓楼", 39: "花圃"}
CITY_MASKS = (1, 7, 9, 14, *CONSTRUCTION)
CONSTRUCTION_LEDGER = CITY + "Construction/r1/C8.json"
STARTER_LEDGER = CITY + "Starter/r1/C8.json"
REGIONAL_CITIES = {"Snow": "霜岭城", "Dune": "赤砂城", "Grove": "青篁城"}
FRONTIER_MODELS = ("Frontier", *REGIONAL_CITIES)
REGION_LEDGER = MASTER + "Frontier/Regions/C8.json"

# Query the saved scene without opening it. Tile paths, explicit bundle entries and
# Resources.Load are not fully represented by GetDependencies(scene) alone.
QUERY = r"""using System.Linq;
var s="Assets/Game/Scenes/FourBiomesWorld.unity";
var root="Assets/Game/Content/Biomes/FourBiomesWorld/";
var shared="Assets/Game/Content/Shared/";
var tiles=System.Text.RegularExpressions.Regex.Matches(System.IO.File.ReadAllText(s),@"prefabPath: (\S+\.prefab)").Cast<System.Text.RegularExpressions.Match>().Select(m=>m.Groups[1].Value).ToArray();
var pp=root+"Palette.mat";
var pp2=new []{"LabGround.shader","LabStone.shader","LabTrees.shader","LabFoliage.shader","Stone.mat","Trees.mat","Foliage.mat","SurfaceDetail.asset","Canopy.asset"}.Select(n=>shared+"TerrainLook/"+n).Append(pp).ToArray();
var frontier=AssetDatabase.GetAllAssetPaths().Where(x=>x.Contains("/Resources/FourBiomesFrontier/")).ToArray();
var scenes="Assets/Game/Scenes/";
var lab=AssetDatabase.GetDependencies(scenes+"Benchmarks/BiomeQualityLab.unity",true);
var solo=AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/Game/Content/Biomes/") && p.Contains("/World/") && p.EndsWith("/Tile.prefab")).ToArray();
var regional=AssetDatabase.GetDependencies(new[]{"AutumnRiceWaterways","SnowboundMountainPass","BambooCreekValley","RedMesaOasis","AutumnFoothills"}.SelectMany(n=>n=="AutumnFoothills"?new[]{scenes+n+".unity"}:new[]{scenes+n+".unity",scenes+n+"World.unity"}).Concat(solo).ToArray(),true);
var meshes=frontier.Where(p=>p.EndsWith(".fbx")).SelectMany(p=>AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().Select(m=>new {model=System.IO.Path.GetFileNameWithoutExtension(p),name=m.name,triangles=(long)m.GetIndexCount(0)/3})).ToArray();
var items=tiles.Select(path=>new {path, deps=AssetDatabase.GetDependencies(path,true)}).ToArray();
return new {regional,lab,meshes,version=Application.unityVersion, scene=AssetDatabase.GetDependencies(s,true), palette=AssetDatabase.GetDependencies(pp2,true), frontier, items, sources=AssetDatabase.GetDependencies(tiles.Select(p=>p.Replace("Landscape.prefab","Tile.prefab")).ToArray(),true)};"""


def require(condition, message):
    if not condition:
        raise ValueError(message)


def capture(query=QUERY):
    executable = shutil.which("unity")
    require(executable, "Unity CLI not found on PATH")

    def unity(*args):
        result = subprocess.run([executable, *args], cwd=ROOT / "sanguo",
                                capture_output=True, encoding="utf-8", timeout=180)
        if result.returncode:
            raise RuntimeError(result.stderr or result.stdout[:1000])
        return json.loads(result.stdout)

    instances = unity("status", "--format", "json")["data"]["instances"]
    require(any(Path(i["projectPath"]) == ROOT / "sanguo" and i["state"] == "ready"
                for i in instances), "Open the sanguo project and wait for ready")
    before = unity("command", "console", "status", "--json")
    require(not before["groundTruth"]["compilationFailed"], "Unity compilation failed")
    deps = unity("command", "script", "eval", query, "--json", "--timeout", "130")
    after = unity("command", "console", "status", "--json")
    print("Unity console", after["groundTruth"])
    if after["counts"]["error"] > before["counts"]["error"]:
        print(unity("command", "console", "get", "--since", str(before["cursor"]), "--level", "error", "--json"))
    return deps


def load(path):
    return json.loads((ROOT / path).read_text(encoding="utf-8-sig"))


def digest(path):
    with (ROOT / path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def disk_paths(directory):
    return {p.relative_to(ROOT).as_posix() for p in (ROOT / directory).rglob("*")
            if p.is_file() and p.suffix != ".meta" and "__pycache__" not in p.parts}


def content(paths):
    return {"sanguo/" + p for p in paths if p.startswith(BASE)}


def regions_for_tiles(scene):
    # Preserve world-space coordinates, including negative origins.
    pattern = r"x: (-?\d+)\s+y: (-?\d+)\s+width: (\d+)\s+height: (\d+)\s+prefabPath: .+?/(tile-\d+-\d+)/Landscape.prefab"
    return {key: list(map(int, (x, z, w, h))) for x, z, w, h, key in re.findall(pattern, scene)}


def classify(data):
    tiles = defaultdict(list)
    for item in data["items"]:
        key = Path(item["path"]).parent.name
        for file in content(item["deps"]):
            tiles[file].append(key)
    groups = [set(tiles), content(data["palette"]), content(data["scene"]), content(data["frontier"])]
    live = set.union(*groups)
    expected = {"Frontier.shader"} | {key + suffix for key in FRONTIER_MODELS for suffix in (".fbx", "Paint.png")}
    require({Path(p).name for p in groups[3]} == expected, "Review Frontier Resources binding")
    groups[0] -= groups[1]
    require(sum(map(len, groups)) == len(live), "Overlapping runtime groups")
    includes = set()
    for path in live:
        if path.endswith(".shader"):
            for file in re.findall(r'#include\s+"([^"/]+\.hlsl)"', (ROOT / path).read_text(encoding="utf-8-sig")):
                includes.add(str(Path(path).parent.as_posix()) + "/" + file)
    regional = content(data["regional"])
    for name in DIRS:
        file = BASE + "Biomes/" + name + "/World/Palette.mat"
        text = (ROOT / GAME / "Scenes" / (name + "World.unity")).read_text(encoding="utf-8-sig")
        if "assetName: " + file.lower() in text:
            regional.add("sanguo/" + file)
    groups += [includes, content(data["sources"]), content(data["lab"]), regional]
    # Additional project folders are for reconciliation only. Their presence is not a runtime reference.
    extras = set()
    for directory in ["Biomes/FourBiomesWorld", "Biomes/AutumnFoothills", "Shared/PlayerCity",
                      "Shared/LocalBattle", "Shared/TerrainLook", "Shared/Frontier", "Definitions/SystemCity",
                      *("Biomes/" + d for d in DIRS)]:
        extras.update(disk_paths("sanguo/" + BASE + directory))
    sources = set.union(*(disk_paths(d) for d in (MASTER, CITY, TROOP, INK)))
    groups += [extras, sources]
    status = {}
    for code, files in enumerate(groups):
        for file in files:
            status.setdefault(file, code)
    return status, tiles


def provenance(path, state):
    name = Path(path).name
    if state == 9:
        if path.startswith(CITY + "Construction/"):
            return "内城建造原稿", CONSTRUCTION_LEDGER, "项目生成"
        if path.startswith(CITY + "Starter/"):
            return "起始城美术原稿", STARTER_LEDGER, "项目生成"
        if path.startswith(CITY):
            return "来源与许可", CITY + "README.md", "见来源记录"
        if path.startswith(TROOP):
            ledger = "Archers/C8.json" if "/Archers/" in path else "C8.json"
            return "部队源片", TROOP + ledger, "项目原创"
        if path.startswith(INK):
            return "地表笔触源稿", INK + "MeadowSurfaceInk-record.json", "项目生成"
        if "/Frontier/Regions/" in path:
            return "地域系统城", REGION_LEDGER, "项目原创"
        if "/Frontier/" in path:
            return "系统城与高地", MASTER + "Frontier/README.md", "项目原创"
        if "/QualityLab/" in path:
            return "地被母版", MASTER + "QualityLab/README.md", "项目生成"
        if path.startswith(MASTER + "GroundNoise/Candidates/"):
            return "地表纹理候选", MASTER + "GroundNoise/Candidates/README.md", "项目原创"
        if path.startswith(MASTER + "GroundNoise/"):
            fields = {"Macro.png": "地表大斑", "Meadow.png": "土草斑块", "Snow.png": "积雪团块",
                      "Sand.png": "沙地风纹", "Rock.png": "岩层断面"}
            return fields.get(name, "地表噪声源图"), MASTER + "GroundNoise/README.md", "项目原创"
        return "四境参考", MASTER + "README.md", "参考范围"
    if "/PlayerCity/" in path:
        if name.endswith(".ttf"):
            return "字体", CITY + "OFL.txt", "OFL"
        if re.fullmatch(r"(?:Team)?3\d\.png", name):
            return ("阵营遮罩" if name.startswith("Team") else "建筑彩图"), CONSTRUCTION_LEDGER, "项目生成"
        if name == "Initial.json":
            return "起始布局", CITY + "README.md", "项目原创"
        if name == "MapIcons.png":
            return "城标", STARTER_LEDGER, "项目原创"
        if re.fullmatch(r"(?:Team)?\d+\.png", name):
            cat = "阵营遮罩" if name.startswith("Team") else "建筑彩图"
            return cat, STARTER_LEDGER, "项目生成"
        return "玩家城", VIEW + "PlayerCityVisuals.cs", "项目内"
    if "/LocalBattle/" in path:
        if name.endswith((".png", ".json")):
            ledger = "Archers/C8.json" if name.startswith("LocalArchers") else "C8.json"
            return "部队图集与帧表", TROOP + ledger, "项目原创"
        return "部队渲染", VIEW + "LocalBattleRenderer.cs", "项目内"
    if "/Frontier/" in path:
        key = Path(path).stem.removesuffix("Paint")
        if key in REGIONAL_CITIES:
            return REGIONAL_CITIES[key], REGION_LEDGER, "项目原创"
        return "系统城与高地", MASTER + "Frontier/C8.json", "项目原创"
    if "/SystemCity/" in path:
        return "地形与配置", MAP + "PlayerCityScene.cs", "项目内"
    if name == "MeadowSurfaceInk.png":
        return "地表笔触", INK + "MeadowSurfaceInk-record.json", "项目生成"
    if name == "Canopy.asset":
        return "地被图集", MASTER + "QualityLab/README.md", "项目生成"
    if state == 6:
        return "独立样板", MAP + "BiomeQualityLabBake.cs", "项目内"
    if state in (5, 7, 8):
        entry = "AutumnFoothillsCombinedWorld.cs" if "/FourBiomesWorld/" in path else "AutumnFoothillsWorldBuilder.cs"
        return "地形源与单境", MAP + entry, "待复核" if state == 8 else "项目内"
    category, entry = "地表与材质", "FourBiomesSurfaceBake.cs"
    if name == "WebGround.asset":
        category, entry = "预览地表", "WebGroundBuilder.cs"
    elif name == "TreeSilhouettes.asset":
        category, entry = "林木", "FourBiomesCanopy.cs"
    elif name.startswith(("Grove", "Trees.", "LabTrees")):
        category, entry = "林木", "BiomeQualityLabTrees.cs"
    elif name.startswith(("RockAndBank", "RaisedRocks", "Stone.", "LabStone")):
        category, entry = "岩体与岸线", "BiomeQualityLabGeometry.cs"
    elif name=="ShoreCover.asset":
        category, entry = "中景岸草", "FourBiomesSurfaceBake.cs"
    elif name.startswith(("GroundCover", "Foliage.", "LabFoliage")):
        category, entry = "地被", "BiomeQualityLabGeometry.cs"
    elif name.startswith(("Terrain.", "Foothills.", "AutumnGatehouse", "BiomeLandmarks")):
        category, entry = "地形与地标", "AutumnFoothillsWorldBuilder.cs"
    elif "Overview" in name or name in ("Palette.mat", "Landscape.prefab"):
        category, entry = "概览与装配", "FourBiomesLandscapeBuild.cs"
    elif name == "SurfaceDetail.asset":
        category, entry = "碎石与笔触", "BiomeQualityLabGravel.cs"
    return category, MAP + entry, "项目内"


def inspect(path):
    file = ROOT / path
    guid = read_guid(ROOT, path) if path.startswith("sanguo/") else ""
    require(guid or path.startswith("asset-sources/"), "Missing GUID " + path)
    with file.open("rb") as stream:
        header = stream.read(4096)
    spec = ""
    if header.startswith(b"\x89PNG"):
        spec = "%d × %d" % struct.unpack_from(">II", header, 16)
    elif b"\nTexture2D:" in header:
        spec = "%s × %s" % tuple(re.search(b"m_" + key + rb": (\d+)", header)[1].decode()
                               for key in (b"Width", b"Height"))
    elif b"\nMesh:" in header:
        counts = re.findall(rb"\bindexCount: (\d+)", header)
        if counts and b"m_Shapes:" in header and set(re.findall(rb"topology: (\d+)", header)) == {b"0"}:
            spec = sum(map(int, counts)) // 3
    return dict(path=path, guid=guid, bytes=file.stat().st_size, sha=digest(path), spec=spec)


def vertices(path, stride, unit):
    text = (ROOT / path).read_text(encoding="utf-8")
    raw = bytes.fromhex(re.search(r"_typelessdata: ([a-fA-F0-9]+)", text)[1])
    require(len(raw) == int(re.search(r"m_VertexCount: (\d+)", text)[1]) * stride
            and len(raw) % (stride * unit) == 0, "Vertex format changed " + path)
    return raw


def grass_cell(raw, offset, folder):
    # LabFoliage reconstructs the full horizontal segment from UV0. Every card
    # must be vertical, use its entire atlas cell and fit the shader's 4-unit margin.
    a, b, c, d = (struct.unpack_from("<fff4xff", raw, offset + k * 24) for k in range(4))
    u, v = a[3:]
    n = int(u * 4)
    right = u + 244 / 1024
    require(0 <= n < 4 and u == (n * 256 + 6) / 1024 and v == 6 / 256 and
            b[3:] == (right, v) and c[3:] == (right, 1 - v) and d[3:] == (u, 1 - v),
            f"Ground UV {folder} card {offset // 96}")
    width2 = (a[0] - b[0]) ** 2 + (a[2] - b[2]) ** 2
    require(0 < width2 <= 4 ** 2 and a[0:3:2] == d[0:3:2] and b[0:3:2] == c[0:3:2],
            f"Ground span {folder} card {offset // 96}")
    return n


def check_creek_crown(raw, start, folder):
    # The six shoulder vertices must stay in lower, side and upper pairs.
    # Heights are relative to the last two vertices (tip and foot).
    heights = [struct.unpack_from("<f", raw, start + i * 16 + 4)[0] for i in range(8)]
    height = heights[6] - heights[7]
    require(height > 0, "Creek tree height " + folder)
    fractions = [(y - heights[7]) / height for y in heights[:6]]
    for a, b, expected in ((0, 3, .56), (1, 2, .68), (4, 5, .44)):
        require(abs((fractions[a] + fractions[b]) / 2 - expected) < .001 and
                abs(fractions[a] - fractions[b]) <= .095,
                f"Creek crown {folder} tree {start // 128}")


def canopy_faces(path, raw):
    text = (ROOT / path).read_text(encoding="utf-8")
    buf = bytes.fromhex(re.search(r"m_IndexBuffer: ([a-fA-F0-9]+)", text)[1])
    fmt = "<III" if "m_IndexFormat: 1" in text else "<HHH"
    points = [raw[i:i+16] for i in range(0, len(raw), 16)]
    for a, b, c in struct.iter_unpack(fmt, buf):
        yield points[a], points[b], points[c]


def check_canopy_faces(folder, specs, raw):
    # The far mesh contains a subset of the actual near faces. Compare the
    # positions, colours and winding, not just a count or a plausible budget.
    near = set()
    for name in specs:
        if name.startswith("Grove"):
            source = vertices(folder + name, 16, 1)
            require(not any(source[15::16]), "Unmarked planted tree " + folder + name)
            near.update(canopy_faces(folder + name, source))
    far = list(canopy_faces(folder + "TreeSilhouettes.asset", raw))
    require(len(far) == specs["TreeSilhouettes.asset"] and all(face in near for face in far),
            "Far canopy differs from source branches " + folder)


def vegetation(folder, region, specs, colors, *, require_marked=False):
    # New meshes mark one unindexed root per tree in vertex alpha. The old
    # eight-vertex mesh remains readable for rollback comparisons.
    raw = vertices(folder + "TreeSilhouettes.asset", 16, 1)
    marked = 1 <= raw[15] <= len(TREES)
    require(marked or not require_marked, "Missing planted-tree markers " + folder)
    if marked:
        roots = [i for i in range(12, len(raw), 16) if raw[i+3]]
        check_canopy_faces(folder, specs, raw)
    else:
        require(len(raw) % 128 == 0, "Legacy tree topology changed " + folder)
        roots = range(12, len(raw), 128)
    seen = [0] * len(TREES)
    for offset in roots:
        if not marked and region == 0:
            check_creek_crown(raw, offset - 12, folder)
        rgb = raw[offset:offset+3]
        hits = []
        for i in ((0, 1, 2, 3), (10, 11), (4, 5, 6, 7), (8, 9))[region]:
            lo = max(.76, max((a - .501) / v for a, v in zip(rgb, colors[i])))
            hi = min(1.13, min((a + .501) / v for a, v in zip(rgb, colors[i])))
            if lo <= hi:
                hits.append(i)
        require(len(hits) == 1, "Ambiguous tree palette " + folder)
        if marked:
            require(hits[0] + 1 == raw[offset+3], "Tree label and palette disagree " + folder)
        seen[hits[0]] += 1
    near = sum(n for file, n in specs.items() if file.startswith("Grove"))
    far = specs["TreeSilhouettes.asset"]
    require(near == sum(n * t for n, t in zip(seen, TRIS)) and
            (sum(seen) <= far < near if marked else far == 12 * sum(seen)), "Tree topology changed " + folder)
    # The grass atlas uses fixed 256 px cells with 6 px padding.
    def cards(filename):
        counts = [0] * 4
        raw = vertices(folder + filename, 24, 4)
        for offset in range(0, len(raw), 96):
            counts[grass_cell(raw, offset, folder)] += 1
        require(specs[filename] == sum(counts) * 2, "Ground topology changed " + folder + filename)
        return counts
    grasses = cards("GroundCover.asset")
    bank = cards("ShoreCover.asset") if "ShoreCover.asset" in specs else [0] * 4
    return seen, [a+b for a,b in zip(grasses, bank)], near, bank


def canopy_palette():
    text = (ROOT / MAP / "BiomeQualityLabTrees.cs").read_text(encoding="utf-8")
    swatches = re.findall(r'"([a-fA-F0-9]{6})"', text.split("string[] Leaves")[1].split("};")[0])
    require(len(swatches) == len(TREES), "Review tree palette")
    return [[((v/255 + .055)/1.055)**2.4 * .71 * 255 for v in bytes.fromhex(c)] for c in swatches]


def tile_table(data, files, package, scene, layered):
    bounds = regions_for_tiles(scene)
    require(len(bounds) == len(data["items"]) == 80, "Expected 80 entries")
    colors = canopy_palette()
    tiles = []
    for item in data["items"]:
        folder = "sanguo/" + item["path"].rsplit("/", 1)[0] + "/"
        key = folder.split("/")[-2]
        x, z = map(int, key.split("-")[1:])
        region = x // 4 + (z // 5) * 2
        deps = content(item["deps"])
        specs = {Path(p).name: files[p]["spec"] for p in deps if p.startswith(folder)}
        trees, grass, near, bank = vegetation(folder, region, specs, colors)
        size = (package / (key + ".bundle")).stat().st_size
        detail = (package / (key.replace("tile-", "detail-") + ".bundle")).stat().st_size if layered else 0
        tiles.append(dict(key=key, region=REGIONS[region], bounds=bounds[key], trees=trees,
                          grass=grass, bank=bank, near=near, far=specs["TreeSilhouettes.asset"],
                          rocks=specs["RockAndBank.asset"],
                          raised=specs.get("RaisedRocks.asset", 0), assets=len(deps),
                          size=size + detail, detail=detail,
                          gate=any(p.endswith("/AutumnGatehouse.asset") for p in deps)))
    require({row["key"] for row in tiles} == set(bounds), "Duplicate or missing tile")
    return tiles


def validate_unit_art(files, name, ledger_path):
    folder = GAME + "Content/Shared/LocalBattle/"
    atlas = folder + name + ".png"
    catalog = load(folder + name + "Frames.json")
    ledger = load(ledger_path)["records"]
    require(len(ledger) == len(catalog["frames"]) == 120 and
            catalog["hash"].lower() == files[atlas]["sha"], name + " metadata")
    for i, (art, frame) in enumerate(zip(ledger, catalog["frames"])):
        raw = art["rawPath"]
        require(art["runtimePath"] == atlas and files[atlas]["sha"] == art["runtimeFileHash"].lower()
                and files[raw]["sha"] == art["rawFileHash"].lower(), raw)
        require((art["action"], art["direction"], art["frameIndex"]) ==
                (("idle", "walk", "attack")[i//40], i//8 % 5, i % 8), "Frame order " + str(i))
        require((frame["x"], frame["y"]) == (2 + 93 * (i % 11), 2 + 93 * (i // 11))
                and 0 < frame["w"] <= 89 and 0 < frame["h"] <= 89, f"{name} atlas cell {i}")
        for axis, length in (("x", "w"), ("y", "h")):
            require(frame[length] == art["canvasPx"][axis] and 0 <= frame[axis] <= 1024 - frame[length]
                    and abs(frame["p"+axis] - art["pivot"][axis]) < 1e-5, "Frame rect/pivot " + str(i))
    return len(ledger)


def validate_characters(files):
    frames = (validate_unit_art(files, "LocalArms", TROOP + "C8.json")
              + validate_unit_art(files, "LocalArchers", TROOP + "Archers/C8.json"))
    base = GAME + "Content/Shared/"
    city = base + "PlayerCity/"
    buildings = load(city + "Initial.json")["buildings"]
    counts = Counter(b["type"] for b in buildings if b["size"] > 0)
    require(set(counts) == set(BUILDINGS), "Initial buildings differ from the starter set")
    # New construction types are bound in the scene but absent from the starter layout.
    names = BUILDINGS | CONSTRUCTION
    for n, name in names.items():
        art = files[city + str(n) + ".png"]
        require(art["state"] == 2, "Missing city image " + str(n))
        art["instances"] = counts[n]
        art["label"] = name
    for n in CITY_MASKS:
        mask = city + "Team" + str(n) + ".png"
        require(files[mask]["state"] == 2 and files[mask]["spec"] == files[city + str(n) + ".png"]["spec"]
                and "sRGBTexture: 0" in (ROOT / (mask + ".meta")).read_text(), mask)
        files[mask]["label"] = names[n] + "阵营遮罩"
    records = load(CONSTRUCTION_LEDGER)["records"]
    expected = {city + f"{prefix}{n}.png" for n in CONSTRUCTION for prefix in ("", "Team")}
    require({r["runtimePath"] for r in records} == expected, "Construction ledger incomplete")
    for row in records:
        require(files[row["runtimePath"]]["sha"] == row["runtimeFileHash"], row["assetId"])
    starters = load(STARTER_LEDGER)["records"]
    expected = {city + f"{n}.png" for n in BUILDINGS} | {
        city + f"Team{n}.png" for n in CITY_MASKS if n in BUILDINGS} | {city + "MapIcons.png"}
    require({r["runtimePath"] for r in starters} == expected, "Starter ledger incomplete")
    for row in starters:
        require(files[row["runtimePath"]]["sha"] == row["runtimeFileHash"], row["assetId"])
    return dict(buildings=len(buildings), types=counts, constructible=CONSTRUCTION, frames=frames)


def validate_frontier_meshes(meshes):
    expected = {key: {"Citadel", "Door"} for key in FRONTIER_MODELS}
    expected["Frontier"].add("Terrace")
    require(Counter((m["model"], m["name"]) for m in meshes) ==
            Counter((key, name) for key, names in expected.items() for name in names),
            "Expected Citadel and Door per city, Terrace only on Frontier")
    ledgers = [load(MASTER + "Frontier/C8.json"), load(REGION_LEDGER)]
    require(digest(MASTER + "Frontier/build_frontier.py") == ledgers[0]["generatorSha256"].lower(),
            "Frontier generator hash differs")
    require(digest(MASTER + "Frontier/Regions/build_regions.py") == ledgers[1]["generatorSha256"].lower(),
            "Regional city generator hash differs")
    require(ledgers[1]["baseGeneratorSha256"] == ledgers[0]["generatorSha256"]
            and digest(MASTER + "Frontier/paint_atlas.py") == ledgers[1]["atlasGeneratorSha256"].lower(),
            "Review shared Frontier generator and atlas source versions")
    plan = load(GAME + "Content/Definitions/SystemCity/Frontier.json")
    layouts = {c["art"]: {k: c[k] for k in ("outer", "stairSide", "stairShift")} for c in plan["regionalCities"]}
    require(layouts == ledgers[1]["layouts"], "Regional geometry differs from exported models. Rebuild affected cities.")
    records = [row for data in ledgers for row in data["records"]]
    require(Counter(Path(r["runtimePath"]).name for r in records) ==
            Counter(key + suffix for key in FRONTIER_MODELS for suffix in (".fbx", "Paint.png")),
            "Frontier art records incomplete")
    for art in records:
        if art["runtimePath"].endswith(".fbx"):
            key = Path(art["runtimePath"]).stem
            require(art["triangles"] == {m["name"]: m["triangles"] for m in meshes if m["model"] == key},
                    key + " mesh triangles differ from C8")
    return records


def make_report(data, build):
    require(__debug__, "Run without -O so the landscape assertions execute")
    scene = (ROOT / SCENE).read_text(encoding="utf-8-sig")
    check_landscape(ROOT / "sanguo", build)
    bundle = build / "StreamingAssets/BiomeWorld"
    # Only the player scene receives the split manifest. GetDependencies of the
    # saved prefab includes the full land and shade, but misses the preview.
    layers = bundle / "layers.json"
    layered = layers.is_file()
    if layered:
        surfaces = {row["key"]: row["assetName"] for row in load(layers)["surfaces"]}
        for item in data["items"]:
            folder = Path(item["path"]).parent
            preview = (folder / "WebGround.asset").as_posix()
            if surfaces[folder.name] == preview.lower() and preview not in item["deps"]:
                item["deps"].append(preview)
    status, used_by = classify(data)
    paths = sorted(status, key=lambda p: (status[p], p))
    with ThreadPoolExecutor(max_workers=6) as pool:
        files = {row["path"]: row for row in pool.map(inspect, paths)}
    guids, same = set(), defaultdict(list)
    for path, row in files.items():
        if row["guid"]:
            require(row["guid"] not in guids, "Repeated GUID " + path)
            guids.add(row["guid"])
        code = status[path]
        kind, source, rights = provenance(path, code)
        require((ROOT / source).is_file(), "Missing source/entry " + source)
        row.update(state=code, kind=kind, source=source, rights=rights, tiles=used_by.get(path, []))
        if code < 4:
            same[row["sha"]].append(row)
    duplicates = [rows for rows in same.values() if len(rows) > 1]
    for n, group in enumerate(duplicates, start=1):
        for row in group:
            row["duplicate"] = n
    noise = load(MASTER + "GroundNoise/C8.json")["records"]
    require(len(noise) == 5 and {Path(r["rawPath"]).stem for r in noise} == {"Macro", "Meadow", "Rock", "Sand", "Snow"},
            "Missing ground material source")
    for row in noise:
        require(files[row["rawPath"]]["sha"] == row["rawFileHash"], row["assetId"])
    for art in validate_frontier_meshes(data["meshes"]):
        for role in ("raw", "runtime"):
            require(files[art[role+"Path"]]["sha"] == art[role+"FileHash"].lower(), art["assetId"])
        if "triangles" in art:
            files[art["runtimePath"]]["spec"] = sum(art["triangles"].values())
    actors = validate_characters(files)
    tiles = tile_table(data, files, bundle, scene, layered)
    for tile in tiles:
        folder = GAME + "Content/Biomes/FourBiomesWorld/" + tile["key"] + "/"
        low = [g-b for g,b in zip(tile["grass"],tile["bank"])]
        for filename, names, amounts in (("TreeSilhouettes.asset", TREES, tile["trees"]),
                                         ("GroundCover.asset", GROUND, low),
                                         ("ShoreCover.asset", GROUND, tile["bank"])):
            if not sum(amounts):
                continue
            files[folder + filename]["label"] = " · ".join(
                name + " × " + str(n) for name, n in zip(names, amounts) if n)
    return dict(date=str(date.today()), version=data["version"], scene=digest(SCENE),
                build=build.parent.name, layered=layered, palette=(bundle/"palette.bundle").stat().st_size,
                states=STATUS, regions=REGIONS, trees=TREES, ground=GROUND, meshes=data["meshes"],
                actors=actors, files=list(files.values()), tiles=tiles)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--snapshot", type=Path, help="reuse captured dependencies for the same revision")
    parser.add_argument("--build", type=Path, help="FourBiomesWorld player folder, defaults to launcher selection")
    parser.add_argument("--output", type=Path, default=ROOT / "docs/art/four-biomes.html")
    args = parser.parse_args()
    data = load(args.snapshot) if args.snapshot else capture()
    result = make_report(data, args.build or latest_landscape())
    page = Path(__file__).with_name("four_biomes_template.html").read_text(encoding="utf-8")
    encoded = json.dumps(result, ensure_ascii=False, separators=(",", ":")).replace("<", r"\u003c")
    require(page.count("__INVENTORY__") == 1, "Report template missing")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(page.replace("__INVENTORY__", encoded), encoding="utf-8")
    print(args.output)
    print(Counter(STATUS[f["state"]] for f in result["files"]))
    print("Trees", sum(sum(t["trees"]) for t in result["tiles"]), "Ground cards",
          sum(sum(t["grass"]) for t in result["tiles"]))


if __name__ == "__main__":
    main()
