"""Z05. Hold decoration downloads and fail detail-4-4 once on the local Web player.

The 390x844 CSS reference is the pre-split world at half-height 28. Report
ground coverage and retry timings in the browser clock. The four image regions
check for missing terrain while props are unavailable. The recovered image must
also match the intact reference. No artificial delay is added to ground bundles.
"""
import argparse
from collections import Counter
from functools import partial
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import re
from threading import Event, Lock, Thread
from urllib.parse import urlsplit

import numpy as np
from PIL import Image
from playwright.sync_api import expect, sync_playwright

from check_world_zoom import Preview, PROBE


TARGET = "detail-4-4.bundle"
VISIBLE = ("3-4", "4-4", "3-5", "4-5")


class LayerServer(ThreadingHTTPServer):
    def __init__(self, build):
        super().__init__(("127.0.0.1", 0), partial(FaultPreview, directory=str(build)))
        self.lock = Lock()
        self.release = Event()
        self.blocked = Event()
        self.requests = Counter()
        self.expired = Event()


class FaultPreview(Preview):
    def send_head(self):
        name = Path(urlsplit(self.path).path).name
        if name.endswith(".bundle"):
            with self.server.lock:
                self.server.requests[name] += 1
                attempt = self.server.requests[name]
            if name == TARGET and attempt == 1:
                self.send_error(503, "Z05 injected decoration failure")
                return None
            if name.startswith("detail-"):
                self.server.blocked.set()
                if not self.server.release.wait(timeout=10):
                    self.server.expired.set()
                    self.send_error(504, "Z05 gate timed out")
                    return None
        return super().send_head()


def scenario(page, server, output, report):
    canvas = page.locator("#unity-canvas")
    expect(canvas).to_be_visible(timeout=30000)
    page.wait_for_function("""() => z.log.some(e => e.msg.includes('] covered=True size=28.00 ')) &&
        document.querySelector('#unity-loading-bar').style.display === 'none'""", timeout=150000)
    # Only two detail slots exist. Keep both occupied until the surface screenshot
    # even when the target is third or fourth in the nondeterministic first batch.
    assert server.blocked.wait(timeout=5), "No decoration was requested after coverage"
    canvas.screenshot(path=output / "surface.png", scale="css", timeout=5000)
    report["surface"] = page.evaluate("""() => ({ms: performance.now(),
        frame: z.frames.length, events: z.log.slice()})""")
    assert not server.expired.is_set()
    assert not any("] decorate " in e["msg"] for e in report["surface"]["events"])
    server.release.set()
    page.wait_for_function("""tiles => tiles.every(tile =>
        z.log.some(e => e.msg.includes('] decorate tile-' + tile + ' ')))""", arg=list(VISIBLE), timeout=30000)
    page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")
    canvas.screenshot(path=output / "recovered.png", scale="css")
    report["events"] = page.evaluate("z.log")


def compare(output, report):
    def image(path):
        with Image.open(path) as source:
            assert source.size == (390, 844), (path, source.size)
            return np.asarray(source.convert("RGB"), dtype=float)[160:680]

    reference = image(report["reference"])
    surface = image(output / "surface.png")
    recovered = image(output / "recovered.png")
    # Split the Z01 landscape crop into four screen regions. A missing corner
    # should fail independently instead of getting diluted by the rest of the view.
    delta = np.abs(surface - reference).mean(axis=2)
    regions = report["surface_rgb_mae"] = [
        float(chunk.mean()) for row in np.split(delta, 2) for chunk in np.split(row, 2, axis=1)]
    report["final_rgb_mae"] = float(np.abs(recovered - reference).mean())
    report["prop_pixels"] = int((np.abs(recovered - surface).max(axis=2) > 25).sum())
    assert max(regions) < 15, regions
    assert report["final_rgb_mae"] < 5, report["final_rgb_mae"]
    assert report["prop_pixels"] > 500, "No visible decoration change"


def verify(report):
    events = report["events"]
    surface = report["surface"]["events"]
    requests = report["requests"]
    expected = Counter("tile-" + t for t in VISIBLE)

    def tiles(log, action):
        return Counter(m[1] for e in log if (m := re.search(r"] " + action + r" (tile-\d+-\d+) ", e["msg"])))

    assert tiles(surface, "load") == tiles(events, "load") == tiles(events, "decorate") == expected
    assert all(requests[tile + ".bundle"] == 1 for tile in expected)
    assert all(requests[f"detail-{t}.bundle"] == (2 if t == "4-4" else 1) for t in VISIBLE)
    assert [r["status"] for r in report["responses"] if r["name"] == TARGET] == [503, 200]
    assert all("no-store" in r["cache"] for r in report["responses"] if r["status"] == 503)
    assert not report["errors"], report["errors"]
    assert not any("] unload " in e["msg"] or "] covered=False" in e["msg"] for e in events)
    covered = next(e for e in surface if "] covered=True" in e["msg"])
    retry = [e for e in events if "] retry " in e["msg"]]
    assert len(retry) == 1 and "detail-4-4" in retry[0]["msg"], retry
    done = next(e for e in events if "] decorate tile-4-4 " in e["msg"])
    assert covered["ms"] <= retry[0]["ms"] < done["ms"]
    report["covered_ms"] = covered["ms"]
    report["retry_to_decorate_ms"] = done["ms"] - retry[0]["ms"]
    assert 1800 <= report["retry_to_decorate_ms"] < 10000


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--reference", type=Path,
                        default=Path("artifacts/tests/20261213-180443-zoom-warm/initial.png"))
    args = parser.parse_args()
    assert args.reference.is_file(), args.reference
    assert (args.build / "StreamingAssets/BiomeWorld" / TARGET).is_file(), args.build
    args.output.mkdir(parents=True, exist_ok=False)
    report = dict(case="Z05", passed=False, build=str(args.build), reference=str(args.reference),
                  errors=[], responses=[])

    def response(r):
        name = Path(urlsplit(r.url).path).name
        if name.endswith(".bundle"):
            report["responses"].append(dict(name=name, status=r.status,
                                            cache=r.headers.get("cache-control", "")))
        if r.status >= 400 and (name, r.status) != (TARGET, 503):
            report["errors"].append(f"{r.url} {r.status}")

    with LayerServer(args.build) as server, sync_playwright() as p:
        Thread(target=server.serve_forever, daemon=True).start()
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        page.add_init_script(PROBE)
        page.on("pageerror", lambda e: report["errors"].append(str(e)))
        page.on("requestfailed", lambda r: report["errors"].append(f"{r.url} {r.failure}"))
        page.on("response", response)
        try:
            page.goto(f"http://127.0.0.1:{server.server_port}/?streaming=1", wait_until="domcontentloaded")
            scenario(page, server, args.output, report)
            report["requests"] = dict(server.requests)
            compare(args.output, report)
            verify(report)
            report["passed"] = True
            print({k: report[k] for k in ("surface_rgb_mae", "final_rgb_mae", "prop_pixels",
                                           "covered_ms", "retry_to_decorate_ms", "requests")})
        except Exception as exc:
            server.release.set()
            report["failure"] = repr(exc)
            report["requests"] = dict(server.requests)
            if not page.is_closed():
                report["events"] = page.evaluate("z.log")
                page.screenshot(path=args.output / "failure.png", scale="css")
            raise
        finally:
            server.release.set()
            (args.output / "layers.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            browser.close()
            server.shutdown()


if __name__ == "__main__":
    main()
