"""WT01: drag the first allied formation into battle in the normal world."""
import argparse
import json
import math
import re
from datetime import datetime
from functools import partial
from http.server import ThreadingHTTPServer
from io import BytesIO
from pathlib import Path
from threading import Thread

from PIL import Image
from playwright.sync_api import sync_playwright

from check_web import HOOK, Handler, delta


def screen(x, z):
    # Opening camera targets the city from 45 degrees at half-height 28.
    px = 1280 / 56
    return (round(360 + x * px), round(640 - z * px / math.sqrt(2)))


def run(page, url, output, report):
    page.add_init_script(HOOK)
    page.on("pageerror", lambda err: report["errors"].append(str(err)))
    page.on("console", lambda msg: report["console"].append(msg.text))
    canvas = page.locator("#unity-canvas")
    response = page.goto(url)
    assert response.ok and page.url == url, page.url
    page.add_style_tag(content="""
        #unity-container {position:fixed!important;inset:0!important;transform:none!important}
        #unity-canvas {width:720px!important;height:1280px!important}
        #unity-footer {display:none}
    """)
    canvas.wait_for(state="visible")

    def shot(name):
        raw = canvas.screenshot(path=output / (name + ".png"))
        return Image.open(BytesIO(raw)).convert("RGB")

    def wait_draws(n):
        page.wait_for_function("mark => window.quadFrames.length >= mark",
                               arg=page.evaluate("quadFrames.length") + n, timeout=15000)

    page.wait_for_function("quadFrames.slice(-90).filter(n => n===162).length >= 75", timeout=90000)
    assert canvas.evaluate("c => [c.width,c.height]") == [720, 1280]
    report["beforeDraws"] = page.evaluate("quadFrames.slice(-30)")
    initial = shot("initial")
    assert initial.size == (720, 1280)
    ally = report["ally"] = screen(-6, -11)
    foe = report["foe"] = screen(-11, -21)
    box = canvas.bounding_box()
    page.mouse.move(box["x"] + ally[0], box["y"] + ally[1])
    page.mouse.down()
    wait_draws(4)
    page.mouse.move(box["x"] + foe[0], box["y"] + foe[1], steps=12)
    wait_draws(5)
    preview = shot("preview")
    report["tipDelta"] = delta(initial, preview, (foe[0]-90, foe[1]-108, foe[0]+90, foe[1]-68))
    page.mouse.up()
    assert report["tipDelta"] > 5, "No attack preview at first enemy"
    # Every 15 simulation ticks the blue squad loses one member and red loses
    # two. Allow for a short interval where corpses are still being submitted.
    mark = page.evaluate("quadFrames.length")
    page.wait_for_function("m => quadFrames.slice(m).filter(n => n <= 156 && n >= 135).length >= 6",
                           arg=mark, timeout=20000)
    engaged = shot("engaged")
    report["afterDraws"] = page.evaluate("m => quadFrames.slice(m)", mark)
    assert min(report["afterDraws"]) <= 156
    first = (440, 1194, 550, 1248)
    second = (576, 1194, 686, 1248)
    report["firstCardDelta"] = delta(initial, engaged, first)
    report["secondCardDelta"] = delta(initial, engaged, second)
    assert report["firstCardDelta"] > 2, "First troop card did not change in combat"
    assert report["secondCardDelta"] < 2, "Second troop card changed unexpectedly"
    assert not report["errors"], report["errors"]
    exceptions = [msg for msg in report["console"] if re.search(r"\w+Exception:|RuntimeError:", msg)]
    assert not exceptions, exceptions
    assert not any("[LocalBattle]" in msg for msg in report["console"]), "Benchmark active on ordinary startup"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-field-web-qa"))
    args = parser.parse_args()
    assert (args.build / "index.html").is_file(), args.build
    bundles = args.build / "StreamingAssets/BiomeWorld"
    assert len(list(bundles.glob("*.bundle"))) == (161 if (bundles / "layers.json").is_file() else 81)
    args.output.mkdir(parents=True)
    print(args.output.resolve(), flush=True)
    report = dict(case="WT01", build=str(args.build.resolve()), errors=[], console=[], passed=False)
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(args.build))) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        with sync_playwright() as p:
            browser = p.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server", "--enable-webgl"])
            page = browser.new_page(viewport={"width": 720, "height": 1280}, device_scale_factor=1)
            try:
                run(page, f"http://127.0.0.1:{server.server_port}/", args.output, report)
                report["passed"] = True
            except Exception as exc:
                report["failure"] = repr(exc)
                report["frames"] = page.evaluate("quadFrames.slice(-100)")
                page.screenshot(path=args.output / "failure.png")
                raise
            finally:
                (args.output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
                browser.close()
                server.shutdown()
    print("WT01 PASS")


if __name__ == "__main__":
    main()
