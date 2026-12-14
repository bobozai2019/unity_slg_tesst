"""Fit original player-city masters to the existing Unity canvas and team-mask contract."""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "asset-sources/PlayerCity/Starter/r1"
OUTPUT = ROOT / "sanguo/Assets/Game/Content/Shared/PlayerCity"
CANVASES = {1: (1024, 888), 7: (512, 442), 9: (512, 490), 14: (512, 390),
            15: (512, 429), 29: (400, 372), 51: (333, 256), 52: (304, 209), 53: (398, 281)}
TEAM = {1, 7, 9, 14}


def original_art(path, size):
    master = Image.open(path).convert("RGBA")
    alpha = master.getchannel("A")
    minimum, maximum = alpha.getextrema()
    if minimum != 0 or maximum < 245:
        raise ValueError(f"Need isolated transparent art in {path}")
    art = master.crop(alpha.point(lambda value: 255 if value >= 17 else 0).getbbox())
    width, height = size
    inset = max(4, width // 100)
    art.thumbnail((width - 2 * inset, height - 2 * inset), Image.Resampling.LANCZOS)
    result = Image.new("RGBA", size)
    result.paste(art, ((width - art.width) // 2, height - art.height - inset))
    return result


def team_mask(image):
    rgb = np.asarray(image, dtype=np.int32)
    r, g, b, alpha = rgb.transpose(2, 0, 1)
    # Team tint is authored on cyan textiles. Grays, skin and wood stay outside the mask.
    chroma = np.minimum(g, b) - r
    mask = np.clip((chroma - 19) * 12, 0, 255) * np.minimum(alpha, 245) // 245
    if (mask >= 133).sum() < 50:
        raise ValueError("Team textile was not detected")
    return Image.fromarray(mask.astype(np.uint8)).convert("RGB")


def map_icon():
    # Keep the emblem within the existing world-marker ring and preserve transparent margins.
    factor = 3
    stage = Image.new("RGBA", (136 * factor, 76 * factor))
    draw = ImageDraw.Draw(stage)

    def face(points, light):
        draw.polygon([(x * factor, y * factor) for x, y in points], fill=(light, light, light, 255))

    face(((9, 54), (46, 40), (124, 53), (110, 65), (64, 72)), 181)
    face(((9, 54), (64, 63), (110, 57), (124, 53), (124, 60), (110, 67), (64, 73), (9, 60)), 112)
    face(((24, 36), (52, 38), (52, 62), (24, 58)), 206)
    face(((52, 38), (107, 33), (108, 55), (52, 62)), 159)
    face(((34, 37), (58, 26), (100, 30), (96, 38), (52, 45)), 236)
    face(((43, 29), (59, 32), (59, 49), (43, 45)), 221)
    face(((59, 32), (83, 28), (85, 45), (59, 49)), 184)
    face(((30, 30), (51, 14), (81, 14), (102, 31), (60, 39)), 220)
    face(((30, 30), (51, 14), (57, 16), (60, 36), (60, 39)), 175)
    face(((60, 39), (57, 16), (81, 14), (102, 31)), 202)
    face(((54, 14), (53, 10), (79, 9), (81, 14)), 245)
    face(((53, 57), (62, 50), (72, 51), (73, 60), (53, 62)), 105)
    face(((66, 12), (68, 2), (70, 2), (69, 13)), 235)
    face(((69, 2), (85, 5), (78, 10), (69, 8)), 225)
    return stage.resize((136, 76), Image.Resampling.LANCZOS)


def record(label, source, runtime, size, rationale):
    def entry(location):
        return location.relative_to(ROOT).as_posix(), hashlib.sha256(location.read_bytes()).hexdigest()

    raw_path, raw_hash = entry(source)
    asset_path, asset_hash = entry(runtime)
    return dict(assetId=label, familyId="FourBiomesPlayerCityStarter", revision=1,
                rawPath=raw_path, rawFileHash=raw_hash, runtimePath=asset_path,
                runtimeFileHash=asset_hash, canvasPx=dict(x=size[0], y=size[1]),
                selection=rationale, qaState="integrated")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--type", type=int, choices=CANVASES, action="append")
    args = parser.parse_args()
    types = args.type or CANVASES
    masks = []
    records = []
    for number in types:
        path = SOURCE / f"{number}.png"
        size = CANVASES[number]
        art = original_art(path, size)
        color = OUTPUT / f"{number}.png"
        art.save(color, optimize=True)
        records.append(record(f"StarterArt{number}", path, color, size, "原创独立造型、底座落边留透明安全边"))
        if number in TEAM:
            mask = team_mask(art)
            mask_path = OUTPUT / f"Team{number}.png"
            mask.save(mask_path, optimize=True)
            masks.append((number, int((np.asarray(mask)[:, :, 0] >= 133).sum())))
            records.append(record(f"StarterTeam{number}", path, mask_path, size, "彩图同框，青色织物提取至线性红通道"))
    if args.type is None:
        mark = OUTPUT / "MapIcons.png"
        mark_source = SOURCE / "WorldMark.png"
        emblem = map_icon()
        emblem.save(mark_source, optimize=True)
        canvas = Image.new("RGBA", (256, 192))
        canvas.paste(emblem.resize((160, 90), Image.Resampling.LANCZOS), (48, 51))
        canvas.save(mark, optimize=True)
        records.append(record("StarterWorldMark", mark_source, mark, canvas.size,
                              "独立绘制的小型带旗望楼，居中在远景圆环内"))
        prompts = json.loads((SOURCE / "prompts.json").read_text(encoding="utf-8"))
        data = {
            "license": "起始建筑为项目内按文字原创生成，未上传参考图。远景城标为项目原创程序几何。",
            "prompts": prompts, "records": records,
        }
        (SOURCE / "C8.json").write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("Player city sprites:", list(types), "mask pixels:", masks)


if __name__ == "__main__":
    main()
