"""MOBILE-01. Confirm that a pinned FourBiomesWorld preview streams and pans on touch."""
import argparse
import json
import re
from io import BytesIO
from pathlib import Path
from time import monotonic
from urllib.parse import urlsplit

import numpy as np
from PIL import Image
from playwright.sync_api import expect, sync_playwright


def read_frame(canvas):
    png = canvas.screenshot(scale="css")
    pixels = np.asarray(Image.open(BytesIO(png)).convert("L").resize((130, 231)), dtype=float)
    return png, pixels


def horizontal_shift(before, after):
    # Match terrain outside the HUD. A change in animated units alone cannot prove a pan.
    area = before[44:182, 12:84]
    costs = [float(np.abs(area - after[44:182, 12+i:84+i]).mean()) for i in range(44)]
    best = int(np.argmin(costs))
    return dict(shift_css_px=3 * best, static_mae=round(costs[0], 2), aligned_mae=round(costs[best], 2))


def pan(page, box):
    session = page.context.new_cdp_session(page)
    for step in range(9):
        touch = {"x": box["x"] + box["width"] * (.34 + .03 * step),
                 "y": box["y"] + box["height"] * .43, "id": 1}
        session.send("Input.dispatchTouchEvent", {"type": "touchMove" if step else "touchStart",
                                                   "touchPoints": [touch]})
        page.evaluate("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))")
    session.send("Input.dispatchTouchEvent", {"type": "touchEnd", "touchPoints": []})
    session.detach()


def smoke(page, args, report):
    errors = report["errors"]
    resources = report["resources"]

    def received(response):
        path = urlsplit(response.url).path
        if response.status >= 400:
            errors.append(f"HTTP {response.status} {path}")
        elif response.url.startswith(("http:", "https:")):
            if response.headers.get("x-world-build") != args.build:
                errors.append(f"Unexpected build for {path}")
            resources[path] = response.status

    def console(msg):
        line = msg.text.strip()
        if msg.type == "error" or re.search(
                r"STALE_NAV|MeshCollider|Exception:|shader.{0,80}(?:fail|not supported|error)|"
                r"ERROR: Shader|failed to (?:load|download)|abort\(", line, re.I):
            errors.append(line[:500])
        if msg.type == "warning" or "[BiomeWorld]" in line:
            report["events"].append(line[:350])

    page.on("response", received)
    page.on("requestfailed", lambda r: errors.append(f"{r.failure} {r.url}"))
    page.on("console", console)
    page.on("pageerror", lambda e: errors.append(str(e)[:500]))
    page.on("dialog", lambda d: (errors.append(d.message[:500]), d.dismiss()))
    response = page.goto(args.url, wait_until="domcontentloaded", timeout=60000)
    assert response and response.ok and response.headers.get("x-world-build") == args.build, "Wrong build"
    canvas = page.locator("#unity-canvas")
    expect(canvas).to_be_visible()
    page.wait_for_function("document.querySelector('#unity-loading-bar').style.display === 'none'",
                           timeout=150000)
    box = report["canvas"] = canvas.bounding_box()
    assert abs(box["width"] - 390) < 1 and abs(box["height"] - 390 * 16 / 9) < 1, box
    assert box["y"] >= 0 and box["y"] + box["height"] <= 844 and box["x"] >= 0, box
    deadline = monotonic() + 60
    while monotonic() < deadline:
        png, before = read_frame(canvas)
        terrain = before[44:182, 12:114]
        streamed = any("/tile-" in r and r.endswith(".bundle") for r in resources)
        if streamed and terrain.mean() > 70 and terrain.std() > 12:
            break
    else:
        raise AssertionError("No streamed terrain in the canvas")
    (args.output / "mobile-before.png").write_bytes(png)
    assert any(r.endswith("/palette.bundle") for r in resources), "Missing palette"
    pan(page, box)
    deadline = monotonic() + 20
    while monotonic() < deadline:
        png, after = read_frame(canvas)
        motion = report["pan"] = horizontal_shift(before, after)
        if motion["shift_css_px"] > 15 and motion["aligned_mae"] < .8 * motion["static_mae"]:
            break
    else:
        raise AssertionError(f"Touch did not pan terrain to the right: {motion}")
    (args.output / "mobile-after.png").write_bytes(png)
    assert not errors, errors[:4]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("output", type=Path)
    parser.add_argument("--build", required=True, help="Expected X-World-Build header")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    report = dict(case="MOBILE-01", url=args.url, build=args.build, resources={}, events=[], errors=[], passed=False)
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        try:
            smoke(page, args, report)
            report["passed"] = True
        except Exception as exc:
            report["failure"] = str(exc)[:800]
            if not page.is_closed():
                page.screenshot(path=args.output / "mobile-after.png", scale="css", timeout=10000)
            raise
        finally:
            (args.output / "mobile-smoke.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            print("MOBILE-01", report["passed"], len(report["resources"]), report.get("pan"), report["errors"][:3])
            context.close()
            browser.close()


if __name__ == "__main__":
    main()
