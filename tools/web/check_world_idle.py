"""Automatic WebGL idle prefetch and subsequent HTTP reuse, on a fresh Chrome origin.

The probe only observes fetch calls. It does not seed the cache or modify requests.
The first two responses must complete serially while the initial map stays still.
With --interrupt, a real CDP touch cancels the first request before entering its tile.
With --immediate-drag, the first pinch of the route itself interrupts prefetch,
without an intervening rest or a second prefetch. It checks final visible tiles.
Add --after-first-chunk to wait for positive CDP payload bytes before touching.
--follow-visible checks decoration on all final visible tiles instead of requiring
decoration after the target leaves the screen. Reuse then requires both idle tiles
to be installed with no repeated network transfers.
The Z02 pinch/pan follows the first prefetched neighbour rather than a fixed biome.
Unity log times are relative to leaving the overview, except decoration_after_h28_ms
which is relative to the final H28 sample. Negative values mean early completion.
When the endpoint shows one tile, that tile necessarily contains the screen centre.
"""
import argparse
import hashlib
import json
import math
import re
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from time import monotonic
from urllib.parse import urlsplit

from playwright.sync_api import sync_playwright

from check_world_zoom import PROBE
from serve_mobile_stress import FieldPackage, compressed_assets


OBSERVE = """
Object.defineProperty(window, 'caches', {value: undefined});
z.fetches = [];
z.inputs = [];
for (const type of ['pointerdown', 'touchstart', 'touchend']) {
    window.addEventListener(type, e => {
        z.inputs.push({type, ms:performance.now(), contacts:e.touches?.length, trusted:e.isTrusted});
    }, {capture:true, passive:true});
}
const browserFetch = window.fetch;
window.fetch = function(input, init) {
    const url = new URL(input.url || input, document.baseURI);
    if (url.pathname.endsWith('.bundle')) {
        const call = {url: url.href, ms: performance.now(), priority: init?.priority,
                      mode: init?.mode, focus: document.hasFocus(), hidden: document.hidden};
        z.fetches.push(call);
        if (call.priority === 'low' && init.signal)
            init.signal.addEventListener('abort', () => {
                call.abort = performance.now();
                call.reason = init.signal.reason?.name;
            }, {once:true});
    }
    return browserFetch.apply(this, arguments);
};
window.bundleTimings = () => performance.getEntriesByType('resource')
    .filter(r => r.name.includes('.bundle')).map(r => ({
        url:r.name, start:r.startTime, end:r.responseEnd, transfer:r.transferSize,
        encoded:r.encodedBodySize, decoded:r.decodedBodySize
    }));
"""


class ObservedPackage(FieldPackage):
    def log_request(self, code="-", size="-"):
        if self.command == "GET" and ".bundle" in self.path:
            self.server.gets.append(dict(path=self.path, status=int(code)))


def measure_endpoint(page, report, target):
    page.wait_for_function("""target => {
        const exit = z.log.find(e => e.msg.includes('overview only=False'));
        const zoom = z.log.findLast(e => e.msg.includes('] zoom size='));
        const view = z.log.findLast(e => e.msg.includes('] visible tiles='));
        const state = z.log.findLast(e => e.msg.includes('] covered='));
        if (!exit || !view || view.ms < exit.ms || !zoom || zoom.ms < exit.ms ||
            !zoom.msg.includes('size=28.00 ') || !state.msg.includes('covered=True')) return false;
        if (target && !z.log.some(e => e.ms > z.marks.gesture && e.msg.includes('] load '+target+' ')))
            return false;
        const tiles = view.msg.match(/tile-\\d+-\\d+/g);
        return tiles?.length && tiles.every(tile => {
            const last = z.log.findLast(e => e.msg.includes('] decorate '+tile+' ') ||
                e.msg.includes('] unload '+tile+' '));
            return last && last.msg.includes('] decorate ');
        });
    }""", arg=target if report["follow_visible"] else None, timeout=20000)
    events = page.evaluate("z.log.filter(e => e.ms >= z.marks.gesture)")
    exit_ms = next(e["ms"] for e in events if "overview only=False" in e["msg"])
    after = [e for e in events if e["ms"] >= exit_ms]
    covered = next(e["ms"] for e in after if "] covered=True" in e["msg"])
    h28 = next(e["ms"] for e in after if "] zoom size=28.00 " in e["msg"])
    view = next(e for e in reversed(after) if "] visible tiles=" in e["msg"])
    visible = re.findall(r"tile-\d+-\d+", view["msg"])
    installed, decorated = {}, {}
    first_load = None
    for e in events:
        change = re.search(r"\] (load|decorate|unload) (tile-\d+-\d+)\b", e["msg"])
        if not change:
            continue
        action, tile = change.groups()
        if action == "load":
            if first_load is None and tile not in report["initial_visible"]:
                first_load = (tile, e["ms"] - exit_ms)
            installed[tile] = e["ms"] - exit_ms
            decorated.pop(tile, None)
        elif action == "decorate":
            decorated[tile] = e["ms"] - h28
        else:
            installed.pop(tile, None)
            decorated.pop(tile, None)
    center = visible[0] if len(visible) == 1 else None
    seen = False
    left = None
    for e in after:
        if "] visible tiles=" not in e["msg"]:
            continue
        if target in re.findall(r"tile-\d+-\d+", e["msg"]):
            seen = True
            left = None
        elif seen and left is None:
            left = e["ms"] - exit_ms
    target_loads = [e["ms"] - exit_ms for e in events if "] load " + target + " " in e["msg"]]
    report["timing"] = dict(exit_ms=exit_ms, covered_ms=covered - exit_ms, h28_ms=h28 - exit_ms,
                            coverage_after_h28_ms=covered - h28, final_visible=visible,
                            center_tile=center, center_install_ms=installed.get(center),
                            first_surface_tile=first_load[0] if first_load else None,
                            first_surface_ms=first_load[1] if first_load else None,
                            target_tile=target, target_install_ms=target_loads[0] if target_loads else None,
                            target_seen=seen, target_left_ms=left, target_visible_at_h28=target in visible,
                            install_ms=installed, decorated_after_h28_ms=decorated,
                            decoration_after_h28_ms=max(decorated[t] for t in visible))
    print("Timing", report["timing"])
    if report["follow_visible"]:
        assert first_load and seen and target_loads, report["timing"]
        assert visible and all(t in installed and t in decorated for t in visible), report["timing"]
        assert all(installed[t] <= decorated[t] + h28 - exit_ms for t in visible), report["timing"]


def prepare_travel(page, report):
    box = page.locator("#unity-canvas").bounding_box()
    initial = page.evaluate("z.log.findLast(e => e.msg.includes('] visible tiles=')).msg")
    report["initial_visible"] = re.findall(r"tile-\d+-\d+", initial)
    return box


def travel(page, cdp, report, tile, prepared_box=None):
    if prepared_box is None:
        box = prepare_travel(page, report)
        page.evaluate("z.marks.gesture = performance.now()")
    else:
        box = prepared_box

    def touch(kind, radius=None, x=.5, y=.5):
        points = [] if radius is None else [
            dict(x=box["x"] + box["width"] * (x + sign * radius),
                 y=box["y"] + box["height"] * y, id=i)
            for i, sign in [(1, -1), (2, 1)]]
        cdp.send("Input.dispatchTouchEvent", {"type": kind, "touchPoints": points})
        page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")

    radii = [.36 * 4 ** (-i / 12) for i in range(13)]
    touch("touchStart", radii[0])
    for radius in radii[1:]:
        touch("touchMove", radius)
    touch("touchEnd")
    page.wait_for_function("z.log.some(e => e.msg.includes('overview only=True'))", timeout=5000)

    # Z02 starts at the junction of columns 3/4 and rows 4/5. A horizontal
    # screen spans less world distance than a vertical screen in portrait.
    _, x, z = tile.split("-")
    dx = {"2": .60, "5": -.60}.get(x, 0)
    dy = {"3": -.44, "6": .44}.get(z, 0)
    assert bool(dx) != bool(dy), f"Unexpected neighbour {tile}"
    report["pan"] = dict(dx=dx, dy=dy, count=3 if dx else 2)
    for _ in range(report["pan"]["count"]):
        for i in range(9):
            t = i / 8 - .5
            touch("touchMove" if i else "touchStart", .12, .5 + dx * t, .5 + dy * t)
        touch("touchEnd")
    touch("touchStart", radii[-1])
    for radius in reversed(radii[:-1]):
        touch("touchMove", radius)
    touch("touchEnd")
    # Capture the actual endpoint even if the interrupted tile becomes offscreen
    # and the separate, stricter decoration check below subsequently times out.
    measure_endpoint(page, report, tile)
    if report["follow_visible"]:
        # This separate mode has already checked target installation and visibility,
        # current coverage, and every visible tile's installation and decoration.
        return
    page.wait_for_function("""tile => {
        const exit = z.log.find(e => e.msg.includes('overview only=False'));
        return exit && z.log.some(e => e.ms > z.marks.gesture && e.msg.includes('] load '+tile+' ')) &&
            z.log.some(e => e.ms >= exit.ms && e.msg.includes('] visible tiles=') && e.msg.includes(tile)) &&
            z.log.some(e => e.ms >= exit.ms && e.msg.includes('] covered=True')) &&
            z.log.some(e => e.ms > z.marks.gesture && e.msg.includes('] decorate '+tile+' '));
    }""", arg=tile, timeout=20000)


def interrupt_first(page, cdp, build, report):
    box = page.locator("#unity-canvas").bounding_box()
    points = [dict(x=box["x"] + box["width"] * x, y=box["y"] + box["height"] * .5, id=i)
              for i, x in enumerate((.32, .68), 1)]
    page.wait_for_function("z.fetches.some(f => f.priority === 'low')", timeout=25000)
    cdp.send("Input.dispatchTouchEvent", dict(type="touchStart", touchPoints=points))
    page.wait_for_function("z.fetches.some(f => f.abort)", timeout=1200)
    cdp.send("Input.dispatchTouchEvent", dict(type="touchEnd", touchPoints=[]))
    page.wait_for_function("""() => {
        const idle = z.fetches.filter(f => f.priority === 'low');
        return idle.length >= 2 && bundleTimings().some(t => t.url === idle[1].url && t.decoded);
    }""", timeout=9000)
    state = page.evaluate("""() => ({calls:z.fetches, inputs:z.inputs, log:z.log, times:bundleTimings(),
        cacheAPI:typeof caches})""")
    report["interrupt_state"] = state
    idle = [f for f in state["calls"] if f.get("priority") == "low"]
    assert state["cacheAPI"] == "undefined" and len(idle) == 2, idle
    first, second = idle
    touch = next(e for e in state["inputs"] if e["type"] == "touchstart" and e["contacts"] == 2)
    down = state["inputs"][0]
    assert touch["trusted"] and down["trusted"] and first["ms"] <= down["ms"]
    # Chrome dispatches pointerdown before touchstart for this same two-contact input.
    report["abort_after_input_ms"] = first["abort"] - down["ms"]
    report["cooldown_ms"] = second["ms"] - first["abort"]
    assert 0 <= report["abort_after_input_ms"] < 100 and first["reason"] == "AbortError", first
    assert report["cooldown_ms"] >= 2000 and first["url"] != second["url"], idle
    assert not any(t["url"] == first["url"] and t["decoded"] for t in state["times"]), state["times"]
    assert not report["errors"], report["errors"]
    # Permit only a browser cancellation for the interrupted URL, before the foreground run.
    failures = report["request_failures"]
    assert len(failures) <= 1 and all(f["url"] == first["url"] and f["error"] == "net::ERR_ABORTED"
                                      for f in failures), failures
    before = len(failures)
    url = urlsplit(first["url"])
    file = build / url.path.lstrip("/")
    assert re.fullmatch(r"tile-\d+-\d+\.bundle", file.name)
    assert url.query == "v=" + hashlib.sha256(file.read_bytes()).hexdigest()
    assert not any(file.stem in e["msg"] for e in state["log"])
    travel(page, cdp, report, file.stem)
    events, calls, times, gesture = page.evaluate("[z.log, z.fetches, bundleTimings(), z.marks.gesture]")
    loads = [e for e in events if "] load " + file.stem + " " in e["msg"]]
    foreground = [c for c in calls if c["ms"] >= gesture and c["url"] == first["url"]]
    successful = [t for t in times if t["url"] == first["url"] and t["start"] >= gesture
                  and t["decoded"] == file.stat().st_size]
    report["recovery"] = dict(tile=file.stem, calls=foreground, responses=successful, loads=loads)
    assert foreground and all(c.get("priority") != "low" for c in foreground), foreground
    assert loads and successful and successful[0]["end"] <= loads[0]["ms"], report["recovery"]
    report["recovery"]["request_to_install_ms"] = loads[0]["ms"] - foreground[0]["ms"]
    assert not report["errors"] and len(failures) == before, (report["errors"], failures)
    assert not any("] retry " in e["msg"] for e in events), events
    print("Interrupted", file.stem, "abort after input", report["abort_after_input_ms"],
          "ms, cooldown", report["cooldown_ms"], "ms, foreground load OK")


def wait_for_payload(page, requests, url, report):
    # Pump Playwright events until CDP observes payload on this exact idle
    # request. Never pause a response or count the subsequent foreground GET.
    deadline = monotonic() + 10
    while monotonic() < deadline:
        for rid, item in requests.items():
            if item["url"] != url:
                continue
            if item["observed_encoded_chunks"] > 0:
                report["idle_request_id"] = rid
                report["encoded_bytes_before_touch"] = item["observed_encoded_chunks"]
                return
            if "canceled" in item:
                raise AssertionError(f"Idle fetch finished without observed payload: {item}")
        page.wait_for_timeout(5)
    raise AssertionError(f"No CDP payload observed for idle request {url}")


def immediate_drag(page, cdp, build, report):
    # Resource Timing can show zero bytes for an aborted request even if the
    # browser already received chunks. Keep CDP counters separate from totals.
    requests = report["cdp_requests"] = {}

    def started(e):
        url = e["request"]["url"]
        if ".bundle" in url:
            requests[e["requestId"]] = dict(url=url, observed_encoded_chunks=0)

    def received(e):
        if e["requestId"] in requests:
            item = requests[e["requestId"]]
            item["observed_encoded_chunks"] += e["encodedDataLength"]
            if e["encodedDataLength"] > 0:
                item.setdefault("first_encoded_chunk", e["encodedDataLength"])

    def finished(e):
        if e["requestId"] in requests:
            requests[e["requestId"]].update(encoded=e.get("encodedDataLength"),
                                             error=e.get("errorText"), canceled=e.get("canceled", False))

    cdp.on("Network.requestWillBeSent", started)
    cdp.on("Network.dataReceived", received)
    cdp.on("Network.loadingFailed", finished)
    cdp.on("Network.loadingFinished", finished)
    # Prepare before the request so that layout and log reads cannot consume
    # the interruption window. Observe the real fetch without pausing it.
    box = prepare_travel(page, report)
    url = page.wait_for_function("""() => {
        const first = z.fetches.find(f => f.priority === 'low');
        if (!first) return false;
        z.marks.gesture = performance.now();
        return first.url;
    }""", polling=10, timeout=25000).json_value()
    parsed = urlsplit(url)
    file = build / parsed.path.lstrip("/")
    assert re.fullmatch(r"tile-\d+-\d+\.bundle", file.name)
    if report["after_first_chunk"]:
        wait_for_payload(page, requests, url, report)
        page.evaluate("z.marks.gesture = performance.now()")
    travel(page, cdp, report, file.stem, prepared_box=box)
    # Record outstanding foreground transfers, without delaying the gestures.
    page.wait_for_load_state("networkidle", timeout=15000)
    state = page.evaluate("""() => ({calls:z.fetches, inputs:z.inputs, log:z.log, times:bundleTimings(),
        gesture:z.marks.gesture, cacheAPI:typeof caches})""")
    assert state["cacheAPI"] == "undefined"
    assert parsed.query == "v=" + hashlib.sha256(file.read_bytes()).hexdigest()
    first = next(f for f in state["calls"] if f.get("priority") == "low")
    down = state["inputs"][0]
    touch = next(e for e in state["inputs"] if e["type"] == "touchstart" and e["contacts"] == 2)
    assert touch["trusted"] and down["trusted"] and first["ms"] <= state["gesture"] <= down["ms"]
    report["fetch_to_input_ms"] = down["ms"] - first["ms"]
    if "abort" not in first:
        completed = next((r for r in state["times"] if r["url"] == url and
                          r["start"] < state["gesture"] and r["decoded"]), None)
        if completed:
            gap = down["ms"] - completed["end"]
            report["input_minus_prefetch_end_ms"] = gap
            raise AssertionError(f"Idle prefetch completed without cancellation: fetch={first['ms']:.1f} ms, "
                                 f"end={completed['end']:.1f} ms, input={down['ms']:.1f} ms, "
                                 f"input minus end={gap:+.1f} ms")
        raise AssertionError(f"No abort signal for {file.stem}: fetch={first['ms']:.1f} ms, "
                             f"input={down['ms']:.1f} ms")
    report["abort_after_input_ms"] = first["abort"] - down["ms"]
    assert 0 <= report["abort_after_input_ms"] < 100 and first["reason"] == "AbortError", first
    if report["after_first_chunk"]:
        idle = requests[report["idle_request_id"]]
        assert 0 < report["encoded_bytes_before_touch"] <= idle["observed_encoded_chunks"], idle
        assert idle.get("canceled") and idle.get("error") == "net::ERR_ABORTED", idle
    assert file.stem not in report["initial_visible"]
    calls = [c for c in state["calls"] if c["ms"] >= state["gesture"] and c.get("priority") != "low"]
    foreground = [c for c in calls if c["url"] == url]
    assert foreground and first["abort"] <= foreground[0]["ms"], first
    assert not any(f.get("priority") == "low" and first["ms"] < f["ms"] <= foreground[0]["ms"]
                   for f in state["calls"]), "A second prefetch preceded foreground recovery"
    loads = [e for e in state["log"] if "] load " + file.stem + " " in e["msg"]]
    timings = [r for r in state["times"] if r["url"] == url]
    responses = [r for r in timings if r["start"] >= state["gesture"] and r["decoded"] == file.stat().st_size]
    hits = [h for h in report["server_gets"] if h["path"].split("?")[0] == parsed.path]
    paid = [r for r in state["times"] if r["start"] >= state["gesture"] and r["transfer"] > 0
            and any(c["url"] == r["url"] for c in calls)]
    duplicate = sorted({r["url"] for r in paid if sum(t["url"] == r["url"] for t in paid) > 1})
    report["recovery"] = dict(tile=file.stem, calls=foreground, timings=timings, loads=loads, gets=hits,
                              foreground_bytes=sum(r["transfer"] for r in paid),
                              surface_bytes=sum(r["transfer"] for r in paid if "/tile-" in r["url"]),
                              duplicate_foreground_transfers=duplicate)
    assert not duplicate and not any(t["decoded"] for t in timings if t["start"] < state["gesture"])
    assert loads and responses and responses[0]["end"] <= loads[0]["ms"], report["recovery"]
    assert len([r for r in responses if r["transfer"]]) == 1 and 1 <= len(hits) <= 2, hits
    failures = report["request_failures"]
    assert len(failures) <= 1 and all(f["url"] == url and f["error"] == "net::ERR_ABORTED"
                                      for f in failures), failures
    assert not report["errors"] and not any("] retry " in e["msg"] for e in state["log"])
    print("Immediate drag", file.stem, "abort", report["abort_after_input_ms"],
          "ms, completed foreground bytes", report["recovery"]["foreground_bytes"])


def exercise(page, build, report):
    cdp = page.context.new_cdp_session(page)
    cdp.send("Network.enable")
    page.wait_for_function("""() => z.log.some(e => e.msg.includes('] covered=True')) &&
        z.log.filter(e => e.msg.includes('] decorate tile-')).length >= 4""", timeout=150000)
    # Keep each transfer longer than the .4 s scheduler interval to expose overlap.
    cdp.send("Network.emulateNetworkConditions", report["network"])
    if report["mode"] == "immediate-drag":
        return immediate_drag(page, cdp, build, report)
    if report["interrupt"]:
        return interrupt_first(page, cdp, build, report)
    page.wait_for_function("""() => z.fetches.filter(f => f.priority === 'low' &&
        bundleTimings().some(r => r.url === f.url)).length >= 2""", timeout=25000)
    page.wait_for_timeout(1000)  # Observe two more scheduler opportunities at this stop.
    state = page.evaluate("""() => ({calls:z.fetches, log:z.log, times:bundleTimings(),
        cacheAPI:typeof caches, connection:navigator.connection?.effectiveType})""")
    report["stationary"] = state
    low = [f for f in state["calls"] if f.get("priority") == "low"]
    assert state["cacheAPI"] == "undefined"
    assert len(low) == 2 and len({f["url"] for f in low}) == 2, low
    assert state["calls"][-2:] == low, "Unexpected concurrent or subsequent foreground fetch"
    assert all(f["focus"] and not f["hidden"] for f in low)
    visible = next(e for e in reversed(state["log"]) if "] visible tiles=" in e["msg"])
    for key in re.findall(r"tile-\d+-\d+", visible["msg"]):
        assert any("] decorate " + key + " " in e["msg"] for e in state["log"]), key
    ready = max(e["ms"] for e in state["log"] if "] decorate " in e["msg"] or "] covered=True" in e["msg"])
    report["after_ready_ms"] = low[0]["ms"] - ready
    # TickIdle uses the start-of-frame clock; allow one long startup frame of slack.
    assert report["after_ready_ms"] >= 1700, "Idle request started before the 2 s cooldown"
    tiles = []
    times = []
    for call in low:
        url = urlsplit(call["url"])
        assert re.fullmatch(r"/StreamingAssets/BiomeWorld/tile-\d+-\d+\.bundle", url.path), url
        file = build / url.path.lstrip("/")
        assert url.query == "v=" + hashlib.sha256(file.read_bytes()).hexdigest()
        assert not any(file.stem in e["msg"] for e in state["log"]), "Idle tile already in scene"
        matches = [r for r in state["times"] if r["url"] == call["url"]]
        assert len(matches) == 1 and matches[0]["transfer"] > 0 and matches[0]["decoded"] == file.stat().st_size
        times.append(matches[0])
        tiles.append(file.stem)
    assert times[0]["end"] <= times[1]["start"], times
    report["idle_tiles"] = tiles
    travel(page, cdp, report, tiles[0])
    report["reuse"] = {}
    resources = page.evaluate("bundleTimings()")
    events = page.evaluate("z.log")
    for tile, call in zip(tiles, low):
        url = urlsplit(call["url"])
        hits = [h for h in report["server_gets"] if h["path"].split("?")[0] == url.path]
        timing = [r for r in resources if r["url"] == call["url"]]
        loads = [e for e in events if "] load " + tile + " " in e["msg"]]
        report["reuse"][tile] = dict(gets=hits, timings=timing, loads=loads)
        assert len(hits) == 1 and hits[0]["status"] == 200, hits
        if report["follow_visible"] or tile == tiles[0] or loads:
            assert loads and len(timing) >= 2 and timing[1]["end"] <= loads[0]["ms"], timing
            assert all(r["transfer"] == 0 and r["decoded"] == timing[0]["decoded"] for r in timing[1:])
    assert not report["errors"] and not report["request_failures"], (report["errors"], report["request_failures"])
    assert not any("] retry " in e["msg"] for e in events), events
    print("Idle", tiles, "reused", [tile for tile, row in report["reuse"].items() if row["loads"]])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    scenario = parser.add_mutually_exclusive_group()
    scenario.add_argument("--interrupt", action="store_true", help="Interrupt the first idle transfer with touch input")
    scenario.add_argument("--immediate-drag", action="store_true",
                          help="Start the pan/zoom route immediately at the first idle fetch, checking visible tiles")
    parser.add_argument("--follow-visible", action="store_true",
                        help="Require all H28 decorations instead of offscreen decoration, in either mode")
    parser.add_argument("--after-first-chunk", action="store_true",
                        help="With --immediate-drag, wait for CDP to observe nonzero idle response bytes")
    parser.add_argument("--mobile-mbps", type=float, default=20,
                        help="Downlink Mbps after startup, with 50 ms latency (default 20)")
    args = parser.parse_args()
    if args.after_first_chunk and not args.immediate_drag:
        parser.error("--after-first-chunk requires --immediate-drag")
    if not math.isfinite(args.mobile_mbps) or args.mobile_mbps <= 0:
        parser.error("--mobile-mbps must be positive")
    assert (args.build / "index.html").is_file()
    args.output.mkdir(parents=True, exist_ok=False)
    mode = "interrupt-strict" if args.interrupt else "reuse"
    if args.follow_visible:
        mode = "interrupt-visible" if args.interrupt else "reuse-visible"
    if args.immediate_drag:
        mode = "immediate-drag"
    report = dict(build=str(args.build), passed=False, server_gets=[], errors=[], request_failures=[],
                  after_first_chunk=args.after_first_chunk,
                  interrupt=args.interrupt or args.immediate_drag, follow_visible=args.follow_visible or args.immediate_drag,
                  mobile_mbps=args.mobile_mbps,
                  mode=mode,
                  network=dict(offline=False, latency=50, downloadThroughput=args.mobile_mbps * 125000,
                               uploadThroughput=-1))
    handler = partial(ObservedPackage, directory=str(args.build))
    with ThreadingHTTPServer(("127.0.0.1", 0), handler) as server, sync_playwright() as p:
        server.compressed = compressed_assets(args.build)
        server.gets = report["server_gets"]
        Thread(target=server.serve_forever, daemon=True).start()
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        page = browser.new_page(viewport={"width": 390, "height": 844}, has_touch=True, is_mobile=True,
                                device_scale_factor=2, user_agent=p.devices["Pixel 5"]["user_agent"])
        page.add_init_script(PROBE + OBSERVE)
        page.on("pageerror", lambda e: report["errors"].append(str(e)))
        page.on("requestfailed", lambda r: report["request_failures"].append(dict(url=r.url, error=r.failure)))
        page.on("response", lambda r: report["errors"].append(f"{r.url} {r.status}") if r.status >= 400 else None)
        try:
            page.goto(f"http://127.0.0.1:{server.server_port}/?streaming=1", wait_until="domcontentloaded")
            exercise(page, args.build, report)
            # Two south swipes end in row 3. The exit view can include row 2,
            # but row 1 is outside the whole route, even if it never installs.
            pan = report["pan"]
            if not pan["dx"] and pan["dy"] < 0 and pan["count"] == 2:
                extra = [g["path"] for g in report["server_gets"]
                         if re.search(r"/tile-\d+-[01]\.bundle", g["path"])]
                report["beyond_route"] = extra
                assert not extra, f"Unneeded surface downloads: {extra}"
            report["passed"] = True
        except Exception as exc:
            report["failure"] = str(exc)
            raise
        finally:
            if not page.is_closed():
                report.update(page.evaluate("""() => ({log:z.log, calls:z.fetches, inputs:z.inputs, times:bundleTimings(),
                    marks:z.marks, connection:navigator.connection?.effectiveType, focus:document.hasFocus()})"""))
            (args.output / "idle.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
            browser.close()
            server.shutdown()


if __name__ == "__main__":
    main()
