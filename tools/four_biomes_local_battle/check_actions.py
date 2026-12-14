"""LB03: WebGL local-battle march and victory idle checks."""
import argparse
import json
from datetime import datetime
from functools import partial
from http.server import ThreadingHTTPServer
from io import BytesIO
from pathlib import Path
from threading import Thread
from urllib.parse import quote, urlencode

from PIL import Image
from playwright.sync_api import sync_playwright

from check_web import Handler, HOOK, delta


def check(page, url, output, name, report):
    march = name == "march"
    config = dict(load=3, route=int(march), redSquads=1 if march else 2, blueSquads=1,
                  holdStrength=march, warmup=3 if march else 2, duration=3 if march else 24, size=18)
    report.update(config=config, errors=[], passed=False)
    page.on("pageerror", lambda exc: report["errors"].append(str(exc)))
    page.add_init_script(HOOK)
    canvas = page.locator("#unity-canvas")
    query = urlencode(dict(benchmark=1, config=json.dumps(config)), quote_via=quote)
    with page.expect_console_message(predicate=lambda m: "[LocalBattle] " in m.text, timeout=90000) as capture:
        page.goto(url + "?" + query)
        page.add_style_tag(content="""
            #unity-container {position:fixed!important;inset:0!important;transform:none!important}
            #unity-canvas {width:720px!important;height:1280px!important}
            #unity-footer {display:none}
        """)
        canvas.wait_for(state="visible")
    text = capture.value.text.split("[LocalBattle] ", 1)[1]
    sample = report["sample"] = json.JSONDecoder().raw_decode(text)[0]
    frame = canvas.screenshot(path=output / (name + ".png"))
    image = Image.open(BytesIO(frame)).convert("RGB")
    page.evaluate("""() => new Promise(resolve => {
        const start = performance.now();
        function next(now) { if (now - start < 410) requestAnimationFrame(next); else resolve(); }
        requestAnimationFrame(next);
    })""")
    second = Image.open(BytesIO(canvas.screenshot())).convert("RGB")
    report["centerDelta"] = delta(image, second, (135, 390, 585, 880))
    report["quadFrames"] = page.evaluate("quadFrames.slice(-12)")
    assert not report["errors"], report["errors"]
    assert image.size == (sample["width"], sample["height"]) == (720, 1280)
    assert sample["mode"] == "Full" and sample["holdStrength"] == march
    assert sample["route"] == ("March" if march else "Contact")
    assert sample["renderer"] == "instanced"
    assert sample["drawn"] == sample["alive"] > 0
    if march:
        assert sample["alive"] == 72 and sample["outcome"] == "Running"
        assert sample["moving"] == 2 and sample["attacking"] == 0
        assert report["centerDelta"] > 0.5, "March did not animate"
    else:
        assert sample["outcome"] == "Red"
        assert sample["attacking"] == sample["moving"] == sample["corpses"] == 0, (
            "Victory did not clear attack, march or expired casualties")
        assert report["centerDelta"] > 0, "No survivor idle animation"
    assert report["quadFrames"].count(sample["alive"]) >= 3
    report["passed"] = True


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-battle-actions"))
    args = parser.parse_args()
    args.output.mkdir(parents=True)
    print(args.output.resolve(), flush=True)
    report = dict(case="LB03", build=str(args.build.resolve()))
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(args.build))) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        with sync_playwright() as pw:
            browser = pw.chromium.launch(channel="chrome", headless=True,
                                         args=["--no-proxy-server", "--enable-webgl"])
            for name in ("march", "victory"):
                page = browser.new_page(viewport={"width": 720, "height": 1280}, device_scale_factor=1)
                result = report[name] = {}
                try:
                    check(page, f"http://127.0.0.1:{server.server_port}/", args.output, name, result)
                except Exception as exc:
                    result["failure"] = repr(exc)
                finally:
                    (args.output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf8")
                    page.close()
                print(name, result.get("failure", "PASS"), flush=True)
            browser.close()
        server.shutdown()
    return int(not (report["march"]["passed"] and report["victory"]["passed"]))


if __name__ == "__main__":
    raise SystemExit(main())
