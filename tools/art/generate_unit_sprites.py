"""Render the original Four Biomes guard and archer sprite sheets and Unity atlases."""

import argparse
import hashlib
import json
import math
from pathlib import Path
import re

import numpy as np
from PIL import Image, ImageDraw


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "asset-sources/Units/FourBiomesLocalBattle"
OUTPUT = ROOT / "sanguo/Assets/Game/Content/Shared/LocalBattle"
ACTIONS = ("idle", "walk", "attack")
DIRECTIONS = ("N", "NW", "W", "SW", "S")
PER_DIRECTION = 8
CELL = 93
ATLAS = 1024
SUBPIXELS = 3
ANCHOR = (46, 75)
PIXELS = 31
CAMERA = math.radians(30)

IRON = (56, 67, 70)
BRONZE = (146, 121, 71)
CLOTH = (128, 141, 117)
LINEN = (171, 153, 118)
LEATHER = (76, 58, 48)
SKIN = (197, 140, 100)
STEEL = (172, 186, 183)
WOOD = (138, 94, 51)


def write_json(path, data, *, compact=False):
    options = {"separators": (",", ":")} if compact else {"indent": 2}
    path.write_text(json.dumps(data, ensure_ascii=False, **options) + "\n", encoding="utf-8")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


class Figure:
    def __init__(self):
        self.faces = []

    def taper(self, start, end, radius_a, radius_b, color, sides=8):
        start, end = np.asarray(start), np.asarray(end)
        direction = end - start
        direction = direction / np.linalg.norm(direction)
        base = np.array((1, 0, 0)) if abs(direction[0]) < 0.9 else np.array((0, 0, 1))
        normal = base - np.dot(base, direction) * direction
        normal /= np.linalg.norm(normal)
        tangent = np.cross(normal, direction)
        rings = []
        for center, (width, depth) in ((start, radius_a), (end, radius_b)):
            ring = []
            for side in range(sides):
                angle = 2 * math.pi * (side + 0.5) / sides
                ring.append(center + normal * width * math.cos(angle) + tangent * depth * math.sin(angle))
            rings.append(ring)
        low, high = rings
        self.faces.extend(((low[::-1], color), (high, color)))
        for i in range(sides):
            j = (i + 1) % sides
            self.faces.append(([low[i], low[j], high[j], high[i]], color))

    def capsule(self, start, end, thickness, color):
        size = (thickness, thickness)
        self.taper(start, end, size, size, color, sides=6)

    def draw(self, direction):
        angle = -direction * math.pi / 4
        rotate = np.array(((math.cos(angle), 0, math.sin(angle)), (0, 1, 0),
                           (-math.sin(angle), 0, math.cos(angle))))
        camera_up = np.array((0, math.cos(CAMERA), math.sin(CAMERA)))
        eye = np.array((0, math.sin(CAMERA), -math.cos(CAMERA)))
        sunlight = np.array((-0.55, 0.75, -0.37))
        polygons = []
        for points, color in self.faces:
            world = np.array(points) @ rotate.T
            normal = np.cross(world[1] - world[0], world[2] - world[0])
            normal /= np.linalg.norm(normal)
            normal *= -1  # Ring faces are wound from the inside.
            if np.dot(normal, eye) <= 0:
                continue
            shade = 0.72 + max(0, np.dot(normal, sunlight)) * 0.38
            tinted = tuple(min(255, round(component * shade)) for component in color)
            screen = [((ANCHOR[0] + p[0] * PIXELS) * SUBPIXELS,
                       (ANCHOR[1] - np.dot(p, camera_up) * PIXELS) * SUBPIXELS) for p in world]
            polygons.append((np.dot(world.mean(axis=0), eye), screen, tinted))

        image = Image.new("RGBA", (CELL * SUBPIXELS, CELL * SUBPIXELS))
        ink = ImageDraw.Draw(image)
        for _, points, color in sorted(polygons, key=lambda row: row[0]):
            ink.polygon(points, fill=color)
        return image.resize((CELL, CELL), Image.Resampling.LANCZOS)


def soldier(role, action, frame):
    figure = Figure()
    archer = role == "archer"
    phase = math.tau * frame / PER_DIRECTION
    gait = math.sin(phase) if action == "walk" else 0
    attack = (0, 0.25, 0.60, 0.84, 1, 0.76, 0.35, 0.10)[frame] if action == "attack" else 0
    bob = (abs(math.cos(phase)) * 0.055 if action == "walk" else math.cos(phase) * 0.022)
    lean = 0.08 * abs(gait) + (0.12 if not archer else 0.03) * attack
    hip = np.array((0, 0.91 + bob, lean))
    shoulder = hip + (0, 0.62, lean)
    for sign in (-1, 1):
        stride = sign * gait
        foot = np.array((sign * (0.13 + 0.035 * attack), 0.055 + max(0, math.sin(phase + sign * math.pi / 2)) *
                         (0.19 if action == "walk" else 0), stride * 0.31 + sign * 0.11))
        knee = (foot + hip) / 2 + (sign * 0.07, 0.025, 0.15)
        figure.taper(hip + (sign * 0.105, 0, 0), knee, (0.128, 0.132), (0.099, 0.090), LEATHER)
        figure.taper(foot, knee, (0.074, 0.084), (0.101, 0.091), LINEN)
        figure.taper(foot + (0, -0.036, 0.07), foot + (0, 0.11, 0.045),
                     (0.098, 0.148), (0.074, 0.11), IRON)

    figure.taper(hip + (0, -0.23, 0), hip + (0, 0.25, 0), (0.25, 0.17), (0.16, 0.13), CLOTH)
    figure.taper(hip + (0, 0.04, 0), shoulder, (0.194, 0.153), (0.232, 0.152),
                 LINEN if archer else IRON)
    figure.taper(hip + (0, 0.08, 0), hip + (0, 0.16, 0), (0.207, 0.166), (0.206, 0.166), BRONZE)
    if not archer:
        for y in (0.19, 0.32, 0.45):
            figure.taper(hip + (0, y, 0.013), hip + (0, y + 0.086, 0.013),
                         (0.208, 0.157), (0.208, 0.157), BRONZE if y == 0.32 else CLOTH)

    head = shoulder + (0, 0.079, 0.024)
    figure.taper(head, head + (0, 0.245, 0), (0.115, 0.119), (0.133, 0.132), SKIN)
    figure.taper(head + (0, 0.132, 0), head + (0, 0.304, 0),
                 (0.175, 0.164), (0.097, 0.109), CLOTH if archer else IRON)
    if archer:
        figure.taper(head + (0, 0.135, 0.029), head + (0, 0.187, 0.017),
                     (0.203, 0.197), (0.169, 0.170), LINEN)
        figure.capsule(hip + (0.22, 0.03, -0.21), shoulder + (0.09, 0.19, -0.21), 0.105, LEATHER)
        for x in (0.04, 0.10, 0.16):
            figure.capsule(shoulder + (x, 0.15, -0.21), shoulder + (x - 0.04, 0.29, -0.21), 0.021, LINEN)
    else:
        figure.taper(head + (0, 0.129, 0.01), head + (0, 0.173, 0.009),
                     (0.181, 0.181), (0.166, 0.166), BRONZE)
        figure.taper(head + (0, 0.265, 0), head + (0, 0.44, -0.065),
                     (0.062, 0.087), (0.030, 0.045), CLOTH, sides=6)

    for sign in (-1, 1):
        upper = shoulder + (sign * 0.209, -0.068, 0)
        if archer and action == "attack":
            target = shoulder + ((-0.43, -0.29 + 0.28 * attack, 0.46 + attack * 0.08) if sign == -1
                                 else (-0.21 + 0.34 * attack, -0.20 + 0.24 * attack, 0.48 - 0.36 * attack))
        elif archer:
            target = shoulder + (sign * 0.32, -0.44, 0.22 + sign * gait * 0.16)
        else:
            swing = (-0.2, -0.38, -0.54, -0.20, 0.41, 0.68, 0.42, 0.12)[frame] if action == "attack" else 0
            target = shoulder + (sign * (0.35 - 0.11 * attack), -0.46 + 0.36 * attack,
                                 0.24 + 0.38 * attack + sign * gait * 0.19 + sign * swing * 0.12)
        elbow = (upper + target) / 2 + (sign * 0.14, -0.061, -0.015)
        figure.taper(upper, elbow, (0.129, 0.131), (0.092, 0.090), CLOTH)
        figure.taper(elbow, target, (0.088, 0.093), (0.088, 0.082), SKIN)
        if sign == -1 and archer:
            bow(figure, target, attack if frame < 4 else 0, action == "attack" and frame < 4)
        elif sign == 1 and not archer:
            phase_swing = (-0.38, -0.19, -0.02, 0.32, 0.81, 0.93, 0.51, 0.08)[frame]
            blade = ((0.56 - phase_swing, 0.46 - phase_swing * 0.34, -0.33 + phase_swing * 0.96)
                     if action == "attack" else (0.18, 0.55, 0.39))
            figure.capsule(target - (0, 0.115, 0.034), target + (0, 0.12, 0.034), 0.044, LEATHER)
            figure.taper(target, target + blade, (0.065, 0.026), (0.025, 0.018), STEEL, sides=4)
        elif not archer:
            figure.taper(target + (-0.06, -0.24, 0.11), target + (-0.06, 0.26, 0.12),
                         (0.12, 0.058), (0.20, 0.058), WOOD, sides=6)
            figure.taper(target + (-0.06, -0.14, 0.166), target + (-0.06, 0.23, 0.176),
                         (0.10, 0.030), (0.16, 0.030), IRON, sides=6)
    return figure


def bow(figure, grip, draw, nocked):
    points = [grip + (0, y, z) for y, z in ((-0.51, 0.01), (-0.38, 0.10), (-0.21, 0.05),
                                            (0, 0), (0.21, 0.05), (0.38, 0.10), (0.51, 0.01))]
    for a, b in zip(points, points[1:]):
        figure.capsule(a, b, 0.037, BRONZE)
    pull = grip + (0, 0, -0.13 - draw * 0.26)
    figure.capsule(points[0], pull, 0.012, LINEN)
    figure.capsule(pull, points[-1], 0.012, LINEN)
    if nocked:
        figure.capsule(pull, grip + (0, 0, 0.23), 0.018, STEEL)


def align_sprite_importer(path, frames):
    pattern = re.compile(r"(?m)(^      name: LocalArms_(\d+)\n      rect:\n        serializedVersion: 2\n)"
                         r"(?:        (?:x|y|width|height): [^\n]*\n){4}"
                         r"      alignment: \d+\n      pivot: \{[^\n]*\}\n")
    text = path.read_text(encoding="utf-8")

    def bounds(match):
        frame = frames[int(match[2])]
        return (f"{match[1]}        x: {frame['x']}\n        y: {frame['y']}\n"
                f"        width: {frame['w']}\n        height: {frame['h']}\n"
                f"      alignment: 9\n      pivot: {{x: {frame['px']:.8f}, y: {frame['py']:.8f}}}\n")

    updated, count = pattern.subn(bounds, text)
    if count != len(frames):
        raise ValueError(f"Expected {len(frames)} existing Unity sprite IDs, found {count}")
    # Keep the original Unity asset identity, subasset IDs and importer flags.
    path.write_text(updated, encoding="utf-8", newline="\n")


def build(role, output, source):
    archer = role == "archer"
    name = "LocalArchers" if archer else "LocalArms"
    source = source / "Archers" if archer else source
    source.mkdir(parents=True, exist_ok=True)
    runtime = output / f"{name}.png"
    atlas = Image.new("RGBA", (ATLAS, ATLAS))
    frames, records = [], []
    for action in ACTIONS:
        sheet = Image.new("RGBA", (CELL * PER_DIRECTION, CELL * len(DIRECTIONS)))
        sheet_path = source / f"FourBiomes_{role}_{action}.png"
        action_records = []
        for direction in range(len(DIRECTIONS)):
            for frame in range(PER_DIRECTION):
                sprite = soldier(role, action, frame).draw(direction)
                sheet.paste(sprite, (CELL * frame, CELL * direction))
                # Clip only the Lanczos fringe, keeping the visible frame and fixed floor anchor.
                core = sprite.getchannel("A").point(lambda v: 255 if v >= 8 else 0).getbbox()
                x0, y0, x1, y1 = core
                w, h = x1 - x0 + 2, y1 - y0 + 2
                x0, y0 = x0 - 1, y0 - 1
                px, py = (ANCHOR[0] - x0) / w, 1 - (ANCHOR[1] - y0) / h
                if not (0 <= x0 <= CELL - w and 0 <= y0 <= CELL - h and
                        1 <= w <= 89 and 1 <= h <= 89 and 0 <= px <= 1 and 0 <= py <= 1):
                    raise ValueError(f"{role} {action} {direction} {frame}: invalid crop or foot anchor")
                index = len(frames)
                x, y = 2 + CELL * (index % 11), 2 + CELL * (index // 11)
                atlas.paste(sprite.crop((x0, y0, x0 + w, y0 + h)), (x, ATLAS - y - h))
                frames.append(dict(x=x, y=y, w=w, h=h, px=px, py=py))
                action_records.append(dict(
                    assetId=f"FourBiomes_{role}_{action}_{DIRECTIONS[direction]}_{frame:02}",
                    familyId=f"FourBiomes_{role}", revision=1, atlasGroup=name,
                    canvasPx=dict(x=w, y=h), sourceOffset=dict(x=CELL * frame + x0, y=CELL * direction + y0),
                    alphaMode="straight", pixelsPerUnit=64, pivot=dict(x=px, y=py),
                    action=action, direction=direction, frameIndex=frame, qaState="integrated",
                ))
        sheet.save(sheet_path, optimize=True)
        sheet_hash = digest(sheet_path)
        for record in action_records:
            records.append(dict(record, rawPath=sheet_path.relative_to(ROOT).as_posix(),
                                rawFileHash=sheet_hash))
    atlas.save(runtime, optimize=True)
    checksum = digest(runtime)
    for record in records:
        record.update(runtimePath=runtime.relative_to(ROOT).as_posix(), runtimeFileHash=checksum)
    write_json(output / f"{name}Frames.json", dict(frames=frames, hash=checksum), compact=True)
    if not archer:
        align_sprite_importer(runtime.with_suffix(".png.meta"), frames)
    write_json(source / "C8.json", {
        "license": "项目原创程序几何、配色与动作。未使用第三方图像、模型或动画。",
        "source": Path(__file__).relative_to(ROOT).as_posix(),
        "records": records,
    })
    print(f"{name}: {len(frames)} frames, SHA-256 {checksum}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--role", choices=("guard", "archer", "all"), default="all")
    args = parser.parse_args()
    for role in (("guard", "archer") if args.role == "all" else (args.role,)):
        build(role, OUTPUT, SOURCE)


if __name__ == "__main__":
    main()
