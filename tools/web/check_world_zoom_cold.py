"""Z02. Revisit expired tiles, then pan across the overview to uncached land.

First/last tile install times are relative to overview only=False. A negative
time means the tile was installed during the approach. Last includes preloads.
covered_ms times Unity visibility readiness, not the physical screen refresh.
The secondary far route estimate uses the two final-view center tiles only.
Other fetched tiles can still be visible during the zoom.
Browser rAF samples span the reverse pinch through 1.6 s of log inactivity.
Far requests and installs start at overview only=True, including pan prefetch.
Expired requests and installs start at the reverse gesture. Marks use the same
performance.now() clock as Resource Timing. The interval between the last pan
and reverse includes the far-overview capture. UnityCache can return a bundle
without a Resource Timing entry, so log its no-revalidation events separately.
"""
import argparse
import json
import math
import re
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from urllib.parse import urlsplit

import numpy as np
from PIL import Image
from playwright.sync_api import expect, sync_playwright

from check_world_zoom import PROBE, Preview
from serve_mobile_stress import FieldPackage, compressed_assets


CACHE_PROBE = """
z.cache = [];
window.addEventListener('touchmove', () => {
    if (z.marks.far_pan_start && !z.marks.far_reverse)
        z.marks.far_pan_last_move = performance.now();
}, {capture: true, passive: true});
const logCache = console.log;
console.log = function(...args) {
    if (typeof args[0] === 'string' && args[0].includes('[UnityCache]') && args[0].includes('.bundle'))
        z.cache.push({ms: performance.now(), msg: args[0]});
    logCache.apply(this, args);
};
"""


def scenario(page, report, output):
    canvas = page.locator("#unity-canvas")
    expect(canvas).to_be_visible(timeout=30000)
    page.wait_for_function("document.querySelector('#unity-loading-bar').style.display === 'none'",
                           timeout=150000)
    box = report["canvas"] = canvas.bounding_box()
    cdp = page.context.new_cdp_session(page)

    def mark(name):
        page.evaluate("name => z.marks[name] = performance.now()", name)

    def touch(kind, radius=None, y=.5):
        contacts = [] if radius is None else [
            dict(x=box["x"] + box["width"] * (.5 + sign * radius),
                 y=box["y"] + box["height"] * y, id=i)
            for i, sign in [(1, -1), (2, 1)]]
        cdp.send("Input.dispatchTouchEvent", {"type": kind, "touchPoints": contacts})
        page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")

    def settle(key):
        page.wait_for_function("""([key, layered]) => {
            const state = z.log.findLast(e => e.msg.includes('] covered='));
            if (!state || state.ms < z.marks[key] || !state.msg.includes('] covered=True')) return false;
            if (layered) {
                const visible = z.log.findLast(e => e.msg.includes('] visible tiles='));
                const tiles = visible?.msg.match(/tile-\\d+-\\d+/g) ||
                    (key.startsWith('far') ? ['tile-4-3'] : ['tile-3-4','tile-3-5','tile-4-4','tile-4-5']);
                for (const tile of tiles) {
                    const last = z.log.findLast(e => e.msg.includes('] decorate ' + tile) ||
                        e.msg.includes('] unload ' + tile));
                    if (!last || !last.msg.includes('] decorate ')) return false;
                }
            }
            return performance.now() - z.log.at(-1).ms > 1600;
        }""", arg=[key, report["layered"]], timeout=60000)

    def photo(name):
        canvas.screenshot(path=output / (name + ".png"), scale="css")

    page.evaluate("z.marks.initial = 0")
    settle("initial")
    if page.evaluate("z.log.some(e => e.msg.includes('covered=True size=8.00 '))"):
        touch("touchStart", .36)
        for i in range(1, 12):
            touch("touchMove", .36 * 4 ** (-i / 12))
        touch("touchEnd")
        settle("initial")
    photo("initial")
    if report["network"]:
        cdp.send("Network.enable")
        cdp.send("Network.emulateNetworkConditions", report["network"])
        mark("network_enabled")
    for name in ("expired", "far"):
        mark(name)
        touch("touchStart", .36)
        for i in range(1, 13):
            touch("touchMove", .36 * 4 ** (-i / 12))
        touch("touchEnd")
        page.wait_for_function("""name => z.log.some(e =>
            e.ms >= z.marks[name] && e.msg.includes('overview only=True'))""", arg=name, timeout=5000)
        if name == "expired":
            page.wait_for_timeout(5200)  # Deliberately exceed the 4 s in-memory retention.
        else:
            # Translate the two-finger midpoint without changing the zoom ratio.
            mark("far_pan_start")
            for _ in range(2):
                touch("touchStart", .12, .72)
                for i in range(1, 9):
                    touch("touchMove", .12, .72 - .055 * i)
                touch("touchEnd")
            mark("far_pan_end")
            photo("far-overview")
        mark(name + "_reverse")
        touch("touchStart", .09)
        for i in reversed(range(12)):
            touch("touchMove", .36 * 4 ** (-i / 12))
        touch("touchEnd")
        mark(name + "_end")
        settle(name + "_reverse")
        if report["network"]:
            page.wait_for_load_state("networkidle")
        mark(name + "_settled")
        photo(name)


def summarize(page, report):
    report.update(page.evaluate("""() => ({...z, requests: performance.getEntriesByType('resource')
        .filter(e => e.name.includes('.bundle')).map(e => ({url: e.name, ms: e.startTime,
        duration: e.duration, bytes: e.transferSize, body: e.encodedBodySize,
        decoded: e.decodedBodySize, response_end: e.responseEnd}))})"""))
    frames = report.pop("frames")
    marks = report["marks"]

    def tiles(records, field="msg", prefix="tile"):
        pattern = re.compile(prefix + r"-\d+-\d+")
        return sorted({match[0] for entry in records if (match := pattern.search(entry[field]))})

    report["initial_tiles"] = tiles([e for e in report["log"] if "] load tile-" in e["msg"]
                                     and e["ms"] < marks.get("expired", math.inf)])
    for name in ("expired", "far"):
        if name + "_settled" not in marks:
            continue
        reverse, end = marks[name + "_reverse"], marks[name + "_settled"]
        entered = next(e["ms"] for e in report["log"] if marks[name] <= e["ms"] <= reverse
                       and "overview only=True" in e["msg"])
        begin = entered if name == "far" else reverse
        events = [e for e in report["log"] if begin <= e["ms"] <= end]
        start = next(e["ms"] for e in events if e["ms"] >= reverse and "overview only=False" in e["msg"])
        covered = next(e["ms"] for e in events if e["ms"] >= start and "] covered=True" in e["msg"])
        marks[name + "_overview"] = entered
        marks[name + "_detail"] = start
        marks[name + "_covered"] = covered
        loads = [e["ms"] - start for e in events if "] load tile-" in e["msg"]]
        released = [e for e in report["log"] if marks[name] <= e["ms"] < reverse and "] unload tile-" in e["msg"]]
        seen = {r["url"] for r in report["requests"] if r["ms"] < begin}
        requests = [r for r in report["requests"] if begin <= r["ms"] <= end]
        cache_hits = [e for e in report["cache"] if begin <= e["ms"] <= end
                      and "served from the browser cache without revalidation" in e["msg"]]
        installs = [e for e in events if "] load tile-" in e["msg"]]
        new = [r for r in requests if r["url"] not in seen]
        first_new = min((r["ms"] for r in new), default=None)
        marks[name + "_first_new_request"] = first_new
        cached = [r for r in requests if r["bytes"] == 0 and r["body"] > 0]
        gaps = sorted(b - a for a, b in zip(frames, frames[1:]) if reverse <= a <= end)
        report[name] = dict(first_ms=loads[0] if loads else None, last_ms=loads[-1] if loads else None,
                            covered_ms=covered - start, loads=len(loads), retired_before_return=len(released),
                            reverse_to_covered_ms=covered - reverse,
                            first_new_to_covered_ms=covered - first_new if first_new is not None else None,
                            before_reverse_requests=tiles([r for r in requests if r["ms"] < reverse], "url"),
                            before_reverse_installs=tiles([e for e in installs if e["ms"] < reverse]),
                            requests=len(requests), new_urls=len({r["url"] for r in requests} - seen),
                            unity_cache_hits=len(cache_hits),
                            cache_hits=len(cached), unity_cache_tiles=tiles(cache_hits),
                            http_cache_tiles=tiles(cached, "url"), installed_tiles=tiles(installs),
                            released_tiles=tiles(released), new_tiles=tiles(new, "url"),
                            encoded_body=sum(r["body"] for r in requests),
                            decoded_body=sum(r["decoded"] for r in requests),
                            last_response_to_covered_ms=covered - max(r["response_end"] for r in new) if new else None,
                            transferred=sum(r["bytes"] for r in requests), frame_count=len(gaps),
                            raf_p95_ms=gaps[math.ceil(.95 * len(gaps)) - 1], raf_max_ms=max(gaps))
        if report["layered"]:
            for layer, prefix, operation in [("surface", "tile", "load"), ("detail", "detail", "decorate")]:
                fetches = [r for r in requests if "/" + prefix + "-" in r["url"]]
                logs = [e for e in events if "] " + operation + " tile-" in e["msg"]]
                timing = [e["ms"] - start for e in logs]
                report[name][layer] = dict(
                    requests=len(fetches), transferred=sum(r["bytes"] for r in fetches),
                    encoded_body=sum(r["body"] for r in fetches), decoded_body=sum(r["decoded"] for r in fetches),
                    requested=tiles(fetches, "url", prefix), installed=tiles(logs),
                    unity_cache_hits=tiles(cache_hits, prefix=prefix),
                    http_cache_hits=tiles(cached, "url", prefix),
                    first_ms=timing[0] if timing else None, last_ms=timing[-1] if timing else None)
            visible = [e for e in events if "] visible tiles=" in e["msg"]]
            required = re.findall(r"tile-\d+-\d+", visible[-1]["msg"]) if visible else (
                ["tile-4-3"] if name == "far" else ["tile-3-4", "tile-3-5", "tile-4-4", "tile-4-5"])
            decorated = {}
            for e in events:
                change = re.search(r"\] (decorate|unload) (tile-\d+-\d+)\b", e["msg"])
                if change:
                    if change[1] == "decorate":
                        decorated[change[2]] = e["ms"] - start
                    else:
                        decorated.pop(change[2], None)
            report[name].update(final_visible=required, visible_source="log" if visible else "route",
                                final_decorated=sorted(decorated),
                                final_decoration_ms=max((decorated[t] for t in required if t in decorated), default=None))
            at_rest = next((e["ms"] for e in events if e["ms"] >= start and
                            re.search(r"\] zoom size=28\.00\b", e["msg"])), None)
            if at_rest is not None and all(t in decorated for t in required) and required:
                report[name].update(
                    h28_ms=at_rest - start, coverage_after_h28_ms=covered - at_rest,
                    decoration_after_h28_ms=max(decorated[t] for t in required) + start - at_rest)
        if name == "far":
            last_move = marks["far_pan_last_move"]
            centers = {"tile-3-3": None, "tile-4-3": None}
            for event in events:
                change = re.search(r"\] (load|unload) (tile-\d+-\d+)\b", event["msg"])
                if change and change[2] in centers:
                    centers[change[2]] = event["ms"] - start if change[1] == "load" else None
            outside = [r for r in requests if not any(
                "/" + key + ".bundle" in r["url"].replace("/detail-", "/tile-") for key in centers)]
            report[name]["route_center"] = dict(
                definition="Historic Z02 pair around the route. See final_visible for the actual final footprint.",
                install_ms=centers,
                both_installed_ms=max(centers.values()) if None not in centers.values() else None,
                other_tiles=tiles(outside, "url"), other_details=tiles(outside, "url", "detail"),
                other_transferred=sum(r["bytes"] for r in outside),
                other_encoded_body=sum(r["body"] for r in outside))
            report[name].update(pan_to_reverse_ms=reverse - last_move,
                                pan_to_first_new_ms=first_new - last_move if first_new is not None else None,
                                pan_to_covered_ms=covered - last_move)
        print(name, report[name])


def verify(report, output, reference=None):
    def region(name, directory=output):
        with Image.open(directory / (name + ".png")) as image:
            return np.asarray(image.convert("RGB"), dtype=float)[160:680]

    initial = region("initial")
    delta = report["mean_abs_rgb"] = {
        name: float(np.abs(region(name) - initial).mean()) for name in ("expired", "far")
    }
    if reference:
        report["reference"] = str(reference)
        report["reference_mean_abs_rgb"] = {
            name: float(np.abs(region(name) - region(name, reference)).mean())
            for name in ("initial", "expired", "far")
        }
        assert max(report["reference_mean_abs_rgb"].values()) < 5, report["reference_mean_abs_rgb"]
    assert not report["errors"], report["errors"]
    assert not any("] retry " in e["msg"] for e in report["log"]), "Bundle retry"
    expired, far = report["expired"], report["far"]
    if report["layered"]:
        for row in (expired, far):
            assert row["final_visible"] and set(row["final_visible"]) <= set(row["final_decorated"]), row
            assert row["surface"]["transferred"] + row["detail"]["transferred"] == row["transferred"], row
        hit_details = expired["detail"]["unity_cache_hits"] + expired["detail"]["http_cache_hits"]
        assert all(t.replace("tile-", "detail-") in hit_details for t in expired["final_visible"]), expired
    assert expired["retired_before_return"] and expired["loads"], "Memory cache did not expire"
    assert expired["new_urls"] == 0 and expired["cache_hits"] == expired["requests"], expired
    assert expired["unity_cache_hits"] + expired["cache_hits"] >= expired["loads"], expired
    assert set(expired["installed_tiles"]) <= set(expired["unity_cache_tiles"] + expired["http_cache_tiles"]), expired
    assert expired["transferred"] == 0 and delta["expired"] < 5, delta
    assert far["new_urls"] and far["transferred"] > 0 and far["loads"], far
    assert set(far["new_tiles"]) & set(far["installed_tiles"]), far
    if report.get("no_idle"):
        # Both new rows must be first visits, with no prior idle transfer.
        expected = {"tile-3-3", "tile-4-3", "tile-3-2", "tile-4-2"}
        assert set(far["new_tiles"]) == expected, far
        for tile in expected:
            hits = [r for r in report["requests"] if "/" + tile + ".bundle" in r["url"]]
            assert len(hits) == 1 and hits[0]["bytes"] > 0, hits
        # On the two-swipe route a second high-resolution map used to start
        # alongside the centre in the brief gap before the inward pinch.
        marks = report["marks"]
        early = sorted((r for r in report["requests"] if "/detail-" in r["url"] and
                        marks["far_pan_start"] <= r["ms"] < marks["far_detail"] and r["bytes"] > 0),
                       key=lambda r: r["ms"])
        far["overview_detail_requests"] = [Path(urlsplit(r["url"]).path).name for r in early]
        for current, following in zip(early, early[1:]):
            assert current["response_end"] <= following["ms"], far["overview_detail_requests"]
    if report["network"]:
        assert 0 < far["encoded_body"] < far["decoded_body"], far
    assert delta["far"] > 10, f"Expected distinct remote terrain: {delta}"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--reference", type=Path, help="Compare settled map pixels with an earlier Z02 output")
    parser.add_argument("--mobile-mbps", type=float,
                        help="Use FieldPackage gzip, then throttle downlink after map startup with 50 ms latency")
    parser.add_argument("--no-idle", action="store_true",
                        help="Disable idle downloads and require four uncached terrain transfers")
    args = parser.parse_args()
    network = None
    if args.mobile_mbps is not None:
        if not math.isfinite(args.mobile_mbps) or args.mobile_mbps <= 0:
            parser.error("--mobile-mbps must be positive")
        network = dict(offline=False, latency=50, downloadThroughput=args.mobile_mbps * 125000,
                       uploadThroughput=-1)
    assert (args.build / "index.html").is_file()
    args.output.mkdir(parents=True, exist_ok=False)
    report = dict(case="Z02", build=str(args.build), passed=False, errors=[], console=[],
                  layered=(args.build / "StreamingAssets/BiomeWorld/layers.json").is_file(),
                  network=network, mobile_mbps=args.mobile_mbps, no_idle=args.no_idle)
    handler = FieldPackage if network else Preview
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(handler, directory=str(args.build))) as server, \
            sync_playwright() as p:
        if network:
            server.compressed = compressed_assets(args.build)
        Thread(target=server.serve_forever, daemon=True).start()
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        page.add_init_script(PROBE + CACHE_PROBE)
        page.on("console", lambda e: report["console"].append(e.text[:350])
                if e.type in ("warning", "error") or "Exception:" in e.text else None)
        page.on("pageerror", lambda e: report["errors"].append(str(e)))
        page.on("requestfailed", lambda r: report["errors"].append(f"{r.url} {r.failure}"))
        page.on("response", lambda r: report["errors"].append(f"{r.url} {r.status}") if r.status >= 400 else None)
        try:
            query = "streaming=1&idle=0" if args.no_idle else "streaming=1"
            page.goto(f"http://127.0.0.1:{server.server_port}/?{query}", wait_until="domcontentloaded")
            scenario(page, report, args.output)
            summarize(page, report)
            verify(report, args.output, args.reference)
            report["passed"] = True
        except Exception as exc:
            report["failure"] = str(exc)
            if not page.is_closed():
                if "log" not in report:
                    summarize(page, report)
                page.screenshot(path=args.output / "failure.png", scale="css")
            raise
        finally:
            (args.output / "zoom-cold.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            browser.close()
            server.shutdown()


if __name__ == "__main__":
    main()
