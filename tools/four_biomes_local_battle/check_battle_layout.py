"""MS02: keep the 9:16 battle canvas centered and the bottom controls usable."""
import argparse
import json
from datetime import datetime
from io import BytesIO
from pathlib import Path

from PIL import Image
from playwright.sync_api import sync_playwright

from check_web import HOOK, delta


def check(page, report, output, mobile):
    page.add_init_script(HOOK)
    page.on("pageerror", lambda error: report["errors"].append(str(error)))
    response = page.goto(report["url"])
    assert response.ok
    canvas = page.locator("#unity-canvas")
    canvas.wait_for(state="visible")
    page.locator("#unity-loading-bar").wait_for(state="hidden", timeout=90000)

    def frames(n):
        page.wait_for_function("start => quadFrames.length >= start",
                               arg=page.evaluate("quadFrames.length") + n, timeout=30000)

    def shot(name):
        return Image.open(BytesIO(page.screenshot(path=output / f"{name}.png"))).convert("RGB")

    def layout(name):
        frames(30)
        width, height = page.evaluate("[innerWidth, innerHeight]")
        box = canvas.bounding_box()
        buffer = canvas.evaluate("c => [c.width,c.height]")
        info = report[name] = dict(viewport=[width, height], canvas=box, buffer=buffer)
        print(name, info, flush=True)
        image = shot(name)
        assert (width, height) == (page.viewport_size["width"], page.viewport_size["height"])
        assert image.size == (width, height)
        w, h = box["width"], box["height"]
        x, y = box["x"], box["y"]
        assert min(x, y, width - x - w, height - y - h) >= -.1, info
        assert abs(x + w / 2 - width / 2) <= 1 and abs(y + h / 2 - height / 2) <= 1, info
        assert abs(w - min(width, height * 9 / 16)) <= 1 and abs(h - w * 16 / 9) <= 1, info
        assert abs(buffer[0] - w) <= 1 and abs(buffer[1] - h) <= 1, info
        assert canvas.evaluate("""c => {
            const b = c.getBoundingClientRect();
            return [b.left + 2, b.right - 2].every(x => [b.top + 2, b.bottom - 2]
                .every(y => document.elementFromPoint(x, y) === c));
        }"""), "An overlay intercepts a corner of the canvas"
        return image

    if mobile:
        layout("portrait")
        return

    before = layout("desktop")
    box = report["desktop"]["canvas"]
    w, h = box["width"], box["height"]
    # LocalBattlePanel draws its controls on a 360-wide logical canvas.
    click = report["parameters"] = dict(x=271 * w / 360, y=h - 37 * w / 360)
    canvas.click(position=click, delay=100)
    frames(8)
    panel = shot("parameters")
    rect = (box["x"] + w * .1, box["y"] + h * .45,
            box["x"] + w * .9, box["y"] + h * .85)
    report["panelDelta"] = delta(before, panel, rect)
    assert report["panelDelta"] > 10, "The parameter panel did not open"
    page.set_viewport_size(dict(width=320, height=720))
    layout("narrow")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--url", required=True)
    args = parser.parse_args()
    output = Path("artifacts/tests") / datetime.now().strftime("%Y%m%d-%H%M%S-battle-layout")
    output.mkdir(parents=True)
    print(output.resolve(), flush=True)
    report = dict(case="MS02", url=args.url, passed=False, errors=[])
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server", "--enable-webgl"])
        try:
            for mobile in (False, True):
                options = dict(is_mobile=True, has_touch=True, user_agent=p.devices["Pixel 7"]["user_agent"]) if mobile else {}
                viewport = dict(width=390, height=844) if mobile else dict(width=1582, height=924)
                page = browser.new_page(viewport=viewport, device_scale_factor=1, **options)
                check(page, report, output, mobile)
                assert not report["errors"], report["errors"]
                page.close()
            report["passed"] = True
        except Exception as exc:
            report["failure"] = repr(exc)
            raise
        finally:
            (output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            browser.close()
    print("MS02 PASS")


if __name__ == "__main__":
    main()
