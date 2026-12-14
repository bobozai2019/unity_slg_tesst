"""Compare representative surface colors in the 3:2 reference and Unity overview images."""

import argparse
import json
import math
from pathlib import Path

from PIL import Image


# Coordinates in 1350 × 900 pixels. Reference and render compositions differ.
# Each paired material uses multiple interior crops to avoid edges and objects.
SAMPLES = {
    "BambooCreekValley": {
        "dry_meadow": ([(811, 600), (915, 583), (753, 691)], [(686, 460), (708, 580), (646, 690)], 11),
        "green_meadow": ([(749, 741), (1013, 727), (596, 849)], [(788, 550), (586, 700), (540, 828)], 10),
        "packed_road": ([(641, 550), (571, 680), (1053, 321)], [(609, 581), (510, 747), (1046, 382)], 7),
        "creek": ([(273, 710), (499, 560), (649, 406)], [(337, 634), (580, 440), (833, 369)], 5),
    },
    "SnowboundMountainPass": {
        "open_snow": ([(1020, 646), (895, 648), (813, 696)], [(157, 160), (667, 416), (739, 543)], 12),
        "packed_road": ([(516, 550), (612, 707), (978, 497)], [(287, 617), (744, 689), (879, 329)], 7),
        "creek": ([(303, 688), (306, 606), (83, 448)], [(400, 326), (560, 236), (235, 358)], 5),
    },
}


def representative_color(image, points, radius):
    histograms = [[0] * 256 for _ in range(3)]
    for x, y in points:
        pixels = image.crop((x - radius, y - radius, x + radius + 1, y + radius + 1))
        for index, band in enumerate(pixels.split()):
            for value, frequency in enumerate(band.histogram()):
                histograms[index][value] += frequency

    medians = []
    for histogram in histograms:
        midpoint = sum(histogram) / 2
        count = 0
        for value, frequency in enumerate(histogram):
            count += frequency
            if count >= midpoint:
                medians.append(value)
                break
    return medians


def overview(path):
    with Image.open(path) as image:
        return image.convert("RGB").resize((1350, 900), Image.Resampling.LANCZOS)


def relative_distance(reference, render):
    return round(100 * math.dist(reference, render) / math.hypot(*reference), 2)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reference", nargs=2, required=True, type=Path, metavar=("VALLEY", "SNOW"))
    parser.add_argument("--before", required=True, type=Path)
    parser.add_argument("--after", required=True, type=Path)
    args = parser.parse_args()
    result = {}
    for (scene, materials), path in zip(SAMPLES.items(), args.reference, strict=True):
        baseline = overview(args.before / f"{scene}-overview.png")
        current = overview(args.after / f"{scene}-overview.png")
        reference = overview(path)
        result[scene] = {}
        for material, (reference_points, scene_points, radius) in materials.items():
            target = representative_color(reference, reference_points, radius)
            before = representative_color(baseline, scene_points, radius)
            after = representative_color(current, scene_points, radius)
            result[scene][material] = {
                "reference_rgb": target,
                "before_rgb": before,
                "after_rgb": after,
                "before_percent": relative_distance(target, before),
                "after_percent": relative_distance(target, after),
            }
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
