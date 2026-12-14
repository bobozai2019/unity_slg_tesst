"""CITY-02. Touch a building thumbnail, place the building and revisit the catalog."""
import argparse
import json
from io import BytesIO
from pathlib import Path
from time import monotonic

import numpy as np
from PIL import Image
from playwright.sync_api import expect, sync_playwright


class City:
    def __init__(self, page, args, result):
        self.page = page
        self.args = args
        self.result = result
        self.canvas = page.locator("#unity-canvas")
        page.on("console", lambda msg: result["console"].append(msg.text[:350])
                if msg.type in ("error", "warning") or "Exception:" in msg.text else None)
        page.on("pageerror", lambda exc: result["errors"].append(str(exc)))
        page.on("requestfailed", lambda req: result["errors"].append(f"{req.url} {req.failure}"))
        page.on("response", lambda res: result["errors"].append(f"{res.url} {res.status}")
                if res.status >= 400 else None)
        response = page.goto(args.url, wait_until="domcontentloaded")
        assert response and response.ok and response.headers.get("x-world-build") == args.build, "Wrong player"
        expect(self.canvas).to_be_visible()
        page.wait_for_function("document.querySelector('#unity-loading-bar').style.display === 'none'",
                               timeout=150000)
        self.box = result["box"] = self.canvas.bounding_box()
        self.cdp = page.context.new_cdp_session(page)

    def frame(self, name=None):
        png = self.canvas.screenshot(scale="css")
        if name:
            (self.args.output / f"city-{name}.png").write_bytes(png)
        return np.asarray(Image.open(BytesIO(png)).convert("RGB").resize((360, 640)), dtype=float)

    def wait(self, condition, label, name=None):
        deadline = monotonic() + 30
        while monotonic() < deadline:
            f = self.frame()
            if condition(f):
                self.result["steps"].append(label)
                if name:
                    self.frame(name)
                return f
        raise AssertionError(label)

    def tap(self, x, y):
        # WorldHudLayout units for a 9:16 canvas. Hold down through an input frame.
        point = {"x": self.box["x"] + x * self.box["width"] / 360,
                 "y": self.box["y"] + y * self.box["height"] / 640, "id": 1}
        self.cdp.send("Input.dispatchTouchEvent", {"type": "touchStart", "touchPoints": [point]})
        self.page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
        self.cdp.send("Input.dispatchTouchEvent", {"type": "touchEnd", "touchPoints": []})
        self.page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
        self.result["taps"].append([x, y])

def scenario(city):
    # These checks read the rendered IMGUI controls, not gameplay internals.
    def home(f):
        r, g, b = f[592:607, 280:289].mean(axis=(0, 1))
        return g > r + 30 and b > r + 20

    def catalog(f):
        return f[412:417, 26:42, 0].mean() < 100 and f[440:485, 86:91, 0].mean() > 187

    def valid(f):
        r, g, b = f[590:598, 121:129].mean(axis=(0, 1))
        return g > r + 30 and b > r + 20

    def preview_x(f):
        region = f[230:390, 70:290]
        r, g, b = region.transpose(2, 0, 1)
        x = np.where((g > 145) & (g > r + 60) & (b > r + 25) & (g > b + 12))[1]
        return float(np.median(x) + 70) if x.size > 16 else 0

    city.wait(lambda f: f[60:500, 40:300].std() > 18 and f[60:500, 40:300].mean() > 75, "World")
    city.tap(59, 603)
    city.wait(home, "Home")
    city.tap(309, 603)
    city.wait(lambda f: catalog(f) and f[440:485, 20:27, 0].mean() > 187, "Catalog: market available", "catalog")
    city.tap(49, 459)
    before = city.wait(lambda f: not catalog(f) and valid(f) and preview_x(f) > 0, "Market preview", "candidate")
    origin = city.result["initial_preview_x"] = preview_x(before)
    city.tap(221, 333)
    after = city.wait(lambda f: valid(f) and preview_x(f) > origin + 10, "Relocated market preview", "placed")
    city.result["placed_preview_x"] = preview_x(after)
    city.tap(161, 603)
    city.wait(home, "Confirmed")
    city.tap(309, 603)
    city.wait(lambda f: catalog(f) and f[440:485, 20:27, 0].mean() < 130, "Catalog: market built", "built")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("output", type=Path)
    parser.add_argument("--build", required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    result = dict(case="CITY-02", build=args.build, url=args.url, steps=[], taps=[], errors=[], console=[], passed=False)
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        try:
            city = City(page, args, result)
            scenario(city)
            assert not result["errors"], result["errors"][:3]
            result["passed"] = True
        except Exception as exc:
            result["failure"] = str(exc)
            page.screenshot(path=args.output / "city-failure.png", scale="css", timeout=10000)
            raise
        finally:
            (args.output / "city-smoke.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
            print(result["steps"], result["taps"], result["errors"][:3], result["passed"])
            context.close()
            browser.close()


if __name__ == "__main__":
    main()
