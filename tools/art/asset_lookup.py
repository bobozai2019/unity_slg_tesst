"""Read-only lookup for the project's art sources, Unity files and C8 ledgers."""

import argparse
import hashlib
import json
import re
import sys
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from functools import partial
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SOURCES = "asset-sources/"
ASSETS = "sanguo/Assets/"
CONTENT = ASSETS + "Game/Content/"
WORLD = ASSETS + "Game/Scenes/FourBiomesWorld.unity"
STRING_FIELDS = ("fileHash", "familyId", "qaState") + tuple(
    part + suffix for part in ("raw", "accepted", "runtime") for suffix in ("Path", "FileHash", "Sha256")
)
GUID = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.I | re.M)
# These predate the convention of naming source records C8.json.
LEGACY = (
    "Terrain/AutumnFoothills/MeadowSurfaceInk-record.json",
    "Units/FourBiomesLocalBattle/C8.json",
)
# Search hints include generators. Only ledgers and serialized references establish a link.
HINTS = {
    "地被 草丛 芦苇 蕨草": ("Canopy.png", "TerrainLook/Canopy.asset", "BiomeQualityLabBake.cs", "LabFoliage.shader"),
    "树 树木 柳树 垂柳 雪杉": ("BiomeQualityLabTrees.cs", "Trees.mat", "LabTrees.shader", "TreeSilhouettes.asset"),
    "碎石 砂砾": ("BiomeQualityLabGravel.cs", "FourBiomesSurfaceBake.cs", "SurfaceDetail.asset", "LabGround.shader"),
    "地表 河岸 地形": ("FourBiomesSurfaceBake.cs", "FourBiomesLandscapeBuild.cs", "LabGround.shader", "Land.asset"),
    "士兵 四境士兵 部队 野外部队": ("LocalArms", "FourBiomesLocalBattle/", "WorldTroops.cs", "PlayerCityScene.cs"),
    "玩家城 建筑": ("PlayerCity/", "PlayerCityVisuals.cs", "PlayerCityScene.cs"),
    "系统城 高地 双坡高地": ("FourBiomesFrontier/", "FourBiomesWorld/Frontier/", "FrontierView.cs", "Frontier.json"),
    "霜岭城 方城 frost": ("FourBiomesFrontier/Snow", "Frontier/Regions/Snow", "Frontier.json"),
    "赤砂城 八角城 oasis": ("FourBiomesFrontier/Dune", "Frontier/Regions/Dune", "Frontier.json"),
    "青篁城 梯形山寨 bamboo": ("FourBiomesFrontier/Grove", "Frontier/Regions/Grove", "Frontier.json"),
    "玩家城墙": ("HomeWallMesh.cs", "PlayerCityVisuals.cs", "PlayerCity/City.shader"),
    "阵营遮罩": ("PlayerCity/Team", "PlayerCity/README.md", "PlayerCityVisuals.cs", "PlayerCityScene.cs"),
    "界面 图标": ("MapIcons.png", "PlayerCityHud.cs", "WorldTroopsHud.cs"),
}


def files_under(root):
    for folder in (SOURCES, ASSETS):
        if not (root / folder).is_dir():
            raise FileNotFoundError(folder)
        for directory, dirs, files in (root / folder).walk(on_error=fail):
            dirs[:] = [d for d in dirs if not (directory / d).is_junction()]
            for name in files:
                path = directory / name
                if not path.is_symlink() and not name.endswith(".meta"):
                    yield path.relative_to(root).as_posix()


def fail(error):
    raise error


def read_guid(root, path):
    meta = root / (path + ".meta")
    if not meta.is_file() or meta.is_symlink():
        return None
    with meta.open(encoding="utf-8-sig") as stream:
        match = GUID.search(stream.read(512))
    return match[1].lower() if match else None


def file_guids(root, paths):
    files = sorted(p for p in paths if p.startswith(ASSETS))
    # Thousands of short .meta reads dominate GUID lookup on Windows.
    with ThreadPoolExecutor(max_workers=8) as pool:
        yield from zip(files, pool.map(partial(read_guid, root), files))


def read_records(root, paths, errors):
    ledgers = {SOURCES + name for name in LEGACY}
    ledgers.update(p for p in paths if p.startswith(SOURCES) and p.rsplit("/", 1)[-1].lower() == "c8.json")
    for ledger in sorted(ledgers):
        if ledger not in paths:
            errors.add(f"Missing ledger: {ledger}")
            continue
        try:
            data = json.loads((root / ledger).read_text(encoding="utf-8-sig"))
        except (ValueError, OSError) as exc:
            errors.add(f"{ledger}: {exc}")
            continue
        rows = data
        license_note = None
        if isinstance(data, dict):
            license_note = data.get("license")
            rows = next((data[k] for k in ("records", "frames", "assets") if k in data), [data])
        if not isinstance(rows, list) or not rows:
            errors.add(f"Empty or invalid ledger: {ledger}")
            continue
        seen = set()
        for index, row in enumerate(rows):
            if not isinstance(row, dict) or not isinstance(row.get("assetId"), str) or not row["assetId"].strip():
                errors.add(f"{ledger} [{index}]: missing assetId")
                continue
            if any(row.get(key) is not None and not isinstance(row[key], str)
                   for key in STRING_FIELDS):
                errors.add(f"{ledger} [{index}]: invalid path, hash or metadata type")
                continue
            key = (str(row["assetId"]), str(row.get("revision", "")))
            if key in seen:
                errors.add(f"{ledger}: duplicate assetId and revision {key}")
            seen.add(key)
            yield ledger, row, row.get("license", license_note)


def check(root, paths, records, errors):
    seen = {}
    for path, guid in file_guids(root, paths):
        if not guid:
            errors.add(f"Missing meta or GUID: {path}")
        elif guid in seen:
            errors.add(f"Duplicate GUID {guid}: {seen[guid]} / {path}")
        else:
            seen[guid] = path
    hashed = {}
    for ledger, row, _ in records:
        for part in ("raw", "accepted", "runtime"):
            path = row.get(part + "Path")
            expected = row.get(part + "FileHash") or row.get(part + "Sha256")
            if part != "accepted":
                expected = expected or row.get("fileHash")
            if not path:
                if row.get(part + "FileHash") or row.get(part + "Sha256"):
                    errors.add(f"{ledger}: {row['assetId']} missing {part}Path")
                continue
            # Read only files enumerated inside the two project roots.
            if path not in paths:
                errors.add(f"{ledger}: missing or out of scope: {path}")
                continue
            if expected:
                if path not in hashed:
                    with (root / path).open("rb") as stream:
                        hashed[path] = hashlib.file_digest(stream, "sha256").hexdigest()
                if hashed[path] != expected.lower():
                    errors.add(f"{ledger}: SHA-256 mismatch: {path}")
    return {"uniqueFileGuids": len(seen), "filesHashed": len(hashed)}


def lookup(root, paths, records, query, limit):
    keyword = query.replace("\\", "/").casefold()
    hints = next((v for k, v in HINTS.items() if query in k.split()), ())
    terms = [keyword, *(s.casefold() for s in hints)]
    hits = {p for p in paths if any(term in p.casefold() for term in terms)}
    if re.fullmatch(r"[0-9a-f]{32}", keyword):
        hits.update(p for p, guid in file_guids(root, paths) if guid == keyword)
    # Match original hits only. Sibling frames sharing an atlas are not all the queried frame.
    related = set()
    groups = defaultdict(list)
    for ledger, row, note in records:
        names = [str(row.get(k, "")).casefold() for k in ("assetId", "familyId", "atlasGroup")]
        links = {row[k] for k in ("rawPath", "acceptedPath", "runtimePath") if row.get(k)}
        if ledger in hits or links & hits or any(term in name for term in terms for name in names):
            related.update(links)
            key = (ledger, row.get("familyId"), str(row.get("revision", "")), row.get("runtimePath"),
                   row.get("qaState"), str(note) if note is not None else None)
            groups[key].append(row["assetId"])
    scene = (root / WORLD).read_text(encoding="utf-8-sig").casefold()

    def priority(path):
        leaf = path.split("/")[-1].casefold()
        return (leaf != keyword, path not in hits, not leaf.endswith(".cs"), path)

    results = []
    for path in sorted(hits | related, key=priority)[:limit]:
        entry = {"path": path, "found": path in paths}
        if path.startswith(ASSETS) and path in paths:
            guid = read_guid(root, path)
            entry["guid"] = guid
            asset_path = path.removeprefix("sanguo/").casefold()
            entry["fourBiomesSceneTextMatch"] = bool(guid and guid in scene) or asset_path in scene
        results.append(entry)
    rows = [dict(ledger=k[0], family=k[1], revision=k[2], runtime=k[3], qa=k[4],
                 license=k[5], count=len(ids), example=ids[0]) for k, ids in groups.items()]
    return {"query": query, "hints": hints, "fileCount": len(hits | related), "files": results,
            "groupCount": len(rows), "groups": rows[:limit]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("query", nargs="?", help="path, file name, assetId, familyId, GUID or Chinese keyword")
    parser.add_argument("--limit", type=int, default=16, help="maximum files and record groups displayed")
    parser.add_argument("--check", action="store_true", help="verify all indexed paths, hashes and Unity file GUIDs")
    args = parser.parse_args()
    if args.limit < 1:
        parser.error("--limit must be positive")
    paths = set(files_under(ROOT))
    errors = set()
    records = list(read_records(ROOT, paths, errors))
    if args.query:
        report = lookup(ROOT, paths, records, args.query, args.limit)
    else:
        report = {"sourceFiles": sum(p.startswith(SOURCES) for p in paths),
                  "unityFiles": sum(p.startswith(ASSETS) for p in paths),
                  "contentFiles": Counter(p[len(CONTENT):].split("/")[0] for p in paths if p.startswith(CONTENT)),
                  "ledgerRecords": Counter(ledger for ledger, _, _ in records)}
    if args.check:
        report["check"] = check(ROOT, paths, records, errors)
    report["errors"] = sorted(errors)
    print(json.dumps(report, ensure_ascii=False, indent=2))
    if errors:
        return 1
    return 2 if args.query and not (report["fileCount"] or report["groupCount"]) else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
