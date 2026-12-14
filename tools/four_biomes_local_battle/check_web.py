"""LB01: run the 72-soldier WebGL HUD and instancing smoke test locally."""
import argparse
import json
from datetime import datetime
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from io import BytesIO
from pathlib import Path
from threading import Thread
from urllib.parse import quote, urlencode

from PIL import Image, ImageChops, ImageStat
from playwright.sync_api import sync_playwright


class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass


# Collect submissions for real WebGL instanced triangle quads per animation frame.
HOOK = """(() => {
    const proto = WebGL2RenderingContext.prototype;
    const draws = window.quadFrames = [];
    let count = 0;
    for (const name of ["drawElementsInstanced", "drawArraysInstanced"]) {
        const fn = proto[name];
        proto[name] = function(...args) {
            const indexed = name === "drawElementsInstanced";
            if (args[0] === this.TRIANGLES && args[indexed ? 1 : 2] === 6)
                count += args[indexed ? 4 : 3];
            return fn.apply(this, args);
        };
    }
    function track() {
        if (count) draws.push(count);
        count = 0;
        requestAnimationFrame(track);
    }
    requestAnimationFrame(track);
})();"""


def delta(a, b, rect):
    diff = ImageChops.difference(a.crop(rect), b.crop(rect))
    return sum(ImageStat.Stat(diff).mean) / 3


def run(page, url, output, report):
    config = dict(load=3, redSquads=1, blueSquads=1, holdStrength=True,
                  warmup=2, duration=3, size=18)
    page.add_init_script(HOOK)
    page.on("pageerror", lambda exc: report["errors"].append(str(exc)))
    page.on("console", lambda msg: report["console"].append(msg.text))
    canvas = page.locator("#unity-canvas")

    def shot(name=None):
        raw = canvas.screenshot()
        if name:
            (output / (name + ".png")).write_bytes(raw)
        return Image.open(BytesIO(raw)).convert("RGB")

    def click(x, y):
        # Retain pointer down through a Unity input frame, including software WebGL.
        box = canvas.bounding_box()
        page.mouse.move(box["x"] + x, box["y"] + y)
        page.mouse.down()
        frames(4)
        page.mouse.up()
        frames(4)

    def frames(n):
        page.evaluate("""n => new Promise(resolve => {
            function next() { if (--n) requestAnimationFrame(next); else resolve(); }
            requestAnimationFrame(next);
        })""", n)

    with page.expect_console_message(
            predicate=lambda msg: "[LocalBattle] {" in msg.text, timeout=90000) as capture:
        query = dict(benchmark=1, config=json.dumps(config, separators=(",", ":")))
        page.goto(url + "?" + urlencode(query, quote_via=quote))
        page.add_style_tag(content="""
            #unity-container {position:fixed!important;inset:0!important;transform:none!important}
            #unity-canvas {width:720px!important;height:1280px!important}
            #unity-footer {display:none}
        """)
        canvas.wait_for(state="visible")
    msg = capture.value.text.split("[LocalBattle] ", 1)[1]
    sample = report["sample"] = json.JSONDecoder().raw_decode(msg)[0]
    report["quadFrames"] = page.evaluate("quadFrames.slice(-30)")
    active = shot("active")
    assert (sample["width"], sample["height"]) == active.size == (720, 1280)
    assert sample["mode"] == "Full" and sample["holdStrength"]
    assert sample["alive"] == sample["minDrawn"] == sample["maxDrawn"] == 72
    assert sample["renderer"] == "instanced" and report["quadFrames"].count(72) >= 3
    assert sample["attacking"] == 2
    click(360, 1220)
    menu = shot("expanded")
    report["openedDelta"] = delta(active, menu, (20, 1090, 700, 1260))
    assert report["openedDelta"] > 10, "HUD controls failed to expand"
    click(99, 1220)
    paused = shot("paused")
    report["pauseLabelDelta"] = delta(menu, paused, (19, 1180, 181, 1260))
    report["statusDelta"] = delta(menu, paused, (265, 22, 455, 68))
    assert report["pauseLabelDelta"] > 1 and report["statusDelta"] > 1, "Pause HUD did not change"
    frames(12)
    center = (220, 490, 500, 790)
    report["pausedMotion"] = delta(paused, shot(), center)
    assert report["pausedMotion"] < .3, "Units changed while paused"
    click(99, 1220)
    frames(12)
    report["resumeMotion"] = delta(paused, shot(), center)
    assert report["resumeMotion"] > .5, "Units failed to resume"
    assert not report["errors"], report["errors"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-battle-web-smoke"))
    args = parser.parse_args()
    assert (args.build / "index.html").is_file(), args.build
    args.output.mkdir(parents=True)
    print(args.output.resolve(), flush=True)
    report = dict(case="LB01", build=str(args.build.resolve()), errors=[], console=[], passed=False)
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
                page.screenshot(path=args.output / "failure.png")
                raise
            finally:
                (args.output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
                browser.close()
                server.shutdown()
    print("LB01 PASS")


if __name__ == "__main__":
    main()
