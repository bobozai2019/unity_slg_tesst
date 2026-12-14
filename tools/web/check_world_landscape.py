"""Audit the four-biome visual manifest, shared mesh identities and continuous tile edges."""
import argparse
import hashlib
import json
import re
from pathlib import Path


def pixels(file, size, mip=0):
    data = file.read_bytes()
    width = int(re.search(rb'm_Width: (\d+)', data)[1])
    height = int(re.search(rb'm_Height: (\d+)', data)[1])
    start = data.index(b'_typelessdata: ') + len(b'_typelessdata: ')
    assert (width, height) == size, file
    for _ in range(mip):
        start += width * height * 8
        width, height = max(1, width // 2), max(1, height // 2)
    image = bytes.fromhex(data[start:start + width * height * 8].decode('ascii'))
    assert len(image) == width * height * 4, file
    return image


def edges(image, width, stride):
    row = width * stride
    return (b''.join(image[i:i+stride] for i in range(0, len(image), row)),
            b''.join(image[i-stride:i] for i in range(row, len(image)+1, row)),
            image[:row], image[-row:])


def check_web_ground(folder, land):
    path = folder / "WebGround.asset"
    source = (folder / "Land.mat").read_text(encoding="utf-8")
    proxy = path.read_text(encoding="utf-8")
    for name in ("m_Shader", "_WorldTile", "_Finish", "_GravelColor", "_Canopy"):
        value = re.search(rf"{name}: .*", source)[0]
        assert value in proxy, (path, name)
    for name in ("_Shade", "_Brush"):
        value = re.search(rf"{name}:\s+m_Texture: .*", source)[0]
        assert value in proxy, (path, name)
    tex_id, = re.findall(r"--- !u!28 &(-?\d+)", proxy)
    assert re.search(r"_Map:\s+m_Texture: \{fileID: " + tex_id + r"\}", proxy), path
    assert "m_TextureFormat: 4\n" in proxy and "m_MipCount: 1\n" in proxy, path
    image = pixels(path, (96, 128))
    mip = pixels(folder / "Land.asset", (384, 512), 2)
    for y in range(1, 127):
        row = slice((y * 96 + 1) * 4, (y * 96 + 95) * 4)
        assert image[row] == mip[row], (path, y)
    for a, b in zip(edges(image, 96, 4), edges(land, 384, 4)):
        assert a[:4] == b[:4] and a[-4:] == b[-4:], path
        assert a[4:-4] == b''.join(b[i:i+4] for i in range(24, len(b)-8, 16)), path
    return image


def check_surfaces(world, web_ground=False):
    borders = {}
    seams = 0
    for z in range(10):
        for x in range(8):
            folder = world / f'tile-{x}-{z}'
            land = pixels(folder / 'Land.asset', (384, 512))
            # Tree and cliff shadows are local. Only B stores continuous snow coverage.
            snow = pixels(folder / 'Shade.asset', (192, 256))[2::4]
            if x < 3 or z < 4:
                assert not any(snow), f'Snow outside transition region: {folder}'
            if x >= 5 and z >= 6:
                assert max(snow) == 255, f'Missing full snow cover: {folder}'
            maps = [('Land.rgba', edges(land, 384, 4)), ('Shade.b', edges(snow, 192, 1))]
            if web_ground:
                maps.append(('WebGround.rgba', edges(check_web_ground(folder, land), 96, 4)))
            for name, sides in maps:
                borders[x, z, name] = sides
                if x:
                    assert sides[0] == borders[x-1, z, name][1], f'{name} west edge mismatch: {folder}'
                if z:
                    assert sides[2] == borders[x, z-1, name][3], f'{name} south edge mismatch: {folder}'
            seams += int(x > 0) + int(z > 0)
    return seams


def layered_records(project, scene, player, manifest):
    layers = json.loads(manifest.read_text(encoding="utf-8-sig"))
    assert layers["version"] == 1, "Unsupported layers format"
    assert all(len(layers[name]) == 80 for name in ("surfaces", "decorations", "positions", "meshes"))
    assert len(set(layers["meshes"])) == 80
    keys = re.findall(r"^\s+key: (tile-\d+-\d+)\s*$", scene, re.MULTILINE)
    assert len(set(keys)) == len(keys) == 80, "Expected 80 unique scene keys"
    root = "Assets/Game/Content/Biomes/FourBiomesWorld"
    metas = {p.relative_to(project).as_posix().lower()[:-5]: p
             for p in (project / "Assets/Game/Content").rglob("*.asset.meta")}
    html = (player / "index.html").read_text(encoding="utf-8")
    versions = set(re.findall(r"'([\w.-]+\.bundle\?v=[a-f0-9]{64})'", html))
    assert len(versions) == 161, "Missing versioned cache entries"

    def record(item, key, asset):
        assert item["key"] == key and item["relativeFile"] == key + ".bundle", key
        assert item["assetName"] == asset.lower() and 0 <= item["crc"] <= 0xffffffff, key
        assert item["relativeFile"] + "?v=" + item["sha256"] in versions, key
        return item["relativeFile"], item["assetName"], item["sha256"]

    records = [record(layers["shared"], "palette", root + "/Palette.mat")]
    paint = "/WebGround.asset" if layers["surfaces"][0]["assetName"].endswith("/webground.asset") else "/Land.mat"
    for i, key in enumerate(keys):
        folder = root + "/" + key
        records.append(record(layers["surfaces"][i], key, folder + paint))
        records.append(record(layers["decorations"][i], key.replace("tile-", "detail-"), folder + "/Landscape.prefab"))
        prefab = (project / folder / "Landscape.prefab").read_text(encoding="utf-8")
        mesh = metas[layers["meshes"][i]]
        mesh_id = re.search(r"guid: (\w+)", mesh.read_text(encoding="utf-8"))[1]
        mat_id = re.search(r"guid: (\w+)", (project / folder / "Land.mat.meta").read_text(encoding="utf-8"))[1]
        assert prefab.count(mesh_id) == prefab.count(mat_id) == 1, key
        # The saved landscape has an unrotated root and a direct, unscaled surface child.
        blocks = prefab.split("--- !u!")
        mesh_filter, = (b for b in blocks if b.startswith("33 ") and mesh_id in b)
        game_object = re.search(r"m_GameObject: \{fileID: (\d+)\}", mesh_filter)[1]
        marker = "m_GameObject: {fileID: " + game_object + "}"
        assert any(b.startswith("23 ") and marker in b and mat_id in b for b in blocks), key
        transform, = (b for b in blocks if b.startswith("4 ") and marker in b)
        parent = re.search(r"m_Father: \{fileID: (\d+)\}", transform)[1]
        origin, = (b for b in blocks if b.startswith("4 &" + parent + "\n"))
        assert "m_Father: {fileID: 0}" in origin, key
        coords = [re.search(r"m_LocalPosition: \{x: (.*?), y: (.*?), z: (.*?)\}", b).groups()
                  for b in (origin, transform)]
        for axis, values in zip("xyz", zip(*coords)):
            assert abs(sum(map(float, values)) - layers["positions"][i][axis]) < 1e-4, key
    return records


def check(project, player):
    game = project / 'Assets/Game'
    scene = (game / 'Scenes/FourBiomesWorld.unity').read_text(encoding='utf-8')
    records = re.findall(r'relativeFile: (\S+\.bundle)\s+assetName: (\S+)\s+sha256: ([0-9a-f]{64})', scene)
    assert len(records) == 81 and len({r[0] for r in records}) == 81, 'Missing or duplicate bundles'
    bundles = player / 'StreamingAssets/BiomeWorld'
    # Unity names the wasm after the output directory. Verify the exact entry the player loads.
    html = (player / 'index.html').read_text(encoding='utf-8')
    assert re.search(r'\bbuildUrl\s*=\s*["\']Build["\']', html), player
    modules = re.findall(r'\bcodeUrl\s*:\s*buildUrl\s*\+\s*["\']/([\w.-]+\.wasm)(?:\?v=[a-f0-9]{64})?["\']', html)
    if "const startup = new Set(" in html:
        files = re.findall(r'buildUrl\s*\+\s*"/([\w.-]+)\?v=([a-f0-9]{64})"', html)
        assert len(files) == len(dict(files)) == 4, "Expected four versioned startup files"
        for filename, digest in files:
            assert hashlib.sha256((player / 'Build' / filename).read_bytes()).hexdigest() == digest, filename
    assert len(modules) == 1, f'Expected one Unity WebAssembly entry in {player}/index.html'
    wasm = player / 'Build' / modules[0]
    with wasm.open('rb') as stream:
        assert stream.read(8) == b'\x00asm\x01\x00\x00\x00', f'Invalid WebAssembly module: {wasm}'
    manifest = bundles / "layers.json"
    if manifest.is_file():
        records = layered_records(project, scene, player, manifest)
    assert {f.name for f in bundles.glob('*.bundle')} == {r[0] for r in records}
    for file, name, checksum in records:
        assert hashlib.sha256((bundles / file).read_bytes()).hexdigest() == checksum, file
        if file != 'palette.bundle' and not manifest.is_file():
            assert name.endswith('/' + file[:-7] + '/landscape.prefab'), name

    web_ground = any(name.endswith('/webground.asset') for _, name, _ in records)
    seams = check_surfaces(game / 'Content/Biomes/FourBiomesWorld', web_ground)
    if web_ground:
        print(f'PASS: 80 WebGround materials, original Shade and mesh, {seams} matching preview RGBA borders')
    for z in range(10):
        for x in range(8):
            key = f'tile-{x}-{z}'
            folder = game / 'Content/Biomes/FourBiomesWorld' / key
            assert f'prefabPath: Assets/Game/Content/Biomes/FourBiomesWorld/{key}/Landscape.prefab' in scene, key
            source = (folder / 'Tile.prefab').read_text(encoding='utf-8')
            visual = (folder / 'Landscape.prefab').read_text(encoding='utf-8')
            pattern = r'm_Mesh: \{fileID: 4300000, guid: (\w+)'
            shared = set(re.findall(pattern, source)) & set(re.findall(pattern, visual))
            # Only the ground mesh and pre-existing landmark meshes should be shared.
            names = ['Gatehouse', 'Pass landmarks and troop groups']
            assert len(shared) == 1 + sum(f'm_Name: {n}\n' in source for n in names), key
            assert 'GroundCover' in visual and 'nearSections:' in visual, key
    print(f'PASS: {len(records)} hashes, 80 visual tiles, {seams} matching Land.rgba and Shade.b borders')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('player', type=Path)
    parser.add_argument('--project', type=Path, default=Path('sanguo'))
    args = parser.parse_args()
    check(args.project, args.player)
