"""Build the five periodic scalar fields used by FourBiomesWorld's editor bake."""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image


ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT / "asset-sources/Terrain/FourBiomesWorld/GroundNoise"
SIZE = 512
SEED = 20261213
AXIS = (np.arange(SIZE) + .5) / SIZE
X, Z = np.meshgrid(AXIS, 1 - AXIS)  # PNG top row faces north.


def smooth(t):
    t = np.clip(t, 0, 1)
    return t * t * (3 - 2 * t)


def field(rng, nx, nz, x=X, z=Z):
    """Interpolate four periodic lattice values using smoothstep weights."""
    grid = rng.random((nz, nx))
    ix, iz = np.floor(x * nx).astype(int), np.floor(z * nz).astype(int)
    fx, fz = smooth(x * nx - ix), smooth(z * nz - iz)
    bottom = grid[iz % nz, ix % nx] * (1 - fx) + grid[iz % nz, (ix + 1) % nx] * fx
    top = grid[(iz + 1) % nz, ix % nx] * (1 - fx) + grid[(iz + 1) % nz, (ix + 1) % nx] * fx
    return bottom * (1 - fz) + top * fz


def layers():
    rng = np.random.Generator(np.random.PCG64(SEED))
    u = X + .080 * (field(rng, 5, 6) - .5) + .009 * (field(rng, 23, 21) - .5)
    v = Z + .063 * (field(rng, 6, 4) - .5) + .008 * (field(rng, 21, 24) - .5)
    macro = .68 * field(rng, 10, 11, u, v) + .24 * field(rng, 22, 18, u, v) + .08 * field(rng, 39, 43)
    yield "Macro", macro

    # Rounded snow banks with softly lit upper faces and a short lee shadow.
    h = .70 * field(rng, 17, 21, u, v) + .22 * field(rng, 29, 37, u, v) + .08 * field(rng, 65, 51)
    drift = smooth((h - .28) / .43)
    light = np.roll(drift, (3, -4), (0, 1)) - np.roll(drift, (-3, 4), (0, 1))
    yield "Snow", .20 + .60 * drift - .36 * light

    # A long upwind flank and a short, darker slip face. Vary the length and
    # interrupt the crests so a zoomed-out map never reads as regular stripes.
    wave = 29 * Z - 9 * X + 1.32 * field(rng, 7, 6) + .48 * field(rng, 13, 9)
    wave += .10 * field(rng, 25, 18)
    strength = smooth((field(rng, 13, 21, u, v) - .32) / .42)
    angle = 2 * np.pi * wave
    ridge = .34 * np.sin(angle) - .12 * np.sin(2 * angle)
    lee = np.sin(2 * np.pi * (22 * Z - 12 * X + field(rng, 9, 8)))
    yield "Sand", .5 + ridge * strength + .13 * lee * (1 - strength) + .18 * (field(rng, 7, 12) - .5)

    broken = .57 * field(rng, 19, 21, u, v) + .30 * field(rng, 38, 42) + .13 * field(rng, 91, 87)
    yield "Meadow", .1 + .8 * smooth((broken - .31) / .39)

    # Offset beds and diagonal fractures. Only exposed slopes use this field.
    faults = field(rng, 15, 11, X + Z, Z)
    beds = (19 * Z + 4 * X + .47 * field(rng, 9, 8) + .36 * (faults > .55)) % 1
    yield "Rock", .15 + .54 * smooth(beds / .85) + .25 * faults - .23 * (beds < .12)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Compare decoded pixels and recorded hashes without writing.")
    args = parser.parse_args()
    if not args.check:
        DEST.mkdir(parents=True, exist_ok=True)
    records = []
    for name, values in layers():
        path = DEST / f"{name}.png"
        data = np.rint(np.clip(values, 0, 1) * 255).astype(np.uint8)
        if not args.check:
            Image.fromarray(data).save(path, compress_level=9)
        with Image.open(path) as image:
            if image.mode != "L" or not np.array_equal(data, np.asarray(image)):
                raise ValueError(f"Unexpected scalar data in {path}")
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        print(name, digest)
        records.append(dict(assetId="FourBiomesGround" + name, familyId="FourBiomesGroundNoise",
                            revision=1, toolMode="procedural", rawPath=path.relative_to(ROOT).as_posix(),
                            rawFileHash=digest, canvasPx=dict(x=SIZE, y=SIZE), alphaMode="none",
                            qaState="source-verified"))
    ledger = dict(source="tools/art/generate_ground_noise.py", seed=SEED,
                  license="项目原创程序纹理。未引入外部图像。", records=records)
    manifest = DEST / "C8.json"
    if args.check:
        if json.loads(manifest.read_text(encoding="utf-8")) != ledger:
            raise ValueError(f"Unexpected records or hashes in {manifest}")
    else:
        manifest.write_text(json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
