"""Procedural L8 source studies for FourBiomesWorld. No Unity assets are read or written."""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image


ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT / "asset-sources/Terrain/FourBiomesWorld/GroundNoise/Candidates"
N = 512
SEED = 613240
# Pixel centres in a top-down PNG, with light coming from its upper right.
X, Y = np.meshgrid((np.arange(N) + .5) / N, (np.arange(N) + .5) / N)
FX, FY = np.meshgrid(np.fft.rfftfreq(N) * N, np.fft.fftfreq(N) * N)
TAU = 2 * np.pi


def smooth(t):
    t = np.clip(t, 0, 1)
    return t * t * (3 - 2 * t)


def step(low, high, values):
    return smooth((values - low) / (high - low))


def normal(a):
    return (a - a.mean()) / a.std()


def relief(a, radius=3):
    """Signed lighting difference, with the edge sampled around the tile."""
    return np.roll(a, (-radius, radius), (0, 1)) - np.roll(a, (radius, -radius), (0, 1))


def fetch(a, x, y):
    """Bilinear interpolation at arbitrary periodic coordinates."""
    u, v = x * N - .5, y * N - .5
    i, j = np.floor(u).astype(int), np.floor(v).astype(int)
    fx, fy = u - i, v - j
    p = a[j % N, i % N] * (1 - fx) + a[j % N, (i + 1) % N] * fx
    q = a[(j + 1) % N, i % N] * (1 - fx) + a[(j + 1) % N, (i + 1) % N] * fx
    return p * (1 - fy) + q * fy


def patch(cx, cy, rx, ry, angle, extra=1.05):
    """Small local brush frame. A stroke crossing a seam continues on the opposite edge."""
    cs, sn = np.cos(angle), np.sin(angle)
    dx = extra * (rx * abs(cs) + ry * abs(sn))
    dy = extra * (ry * abs(cs) + rx * abs(sn))
    ix = np.arange(int(np.floor(cx - dx)), int(np.ceil(cx + dx)) + 1)
    iy = np.arange(int(np.floor(cy - dy)), int(np.ceil(cy + dy)) + 1)
    x, y = ix[None, :] - cx, iy[:, None] - cy
    return np.ix_(iy % N, ix % N), (x * cs + y * sn) / rx, (y * cs - x * sn) / ry


class Tile:
    def __init__(self, seed):
        self.rng = np.random.Generator(np.random.PCG64(seed))

    def wash(self, nx, ny=None, angle=0):
        """Periodic continuous-tone noise. Axes set the spectral widths in cycles per tile."""
        cs, sn = np.cos(angle), np.sin(angle)
        q = ((FX * cs + FY * sn) / nx) ** 2 + ((FY * cs - FX * sn) / (ny or nx)) ** 2
        spectrum = np.fft.rfft2(self.rng.standard_normal((N, N)))
        return normal(np.fft.irfft2(spectrum * np.exp(-.5 * q)))

    def warp(self, extent=.012):
        return tuple(p + extent * (self.wash(4) + .21 * self.wash(13) + .06 * self.wash(29))
                     for p in (X, Y))

    def cells(self, nx, ny, x=X, y=Y, jitter=.88, hexagonal=False):
        """A jittered periodic Voronoi tessellation with facet height and local coordinates."""
        u, v = x * nx, y * ny
        i, j = np.floor(u).astype(int), np.floor(v).astype(int)
        dx, dy, tone = self.rng.random((3, ny, nx))
        first, second = np.full_like(X, 20.), np.full_like(X, 20.)
        du, dv, color = np.zeros_like(X), np.zeros_like(X), np.zeros_like(X)
        for sy in (-1, 0, 1):
            for sx in (-1, 0, 1):
                ix, iy = i + sx, j + sy
                key = iy % ny, ix % nx
                shift = .5 * (iy % 2 - .5) if hexagonal else 0
                a = u - (ix + .5 + shift + jitter * (dx[key] - .5))
                b = v - (iy + .5 + jitter * (dy[key] - .5))
                d = a * a + b * b
                closer = d < first
                second = np.minimum(second, np.maximum(d, first))
                first = np.minimum(d, first)
                du, dv = np.where(closer, a, du), np.where(closer, b, dv)
                color = np.where(closer, tone[key], color)
        distance = np.sqrt(first)
        return distance, np.sqrt(second) - distance, du, dv, color

    def strokes(self, count, width, height, angle, scatter, style="bristle", bend=.18):
        """Build a field by laying down individual strokes with taper and a loaded edge."""
        a = np.zeros_like(X)
        rand = self.rng.uniform
        for cx, cy in self.rng.uniform(0, N, (count, 2)):
            rx, ry = rand(*width), rand(*height)
            key, u, v = patch(cx, cy, rx, ry, angle + rand(-scatter, scatter), 1 + bend)
            v = v + rand(-bend, bend) * u ** 2
            if style == "bristle":
                edge = abs(v) + .07 * np.sin(v * 20 + u * 2)
                coverage = smooth((1 - edge ** 3 - abs(u + v * .12) ** 5) * 3)
                load = .85 + .13 * np.cos(17 * v + u) + .14 * u
            elif style == "leaf":
                coverage = smooth((1 - abs(u) ** 1.4 - abs(v) ** 1.35) * 4)
                load = .88 - .22 * v + .20 * u
            elif style == "round":
                coverage = smooth((1 - u * u - v * v) * 1.35)
                load = .83 - .22 * v
            else:
                raise ValueError(style)
            a[key] += coverage * (load * rand(-1, 1) - .10 * v)
        return a

    def macro(self, k):
        a = self.wash
        x, y = self.warp(.022)
        if k == 1:  # Cloud masses with translucent smaller blooms.
            layer = fetch(a(5), x, y)
            return .72 * layer + .45 * a(8) + .17 * a(16) + .07 * a(36)
        if k == 2:  # Posterised hills with a narrow highlighted terrace lip.
            h = fetch(a(3.6), x, y) + .25 * a(10) + .06 * a(31)
            level = h * 1.18
            return np.floor(level) + smooth((level % 1) / .14) + .19 * relief(h, 5) + .12 * a(15)
        if k == 3:  # Meandering primary channels and intermittent side channels.
            main = abs(fetch(a(3, 5, -.36), x, y))
            side = abs(fetch(a(8), x, y))
            return (.36 * a(3) + .28 * main - 1.45 * np.exp(-4 * main ** 2)
                    - .52 * np.exp(-17 * side ** 2) * smooth(1 - main) + .09 * a(15))
        if k == 4:  # Scumbled, crossing flat brushes.
            blocks = self.strokes(125, (36, 86), (11, 31), -.41, .43)
            blocks += .53 * self.strokes(230, (18, 60), (6, 14), .37, .61)
            return .85 * fetch(blocks, X + .003 * a(16), Y + .003 * a(18)) + .6 * a(5)
        if k == 5:  # Overlapping islands leave broad untouched gaps.
            h = self.strokes(96, (17, 63), (18, 40), 0, 3, "round")
            islands = fetch(h, x, y) + .17 * a(4)
            return .26 * islands + step(.05, .27, islands) + .7 * step(.5, .72, islands) + .09 * a(18)
        if k == 6:  # Large irregular polyhedral crests, softened by a second wash.
            _, lip, dx, dy, color = self.cells(6, 7, X + .001 * a(14), Y + .001 * a(14))
            planes = np.maximum(abs(dx - .23 * dy), abs(dy + dx * .34))
            return .8 * color - .54 * planes + .35 * lip + .30 * (dx - dy) + .085 * a(7)
        if k == 7:  # Wind pulled out across the entire wash.
            return fetch(a(2, 9, -.32), x, y) + .25 * fetch(a(4, 22, -.41), x, y) + .34 * a(4)
        # Broken dry tidal marks around three translucent puddles.
        h = fetch(a(4), x, y) + .085 * a(27)
        pools = sum(.38 * step(t - .24, t + .24, h) - .52 * np.exp(-((h - t) / .20) ** 2)
                    for t in (-1.22, -.06, 1.18))
        return .14 * a(6) + pools + .06 * a(40)

    def meadow(self, k):
        a, rand = self.wash, self.rng.uniform
        x, y = self.warp(.008)
        base = .73 * a(8) + .44 * a(17) + .25 * a(38)
        if k in (1, 7):
            # Leaves fan out from a shared root, with varied density across meadows.
            leafy = k == 7
            result = .29 * base
            for cx, cy in rand(0, N, (710 if leafy else 1150, 2)):
                if base[int(cy), int(cx)] < -.45 and rand() < .80:
                    continue
                span = rand(5, 13)
                facing = rand(0, TAU) if leafy else rand(-1.68, -.87)
                count = self.rng.integers(3, 6)
                for angle in np.linspace(-1, 1, count) * (2.26 if leafy else .79) + facing:
                    angle += rand(-.16, .16)
                    length = span * rand(.32, .65)
                    width = length * rand(.50, .85) if leafy else rand(.95, 2.4)
                    key, u, v = patch(cx + length * np.cos(angle), cy + length * np.sin(angle),
                                      length, width, angle, 1.32)
                    q = u ** 2 + v ** 2 * (1 - .57 * u) if leafy else abs(u) + (v + .29 * u ** 2) ** 2
                    coverage = smooth(3.2 * (1 - q))
                    result[key] += coverage * ((.53 + .69 * u) * rand(.7, 1.25) - .20 * v)
                if leafy:
                    key, u, v = patch(cx, cy, span * .34, span * .29, facing)
                    result[key] += 1.24 * smooth(2 * (1 - u ** 2 - v ** 2))
            return result
        if k == 2:  # Cushion islands of moss with a thin pigment rim.
            mass = self.strokes(610, (5, 21), (5, 16), 0, 3.14, "round")
            h = fetch(mass, x, y) + .18 * base + .046 * a(77)
            lip = np.exp(-((h - .04) / .12) ** 2)
            return .5 * h + .60 * step(-.15, .03, h) + .31 * lip + .10 * relief(h, 2)
        if k == 3:  # Bent blades pulled through a larger underpainting.
            blades = self.strokes(3150, (8, 25), (1.2, 3.6), -.52, .21, "leaf", .38)
            sweep = fetch(blades + .55 * a(6, 33, -.52), x, y)
            return sweep + .65 * a(7, 13, -.5) + .16 * base
        if k == 4:  # Worn earth breaks through grass. Only the margin gets loose marks.
            field = fetch(a(8), x, y) + .34 * a(19)
            edge = self.strokes(2200, (3, 12), (1.3, 4), -.8, 1.02, "leaf")
            turf = step(-.47, .59, field + .52 * edge + .18 * a(71))
            return 1.5 * turf + .24 * base + .3 * edge * step(-.55, .43, field)
        if k == 5:  # Dark grass traces the sides of fine drainage channels.
            _, joint, _, _, _ = self.cells(9, 11, x, y)
            wet = np.exp(-((joint - .11) / .135) ** 2)
            banks = self.strokes(1200, (3, 9), (2, 5), -.79, .65, "bristle")
            return wet * (.65 + .29 * base + .19 * banks) + .26 * base + .09 * banks
        if k == 6:  # Crop rows follow changes in elevation but stop at a field boundary.
            _, joint, _, _, tone = self.cells(5, 6, x, y)
            rows = 28 * y + 7 * x + .19 * a(3) + 1.7 * tone
            blades = self.strokes(2000, (3, 8), (1.5, 4), -.9, .32, "leaf")
            field = .38 * np.cos(TAU * rows + .28 * blades) + .70 + .20 * blades
            return field * smooth(joint / .15) * step(-1.64, -.12, base) + .24 * base
        # Tightly packed and deliberately angular brushwork, in two directions.
        dabs = self.strokes(1580, (7, 21), (4, 9), .34, .31)
        cross = self.strokes(1220, (5, 16), (3, 7), -1.02, .44)
        return .51 * base + dabs * step(-.88, .33, base) + .78 * cross * step(-1, .4, -base)

    def sand(self, k):
        a, rand = self.wash, self.rng.uniform
        x, y = self.warp(.009)
        basin = a(4.5)
        fine = a(31, 48, -.35)
        ripples = np.sin(TAU * (32 * y - 9 * x + .09 * a(9)))
        if k == 1:  # Parallel combs taper into intervening empty sand.
            strength = step(-.75, .57, a(7, 12, -.45))
            crests = 42 * y - 15 * x + .22 * a(6) + .11 * a(12)
            return (.26 * basin + .13 * fine + np.sin(TAU * crests) * strength
                    + .23 * ripples * (1 - strength) - .26 * np.sin(TAU * 2 * crests) * strength)
        if k == 2:
            h = .08 * basin + .045 * ripples
            for cx, cy in rand(0, N, (100, 2)):
                span = rand(16, 45)
                key, u, v = patch(cx, cy, span, span * .74, rand(-.65, -.20), 1.5)
                tail = smooth(1 - u * u)
                face = (v + .34 - rand(.64, 1.26) * u ** 2 + .24 * u ** 3) / (.31 + .66 * tail)
                mound = np.exp(-((face + .22) / .45) ** 2)
                ridge = np.exp(-((face + .02) / .15) ** 2)
                shadow = np.exp(-((face - .19) / .24) ** 2)
                h[key] += smooth(1 - abs(u) ** 4) * (.51 * mound + .61 * ridge - .87 * shadow)
            return fetch(h, .64 * X + .36 * x, .57 * Y + .43 * y) + .03 * fine
        if k == 3:  # Crossing ridges at two angles with a feathered change of direction.
            main = TAU * (23 * y - 8 * x + .25 * a(5))
            cross = TAU * (19 * x + 13 * y + .22 * a(6))
            strength = step(-.97, .97, a(5, 7))
            return (.79 * np.sin(main) * (1 - .8 * strength) + np.cos(cross) * (.18 + .71 * strength)
                    + .22 * basin + .09 * fine + .11 * ripples)
        if k == 4:
            # Asymmetric crests, long gentle windward slope, narrow shaded face.
            phase = 13 * y - 5 * x + .34 * a(3) + .06 * a(8)
            crest = np.sin(TAU * phase) - .49 * np.sin(TAU * 2 * phase)
            skip = step(-1.56, .39, a(6))
            return .26 * basin + crest * skip + .15 * ripples * (1 - .52 * skip) + .062 * fine
        if k == 5:
            h = .08 * basin + .047 * ripples
            for cx, cy in rand(0, N, (260, 2)):
                key, u, v = patch(cx, cy, rand(14, 45), rand(4, 14), rand(-.45, -.16), 1.3)
                v += .26 * u ** 2
                tail = (1 - u) * .48
                body = smooth(1 - (v / (.18 + .78 * tail)) ** 2 - abs(u) ** 4)
                h[key] += body * (.24 - 1.33 * v) * (.27 + tail)
            return fetch(h, x, y) + .025 * fine
        if k == 6:
            _, seam, _, _, color = self.cells(14, 13, x + .001 * fine, y)
            crust = .25 * color + .31 * np.exp(-((seam - .11) / .08) ** 2) - .55 * smooth(1 - seam / .064)
            flats = step(-1.4, .92, basin)
            return flats * crust + .15 * basin + .17 * ripples * (1 - flats) + .046 * fine
        if k == 7:
            h = .041 * basin
            for cx, cy in rand(0, N, (106, 2)):
                span = rand(27, 53)
                key, u, v = patch(cx, cy, span, span * .87, rand(-.5, .5))
                r = np.hypot(u, v)
                peak = np.cos(self.rng.integers(3, 6) * np.arctan2(v, u) + 1.8 * r)
                # A flat-ended ridge divides each pair of sloping faces.
                h[key] += smooth(1 - r) * (.64 + 1.75 * r * (1 - np.sqrt((1 - peak) * .5)))
            return relief(h, 3) + .24 * h + .021 * ripples
        h = .075 * basin + .04 * fine
        for cx, cy in rand(0, N, (72, 2)):
            key, u, v = patch(cx, cy, rand(27, 58), rand(23, 48), rand(-.74, .1))
            arc = np.hypot(.91 * u, v + 1.06)
            phase = TAU * (rand(2.1, 3.3) * arc)
            h[key] += smooth(1 - u * u - v * v) * (np.sin(phase) - .28 * np.sin(2 * phase))
        return fetch(h, .45 * X + .55 * x, .45 * Y + .55 * y) + .062 * ripples

    def snow(self, k):
        a, rand = self.wash, self.rng.uniform
        x, y = self.warp(.011)
        wash = .36 * a(5) + .14 * a(11)
        if k == 1:
            quilt = np.zeros_like(X)
            for cx, cy in rand(0, N, (180, 2)):
                radius = rand(14, 39)
                for _ in range(3):
                    px, py = (cx, cy) + rand(-.58, .58, 2) * radius
                    key, u, v = patch(px, py, radius, rand(.54, .92) * radius, rand(-.7, .7))
                    mound = smooth(1 - u * u - v * v) * rand(.63, 1.13)
                    quilt[key] = np.maximum(quilt[key], mound)
            drift = fetch(quilt, .55 * X + .45 * x, .55 * Y + .45 * y)
            return .65 * drift + .63 * relief(drift, 4) + .40 * wash
        if k == 2:  # A slow wind sweep underneath knife-shaped drifts.
            ridges = self.strokes(415, (12, 46), (3, 9), -.29, .26, "leaf", .43)
            h = fetch(np.maximum(ridges, 0) + .22 * a(3, 19, -.29), x, y)
            return .60 * h + .67 * relief(h, 2) + .72 * wash
        if k == 3:  # Exposed planes seen through thin snow.
            _, seam, dx, dy, color = self.cells(13, 15, X + .001 * a(20), Y + .001 * a(20))
            rocks = .48 + .37 * color + .22 * (dy - dx) + .41 * smooth(1 - seam / .091)
            bare = step(.52, 1.3, a(6) + .28 * a(15) - .37 * (dx - dy) - .32 * color)
            return .41 * wash - bare * rocks + .10 * relief(bare, 2)
        if k == 4:  # Steep overhanging lips cast shadows onto a softer snow sheet.
            h = fetch(a(6, 9, -.16), x, y) + .18 * a(15)
            ledge = step(-.24, .13, h)
            shadow = np.maximum(0, np.roll(ledge, (5, -4), (0, 1)) - ledge)
            rolled = np.exp(-((h - .32) / .44) ** 2)
            return .36 * ledge + .26 * rolled - .60 * shadow + .50 * wash
        if k == 5:
            _, seam, _, _, value = self.cells(9, 10, X + .003 * a(8), Y + .003 * a(8))
            _, branch, _, _, _ = self.cells(21, 16, X + .001 * a(21), Y + .001 * a(24))
            lines = smooth(1 - seam / .074) + .6 * smooth(1 - branch / .092) * smooth(1 - seam / .4)
            fracture = lines - .81 * np.roll(lines, (2, -2), (0, 1))
            return fracture * step(-1.1, .22, a(6)) + .32 * value + .48 * wash + .049 * a(42)
        if k == 6:
            pits = np.zeros_like(X)
            for cx, cy in rand(0, N, (235, 2)):
                radius = rand(5, 25)
                key, u, v = patch(cx, cy, radius, radius * rand(.6, 1.1), rand(-.76, .22))
                hollow = smooth((1 - u ** 2 - v ** 2) * 1.65)
                pits[key] = np.maximum(pits[key], hollow * rand(.4, 1))
            h = fetch(pits, x * .32 + X * .68, y * .32 + Y * .68)
            return .28 * wash - .23 * h - .56 * relief(h, 3)
        if k == 7:
            ice = np.zeros_like(X)
            for cx, cy in rand(0, N, (315, 2)):
                span = rand(12, 38)
                key, u, v = patch(cx, cy, span, span * rand(.2, .48), rand(-2.5, -.4), 1.3)
                v += .28 * u ** 2
                ribs = np.cos(TAU * (rand(4, 7) * (u - .47 * abs(v))))
                ice[key] += smooth(1 - u ** 2 - v ** 2) * (.53 + .43 * ribs + .34 * np.exp(-82 * v ** 2))
            return ice + .31 * relief(ice, 1) + .88 * wash
        h = fetch(a(3.5, 5.4, .38), x, y) + .24 * a(9) + .05 * a(18)
        rounded = np.tanh(.78 * h)
        return .53 * wash + rounded + .37 * relief(rounded, 7)

    def rock(self, k):
        a, rand = self.wash, self.rng.uniform
        x, y = self.warp(.004)
        stone = .32 * a(8) + .15 * a(21) + .067 * a(62)
        if k == 1:
            # Gently folded beds, shifted along intermittent vertical joints.
            fault = step(-.10, .10, a(8, 3))
            bed = (29 * y + 4 * X + .20 * a(3) + .32 * fault) % 1
            sediment = .3 * a(4, 38) + .55 * stone
            return (sediment + .76 * (1 - bed) + .32 * np.exp(-((bed - .12) / .07) ** 2)
                    - .47 * smooth((bed - .81) / .19))
        if k == 2:
            # Chipped granite faces, narrow dark joints, broad planes between them.
            _, seam, u, v, face = self.cells(10, 11, x + .0014 * a(31), y + .0014 * a(31))
            edge = smooth(seam / .22)
            chips = self.strokes(1150, (2, 9), (2, 5), .36, .92)
            return (.54 * face + .31 * (u - v) + .38 * edge + .44 * relief(edge, 2)
                    + .58 * stone + .23 * chips * (1 - edge))
        if k == 3:
            _, seam, u, v, height = self.cells(16, 18, X + .001 * a(12), Y, .34, True)
            cap = step(.02, .24, seam)
            flat = cap + .27 * np.floor(4 * height) + .11 * (u - v)
            return .74 * flat + .42 * relief(flat, 3) - .39 * smooth(1 - seam / .064) + .45 * stone
        if k == 4:  # Lay small rounded cobbles into the gaps between larger ones.
            h = np.zeros_like(X)
            for count, r1, r2 in ((380, 9, 21), (1250, 3, 9)):
                for cx, cy in rand(0, N, (count, 2)):
                    r = rand(r1, r2)
                    key, u, v = patch(cx, cy, r, r * rand(.57, .98), rand(-1, 1))
                    cobble = smooth(1 - (u * u + v * v) ** 2) * rand(.46, 1) * (.55 + .45 * r / 21)
                    h[key] = np.maximum(h[key], cobble)
            h = fetch(h, x, y)
            return .78 * h + .62 * relief(h, 2) + .19 * stone
        if k == 5:
            # Shear the lattice by a full tile to avoid a discontinuity on the diagonal.
            _, seam, u, v, face = self.cells(8, 28, x, y + x, .92)
            bevel = smooth(seam / .27)
            fracture = np.maximum(abs(u), abs(v + .51 * u))
            return .87 * face + .39 * bevel - .54 * fracture + .47 * relief(bevel, 2) + .38 * stone
        if k == 6:
            grooves = abs(fetch(a(13, 2.2), x, y))
            cut = np.exp(-8 * grooves ** 2) * step(-1.43, .61, a(4, 6))
            sediment = np.sin(TAU * (24 * y + .32 * a(3)))
            return .41 * stone + .15 * sediment + .25 * a(19, 2) - cut - .5 * relief(cut, 2)
        if k == 7:
            u = x + .008 * a(8) + .001 * a(61)
            v = y + .017 * a(7) + .002 * a(42)
            main = np.exp(-33 * fetch(a(3.8, 7, .56), u, v) ** 2)
            side = np.exp(-76 * fetch(a(7, 12, -.32), u, v) ** 2)
            return .62 * stone + .92 * main + .49 * side * step(-1, .75, a(9)) + .095 * a(4, 29, .54)
        chips = np.zeros_like(X)
        for cx, cy in rand(0, N, (1650, 2)):
            rx = rand(4, 17)
            key, u, v = patch(cx, cy, rx, rx * rand(.32, .89), rand(-1.4, .4))
            slope = rand(-.5, .5)
            planes = np.maximum.reduce((v, -v + u * slope, .87 * u + .35 * v, -.89 * u - .46 * v))
            edge = smooth((.84 - planes) / .17)
            face = (u + v * rand(-.87, .82)) > -.12
            tone = .31 * face + rand(-.06, .53) - .22 * v
            chips[key] = chips[key] * (1 - edge) + tone * edge
        return chips + .41 * relief(chips, 1) + .32 * stone


# The in-game influence of each scalar differs. Keep midtones and contrast
# comparable between studies of the same material, without hard clipping.
KINDS = {"Macro": .18, "Meadow": .255, "Sand": .205, "Snow": .225, "Rock": .235}


def candidate(kind, index, seed):
    tile = Tile(seed)
    values = getattr(tile, kind.lower())(index)
    # Dry brush tooth at a scale just below the main paint. Rock needs crisper edges.
    tooth = tile.wash(28, 76, -.22) * .055 + tile.wash(74) * .027
    field = normal(values) + tooth
    ink = .5 + .49 * np.tanh((KINDS[kind] / .42) * field)
    return np.rint(255 * ink).astype(np.uint8)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Recompute and compare without writing files.")
    parser.add_argument("--kind", choices=KINDS, help="Render one group. Run without --kind to update the ledger.")
    args = parser.parse_args()
    labels = json.loads((DEST / "candidates.json").read_text(encoding="utf-8"))
    if set(labels) != set(KINDS) or any(len(rows) != 8 for rows in labels.values()):
        raise ValueError("Expected eight studies for each of five materials")
    records = []
    digests = set()
    for group, kind in enumerate(KINDS, 1):
        if args.kind and args.kind != kind:
            continue
        folder = DEST / kind
        if not args.check:
            folder.mkdir(parents=True, exist_ok=True)
        for index, label in enumerate(labels[kind], 1):
            seed = SEED + group * 100 + index
            pixels = candidate(kind, index, seed)
            path = folder / f"{index:02}.png"
            if not args.check and (not path.exists() or not same_pixels(path, pixels)):
                Image.fromarray(pixels).save(path, compress_level=9)
            if not same_pixels(path, pixels):
                raise ValueError(f"Pixel mismatch: {path}")
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            if digest in digests:
                raise ValueError(f"Duplicate candidate: {path}")
            digests.add(digest)
            records.append(dict(assetId=f"GroundStudy{kind}{index:02}", familyId=f"GroundStudies{kind}",
                                revision=1, toolMode="procedural", seed=seed, rawPath=path.relative_to(ROOT).as_posix(),
                                rawFileHash=digest, canvasPx=dict(x=N, y=N), alphaMode="none", qaState="candidate",
                                **label))
        print(kind, "8/8", flush=True)
    if not args.kind:
        ledger = dict(source=Path(__file__).resolve().relative_to(ROOT).as_posix(),
                      license="项目原创程序纹理。未使用外部图像。", records=records)
        path = DEST / "C8.json"
        if args.check:
            if json.loads(path.read_text(encoding="utf-8")) != ledger:
                raise ValueError("Ledger mismatch")
        else:
            path.write_text(json.dumps(ledger, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def same_pixels(path, pixels):
    with Image.open(path) as image:
        return image.mode == "L" and image.size == (N, N) and np.array_equal(pixels, np.asarray(image))


if __name__ == "__main__":
    main()
