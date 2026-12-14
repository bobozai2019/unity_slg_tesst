"""Z01 (world) / Z04 (--stress). Exercise the Web player with two real CDP touch contacts.

Each cycle starts with a settled close view. first_ms and last_ms measure
tile installation logs after leaving overview-only mode, including preloads.
covered_ms measures the first covered=True log after that same transition.
It measures readiness in Unity, not GPU presentation or physical phone latency.
Frame intervals are browser rAF from reversing the gesture through settlement.
Resource Timing counts bundle fetches, including local cache hits.
"""
import argparse
import json
import math
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from threading import Thread

import numpy as np
from PIL import Image
from playwright.sync_api import expect, sync_playwright

from launch_battle import Preview


PROBE = """
window.z = {log: [], frames: [], marks: {}};
for (const method of ['log','warn','error','info']) {
    const original = console[method];
    console[method] = function(...args) {
        const msg = args.join(' ');
        if (msg.includes('[BiomeWorld]'))
            z.log.push({ms: performance.now(), frame: z.frames.length, msg: msg.trim()});
        original.apply(this, args);
    };
}
requestAnimationFrame(function frame(t) { z.frames.push(t); requestAnimationFrame(frame); });
performance.setResourceTimingBufferSize(2000);
"""


def run(page, output, report):
    canvas = page.locator("#unity-canvas")
    expect(canvas).to_be_visible(timeout=30000)
    page.wait_for_function("document.querySelector('#unity-loading-bar').style.display === 'none'",
                           timeout=150000)
    box = report["canvas"] = canvas.bounding_box()
    cdp = page.context.new_cdp_session(page)

    def mark(name):
        page.evaluate("name => z.marks[name] = performance.now()", name)

    def touch(kind, radius=None):
        contacts = [] if radius is None else [
            dict(x=box['x'] + box['width'] * (.5 + sign * radius),
                 y=box['y'] + box['height'] * .5, id=i)
            for i, sign in [(1, -1), (2, 1)]]
        cdp.send("Input.dispatchTouchEvent", {"type": kind, "touchPoints": contacts})
        page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")

    def settle():
        page.wait_for_function("""() => z.log.some(e => e.msg.includes('] load tile-')) &&
            performance.now() - z.log.at(-1).ms > 1600""", timeout=60000)

    def photo(name):
        canvas.screenshot(path=output / (name + ".png"), scale="css")

    settle()
    if report["case"] == "Z04":
        assert page.evaluate("z.log.some(e => e.msg.includes('size=8.00 '))"), "Expected stress start H8"
        photo("stress-start")
        touch("touchStart", .36)
        for i in range(1, 12):
            touch("touchMove", .36 * 4 ** (-i / 12))
        touch("touchEnd")
        settle()
        # H80.77 warms the surrounding ground. H101.22 also brings the two
        # eastern decorations into view, without crossing H104 into the overview.
        peak = 11 if report["warm_edge"] else 9
        touch("touchStart", .36)
        for i in range(1, peak + 1):
            touch("touchMove", .36 * 4 ** (-i / 12))
        settle()
        if report["warm_edge"]:
            report["edge_prepared"] = page.evaluate("""() => z.log.filter(e =>
                e.msg.includes('] decorate tile-4-4 ') || e.msg.includes('] decorate tile-4-5 ')
            ).map(e => e.msg.split(' |')[0])""")
            assert len(set(report["edge_prepared"])) == 2, "Both eastern details must be ready"
            assert not page.evaluate("z.log.some(e => e.msg.includes('overview only=True'))")
        for i in reversed(range(peak)):
            touch("touchMove", .36 * 4 ** (-i / 12))
        touch("touchEnd")
        settle()
    photo("initial")
    for name, steps in [("held", 12), ("rapid", 4)]:
        mark(name)
        touch("touchStart", .36)
        for i in range(1, steps + 1):
            touch("touchMove", .36 * 4 ** (-i / steps))
        page.wait_for_function("""name => z.log.some(e =>
            e.ms >= z.marks[name] && e.msg.includes('overview only=True'))""", arg=name, timeout=5000)
        if name == "held":
            page.wait_for_timeout(2000)  # Deliberate user dwell on the overview.
            photo("overview")
        mark(name + "_reverse")
        for i in reversed(range(steps)):
            touch("touchMove", .36 * 4 ** (-i / steps))
        touch("touchEnd")
        mark(name + "_end")
        page.wait_for_function("""name => z.log.some(e =>
            e.ms >= z.marks[name + '_reverse'] && e.msg.includes('overview only=False'))""",
                               arg=name, timeout=5000)
        settle()
        mark(name + "_settled")
        photo(name)


def summarize(page, report):
    report.update(page.evaluate("""() => ({...z, requests: performance.getEntriesByType('resource')
        .filter(e => e.name.includes('.bundle')).map(e => ({url: e.name, ms: e.startTime,
        duration: e.duration, bytes: e.transferSize, body: e.encodedBodySize}))})"""))
    frames = report.pop("frames")
    for name in ["held", "rapid"]:
        m = report["marks"]
        if name + "_settled" not in m:
            continue
        events = [e for e in report["log"] if m[name] <= e["ms"] <= m[name + "_settled"]]
        exit_event = next(e for e in events if 'overview only=False' in e["msg"])
        start = exit_event["ms"]
        covered = next((e for e in events[events.index(exit_event) + 1:] if '] covered=True' in e["msg"]), None)
        loads = [e["ms"] - start for e in events if e["ms"] >= start and '] load tile-' in e["msg"]]
        requests = [r for r in report["requests"] if m[name] <= r["ms"] <= m[name + "_settled"]]
        seen = {r["url"] for r in report["requests"] if r["ms"] < m[name]}
        gaps = sorted(b - a for a, b in zip(frames, frames[1:])
                      if m[name + "_reverse"] <= a <= m[name + "_settled"])
        report[name] = dict(first_ms=loads[0] if loads else None, last_ms=loads[-1] if loads else None,
                            covered_ms=covered['ms'] - start if covered else None,
                            covered_frames=covered['frame'] - exit_event['frame'] if covered else None,
                            loads=sum('] load tile-' in e['msg'] for e in events),
                            unloads=sum('] unload tile-' in e['msg'] for e in events),
                            requests=len(requests), transferred=sum(r['bytes'] for r in requests),
                            repeated=sum(r["url"] in seen for r in requests),
                            first_visits=sum(r["url"] not in seen for r in requests),
                            frame_count=len(gaps), raf_p95_ms=gaps[math.ceil(.95 * len(gaps)) - 1],
                            raf_max_ms=max(gaps))
        print(name, report[name])


def verify_return(output, report):
    # Fixed 390 x 844 CSS capture. Exclude top and bottom HUD from image comparison.
    def region(name):
        with Image.open(output / (name + ".png")) as image:
            return np.asarray(image.convert("RGB"), dtype=float)[160:680]

    initial = region("initial")
    delta = report["mean_abs_rgb"] = {
        name: float(np.abs(region(name) - initial).mean()) for name in ("overview", "held", "rapid")
    }
    assert delta["overview"] > 10, f"Overview did not visibly change: {delta}"
    for name in ("held", "rapid"):
        assert delta[name] < 5, f"{name} close view did not recover: {delta}"
        if report["verify_warm"]:
            metrics = report[name]
            assert metrics["covered_ms"] is not None and metrics["covered_ms"] < 150, (name, metrics)
            assert metrics["covered_frames"] == 0, (name, metrics)
            assert metrics["loads"] == metrics["requests"] == 0, (name, metrics)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--stress", action="store_true", help="Z04: start the mobile battle package at H8")
    parser.add_argument("--warm-edge", action="store_true",
                        help="Z04: prewarm eastern decorations at H101 instead of ground alone at H81")
    parser.add_argument("--verify-warm", action="store_true",
                        help="Require same-rAF coverage within 150 ms and no additional tile loads or bundle fetches")
    args = parser.parse_args()
    if args.warm_edge and not args.stress:
        parser.error("--warm-edge requires --stress")
    assert (args.build / "index.html").is_file()
    args.output.mkdir(parents=True, exist_ok=False)
    report = dict(case="Z04" if args.stress else "Z01", build=str(args.build), verify_warm=args.verify_warm,
                  warm_edge=args.warm_edge,
                  passed=False, errors=[], console=[])
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Preview, directory=str(args.build))) as server, \
            sync_playwright() as p:
        Thread(target=server.serve_forever, daemon=True).start()
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        page.add_init_script(PROBE)
        page.on("console", lambda e: report["console"].append(e.text[:350])
                if e.type in ("warning", "error") or "Exception:" in e.text else None)
        page.on("pageerror", lambda e: report["errors"].append(str(e)))
        page.on("requestfailed", lambda r: report["errors"].append(f"{r.url} {r.failure}"))
        page.on("response", lambda r: report["errors"].append(f"{r.url} {r.status}") if r.status >= 400 else None)
        try:
            page.goto(f"http://127.0.0.1:{server.server_port}/?streaming=1", wait_until="domcontentloaded")
            run(page, args.output, report)
            summarize(page, report)
            verify_return(args.output, report)
            assert not report["errors"], report["errors"]
            assert not any('] retry ' in e['msg'] for e in report['log']), "Bundle retries"
            report["passed"] = True
        except Exception as exc:
            report["failure"] = str(exc)
            if not page.is_closed():
                if "log" not in report:
                    summarize(page, report)
                page.screenshot(path=args.output / "failure.png", scale="css")
            raise
        finally:
            (args.output / "zoom.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            browser.close()
            server.shutdown()


if __name__ == "__main__":
    main()
