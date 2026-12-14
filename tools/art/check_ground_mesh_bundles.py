"""Compare the saved canopy buffers with the built single- or split-layer WebGL bundles."""
import argparse
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import struct


ROOT = Path(__file__).resolve().parents[2]
WORLD = ROOT / "sanguo/Assets/Game/Content/Biomes/FourBiomesWorld"


def unpack_block(data, size, flags):
    # Unity's ChunkBasedCompression uses uncompressed blocks or raw LZ4/LZ4HC.
    codec = flags & 0x3F
    if codec == 0 and len(data) == size:
        return data
    if codec not in (2, 3):
        raise ValueError(f"Unsupported UnityFS compression {codec}")
    stream = BytesIO(data)
    result = bytearray()

    def length(value):
        if value == 15:
            while True:
                extra = stream.read(1)[0]
                value += extra
                if extra < 255:
                    break
        return value

    while stream.tell() < len(data):
        token = stream.read(1)[0]
        result.extend(stream.read(length(token >> 4)))
        if stream.tell() == len(data):
            break
        offset, = struct.unpack("<H", stream.read(2))
        count = length(token & 15) + 4
        if not 0 < offset <= len(result) or len(result) + count > size:
            raise ValueError("Invalid LZ4 match")
        start = len(result) - offset
        # A match may repeat the last few bytes of its own output.
        if count > offset:
            result.extend((result[start:] * (count // offset + 1))[:count])
        else:
            result.extend(result[start:start+count])
    if len(result) != size:
        raise ValueError("Unexpected LZ4 block length")
    return result


def unityfs(data):
    stream = BytesIO(data)
    if stream.read(8) != b"UnityFS\0" or int.from_bytes(stream.read(4), "big") != 8:
        raise ValueError("Expected the project's UnityFS v8 build")
    # Skip the null-terminated player and engine version strings.
    for _ in range(2):
        stream.seek(data.index(b"\0", stream.tell()) + 1)
    total, packed, size, flags = struct.unpack(">QIII", stream.read(20))
    if total != len(data) or flags & 0x80:
        raise ValueError("Expected an intact bundle with leading block metadata")
    stream.seek((stream.tell() + 15) & ~15)
    info = unpack_block(stream.read(packed), size, flags)
    if flags & 0x200:
        stream.seek((stream.tell() + 15) & ~15)
    blocks, = struct.unpack_from(">I", info, 16)
    result = bytearray()
    for i in range(blocks):
        size, packed, flags = struct.unpack_from(">IIH", info, 20 + 10 * i)
        result.extend(unpack_block(stream.read(packed), size, flags))
    return result


def check_mesh(file, payload):
    text = file.read_text(encoding="utf-8")
    count = int(re.search(r"m_VertexCount: (\d+)", text)[1])
    indices = int(re.search(r"indexCount: (\d+)", text)[1])
    vertices = bytes.fromhex(re.search(r"_typelessdata: ([0-9A-Fa-f]+)", text)[1])
    faces = bytes.fromhex(re.search(r"m_IndexBuffer: ([0-9A-Fa-f]+)", text)[1])
    if len(vertices) != 16 * count or len(faces) != 2 * indices or indices % 3:
        raise ValueError(f"Unexpected mesh layout in {file}")
    if payload.find(vertices) < 0 or payload.find(faces) < 0:
        raise ValueError(f"Vertex or index buffer mismatch in {file}")
    return dict(mesh=file.stem, vertices=count, indices=indices, triangles=indices // 3,
                vertexSha256=sha256(vertices).hexdigest(), indexSha256=sha256(faces).hexdigest())


def check(player):
    staging = player.name == "BiomeWorld"
    bundles = player if staging else player / "StreamingAssets/BiomeWorld"
    split = (bundles / "layers.json").is_file()
    records = []
    totals = {layer: dict(meshes=0, vertices=0, indices=0, triangles=0) for layer in ("near", "far")}
    for z in range(10):
        for x in range(8):
            key = f"tile-{x}-{z}"
            folder = WORLD / key
            name = (f"detail-{x}-{z}" if split else key) + ".bundle"
            raw = (bundles / name).read_bytes()
            payload = unityfs(raw)
            files = sorted(folder.glob("Grove*.asset"))
            if not files:
                raise ValueError(f"No near canopy in {folder}")
            files.append(folder / "TreeSilhouettes.asset")
            meshes = [check_mesh(path, payload) for path in files]
            for mesh in meshes:
                row = totals["far" if mesh["mesh"] == "TreeSilhouettes" else "near"]
                row["meshes"] += 1
                for field in ("vertices", "indices", "triangles"):
                    row[field] += mesh[field]
            records.append(dict(key=key, bundle=name, bundleSha256=sha256(raw).hexdigest(), meshes=meshes))
    return dict(build=player.parent.name, layout="split" if split else "single", staging=staging,
                matchedTiles=len(records),
                comparison="Exact vertex buffer (XYZ float32 and RGBA8) and UInt16 index buffer in decompressed UnityFS",
                totals=totals, tiles=records)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path, help="FourBiomesWorld player or BiomeWorld staging folder")
    parser.add_argument("--output", type=Path, help="Save per-mesh hashes on success")
    args = parser.parse_args()
    report = check(args.player)
    if args.output:
        args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(report["build"], report["layout"], report["matchedTiles"], report["totals"])
