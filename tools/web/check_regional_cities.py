"""CITY-03. Touch the four system-city entries and match each rendered wall outline."""
import argparse
import hashlib
import json
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

import numpy as np
from playwright.sync_api import sync_playwright

from check_city_construction import City


# Interior parapet corners measured on the four portrait PlayMode captures at 360x640.
SHAPES = {
    "frost": [(80,241), (280,241), (280,381), (80,381)],
    "oasis": [(133,233), (226,233), (287,276), (287,331), (226,381), (133,381), (73,331), (73,276)],
    "bamboo": [(122,256), (237,256), (297,365), (62,365)],
    "frontier": [(120,239), (240,239), (296,310), (239,382), (120,382), (64,310)],
}


def wall_scores(frame):
    scores = {}
    for key, corners in SHAPES.items():
        start = np.asarray(corners, dtype=float)
        delta = np.roll(start, -1, axis=0) - start
        normal = np.stack([delta[:, 1], -delta[:, 0]], axis=1) / np.linalg.norm(delta, axis=1)[:, None]
        sample = start[:, None, :] + delta[:, None, :] * np.linspace(.13, .87, 24)[None, :, None]
        # Compare the two sides of the projected wall edge. Allow small rasterization offsets.
        xy = sample[None, :, :, :] + normal[None, :, None, :] * np.arange(-5, 6)[:, None, None, None]
        x, y = np.rint(xy).astype(int).transpose(3,0,1,2)
        rgb = frame[y, x]
        contrasts = np.abs(rgb[4:] - rgb[:-4]).mean(axis=3).clip(max=100)
        scores[key] = round(float(contrasts.mean(axis=2).max(axis=0).mean()), 2)
    return scores


def directory(frame):
    # Sample the inner left edge of each row, away from the label and rounded corners.
    for i in range(4):
        y = 84 + 49 * i
        r, g, b = frame[y-6:y+6, 210:218].mean(axis=(0, 1))
        # IMGUI's dark panel is (30,48,51) in the editor and (96,119,123)
        # in WebGL. The focused entry uses the button's brighter green.
        normal = any(max(abs(r-a), abs(g-c), abs(b-d)) < 12
                     for a, c, d in ((30, 48, 51), (96, 119, 123)))
        focused = g > r + 40 and b > r + 30 and abs(g-b) < 22
        if not (normal or focused):
            return False
    return True


# The world begins at (-198, -480). Each column spans 132, each row 192.
# These are the tiles containing the four city centers from Frontier.json.
CITY_TILES = {"frost": "tile-5-6", "oasis": "tile-5-3", "bamboo": "tile-2-2", "frontier": "tile-4-5"}


class BundleAudit:
    def __init__(self, page, args, result):
        self.folder = args.verify_bundles / "StreamingAssets" / "BiomeWorld"
        self.version = args.build
        self.pending = []
        self.records = result["bundles"] = []
        self.verified = set()
        self.full = {}
        assert self.folder.is_dir(), self.folder
        page.on("response", self.observe)

    def observe(self, response):
        path = urlsplit(response.url).path
        if path.endswith(".bundle"):
            self.pending.append(response)

    def check(self, stop):
        # Read response bodies promptly, before Chrome evicts earlier transfers.
        while self.pending:
            response = self.pending.pop(0)
            path = urlsplit(response.url).path
            name = path.rsplit("/", 1)[-1]
            headers = response.headers
            record = dict(stop=stop, path=path, url=response.url, status=response.status,
                          build=headers.get("x-world-build"), contentRange=headers.get("content-range"))
            self.records.append(record)
            assert record["build"] == self.version, record
            assert response.status in (200, 304) and not record["contentRange"], f"Partial or failed bundle: {record}"
            assert path.endswith("/StreamingAssets/BiomeWorld/" + name), record
            record["expected"] = hashlib.sha256((self.folder / name).read_bytes()).hexdigest()
            assert parse_qs(urlsplit(response.url).query).get("v") == [record["expected"]], record
            if response.status == 304:
                # A revalidation carries no payload. Only trust a previously checked
                # full transfer at this exact URL from the current browser context.
                assert response.url in self.full, f"No verified full response: {record}"
                source = self.full[response.url]
                record.update(bytes=0, reusedResponseIndex=source,
                              reusedSha256=self.records[source]["sha256"])
                assert record["reusedSha256"] == record["expected"], record
            else:
                data = response.body()
                record.update(bytes=len(data), sha256=hashlib.sha256(data).hexdigest())
                assert record["sha256"] == record["expected"], record
                self.full[response.url] = len(self.records) - 1
            self.verified.add(name)

    def ready(self, stop):
        self.check(stop)
        return {"palette.bundle", CITY_TILES[stop] + ".bundle"} <= self.verified


def visit(city, audit=None):
    city.wait(lambda f: f[20:48, 272:280, 1].mean() - f[20:48, 272:280, 0].mean() > 28
              and f[60:500, 40:300].std() > 18, "World and city directory button")
    if audit:
        audit.check("start")
    for key, row in (("frost", 1), ("oasis", 2), ("bamboo", 3), ("frontier", 0)):
        city.tap(307, 34)
        city.wait(directory, "Directory before " + key, "directory" if row == 1 else None)
        city.tap(276, 84 + 49 * row)
        previous = None

        def focused(frame):
            nonlocal previous
            # A system-city mesh can settle over the low-resolution overview
            # before the streaming queue has reached the city-center tile.
            if audit and not audit.ready(key):
                previous = None
                return False
            if directory(frame):
                return False
            scores = wall_scores(frame)
            city.result["walls"][key] = scores
            rivals = max(score for shape, score in scores.items() if shape != key)
            if scores[key] < 36 or scores[key] < rivals + 8:
                previous = None
                return False
            # Require consecutive matching frames with a settled camera. Ignore the HUD.
            area = frame[185:438, 10:350]
            stable = previous is not None and np.abs(area - previous).mean() < 3
            previous = area
            return stable

        city.wait(focused, key + " wall outline", key)
        if audit:
            audit.check(key)
        print(key, city.result["walls"][key], flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("output", type=Path)
    parser.add_argument("--build", required=True)
    parser.add_argument("--verify-bundles", type=Path, metavar="PLAYER",
                        help="Check actual WebGL bundle responses against this FourBiomesWorld build")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    result = dict(case="CITY-03", build=args.build, url=args.url, walls={}, steps=[], taps=[], errors=[], console=[], passed=False)
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        try:
            audit = BundleAudit(page, args, result) if args.verify_bundles else None
            city = City(page, args, result)
            visit(city, audit)
            assert not result["errors"], result["errors"][:3]
            result["passed"] = True
        except Exception as exc:
            result["failure"] = str(exc)
            page.screenshot(path=args.output / "regional-failure.png", scale="css", timeout=10000)
            raise
        finally:
            (args.output / "regional-smoke.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
            print(result["steps"], result["taps"], result["errors"][:3], result["passed"])
            context.close()
            browser.close()


if __name__ == "__main__":
    main()
