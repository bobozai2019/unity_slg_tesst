"""Prepare the painted meadow detail data texture used by the terrain shader."""

from pathlib import Path
from statistics import median

from PIL import Image


def main():
    source = Path(__file__).with_name("MeadowSurfaceInk-source.png")
    project = source.parents[3]
    destination = project / "sanguo/Assets/Game/Content/Biomes/AutumnFoothills/MeadowSurfaceInk.png"
    size = 512
    margin = 28
    img = Image.open(source).convert("RGB").resize((size + margin, size + margin), Image.Resampling.LANCZOS)
    colors = img.load()
    pixels = []
    for y in range(size):
        for x in range(size):
            # The overlap is feathered into the opposing edge, keeping the center untouched.
            sx = x / margin if x < margin else 1.0
            sy = y / margin if y < margin else 1.0
            wx = sx * sx * (3.0 - 2.0 * sx)
            wy = sy * sy * (3.0 - 2.0 * sy)
            wrap_x = x + size if x < margin else x
            wrap_y = y + size if y < margin else y
            blend = []
            for channel in range(3):
                upper = colors[x, y][channel] * wx + colors[wrap_x, y][channel] * (1.0 - wx)
                lower = colors[x, wrap_y][channel] * wx + colors[wrap_x, wrap_y][channel] * (1.0 - wx)
                blend.append(upper * wy + lower * (1.0 - wy))
            pixels.append(tuple(blend))

    # Normalize to neutral detail data so the map's grass and soil colors drive the palette.
    centers = [median(pixel[i] for pixel in pixels) for i in range(3)]
    spreads = []
    for i in range(3):
        ordered = sorted(pixel[i] for pixel in pixels)
        spreads.append(max(5, ordered[int(len(ordered) * .94)] - ordered[int(len(ordered) * .06)]))
    output = Image.new("RGB", (size, size))
    detail = [
        tuple(max(0, min(255, round(128 + 142 * (pixel[i] - centers[i]) / spreads[i]))) for i in range(3))
        for pixel in pixels
    ]
    output.putdata(detail)
    edge = output.load()

    # Align the opposite edge texels with a narrow falloff for repeated bilinear sampling.
    def match_pair(first, second):
        a, b = edge[first], edge[second]
        return tuple((u + v) / 2 for u, v in zip(a, b))

    def feather_pairs(pair):
        for line in range(size):
            mean_color = match_pair(*pair(line, 0))
            for step in range(8):
                weight = 1 - step / 8
                for point in pair(line, step):
                    edge[point] = tuple(round(source * (1 - weight) + mean * weight)
                                        for source, mean in zip(edge[point], mean_color))

    feather_pairs(lambda y, step: ((step, y), (size-1-step, y)))
    feather_pairs(lambda x, step: ((x, step), (x, size-1-step)))
    output.save(destination, optimize=True)


if __name__ == "__main__":
    main()
