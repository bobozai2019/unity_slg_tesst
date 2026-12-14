"""Z03. Run 30 back-to-back two-contact zoom cycles through the phone preview.

The reported frames are browser animation callbacks, and coverage indicates
Unity's readiness log. Unity GetMetricsInfo reports WASM heap bytes. CDP
Runtime.getHeapUsage reports JS heap bytes separately. Neither measures GPU
memory, phone latency or process RSS. No forced GC during the measurement.
"""
import argparse
import json
import math
import re
from functools import partial
from http.server import ThreadingHTTPServer
from pathlib import Path
from threading import Thread

from playwright.sync_api import expect, sync_playwright

from check_world_zoom import PROBE
from serve_mobile_stress import FieldPackage, compressed_assets


# Observe the loader promise without rewriting the built files or page markup.
METRICS = """
document.addEventListener('load', event => {
    const src = event.target.src;
    if (!src || !new URL(src, document.baseURI).pathname.endsWith('.loader.js')) return;
    const create = window.createUnityInstance;
    window.createUnityInstance = function (...args) {
        const loading = create.apply(this, args);
        loading.then(player => { z.metrics = () => player.GetMetricsInfo(); });
        return loading;
    };
}, true);
"""


def frames(gaps):
    return dict(raf_count=len(gaps), raf_max_ms=max(gaps),
                raf_p95_ms=sorted(gaps)[math.ceil(len(gaps) * .95) - 1],
                over_33ms=sum(gap > 33 for gap in gaps))


def exercise(page, output, report):
    canvas = page.locator("#unity-canvas")
    label = page.locator("output")
    expect(canvas).to_be_visible(timeout=30000)
    expect(label).to_be_visible(timeout=30000)
    page.wait_for_function("""() => z.metrics && z.log.some(e => e.msg.includes('] covered=True'))
        && performance.now() - z.log.at(-1).ms > 1600""", timeout=150000)
    box = report["canvas"] = canvas.bounding_box()
    cdp = page.context.new_cdp_session(page)

    def memory():
        metrics = page.evaluate("""() => {
            const {totalWASMHeapSize, usedWASMHeapSize} = z.metrics();
            return {totalWASMHeapSize, usedWASMHeapSize};
        }""")
        metrics["jsUsed"] = cdp.send("Runtime.getHeapUsage")["usedSize"]
        return metrics

    def touch(kind, radius=None):
        points = [] if radius is None else [
            dict(x=box["x"] + box["width"] * (.5 + sign * radius),
                 y=box["y"] + box["height"] * .5, id=i)
            for i, sign in [(1, -1), (2, 1)]]
        cdp.send("Input.dispatchTouchEvent", dict(type=kind, touchPoints=points))
        page.evaluate("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))")

    report["initial"] = memory()
    page.evaluate("""() => {
        z.longTasks = [];
        if (window.PerformanceObserver && PerformanceObserver.supportedEntryTypes.includes('longtask')) {
            z.taskObserver = new PerformanceObserver(list => {
                for (const entry of list.getEntries())
                    z.longTasks.push({start:entry.startTime, duration:entry.duration});
            });
            z.taskObserver.observe({type:'longtask'});
        }
    }""")
    page.on("request", lambda r: report["requests"].append(r.url) if ".bundle" in r.url else None)
    start = page.evaluate("() => [z.log.length, z.frames.length]")
    radii = [.36 * 4 ** (-i / 4) for i in range(5)]
    for i in range(30):
        mark = page.evaluate("() => [z.log.length, z.frames.length]")
        touch("touchStart", radii[0])
        for radius in radii[1:]:
            touch("touchMove", radius)
        expect(label).to_contain_text("全图", timeout=3000)
        for radius in reversed(radii[:-1]):
            touch("touchMove", radius)
        touch("touchEnd")
        expect(label).to_contain_text("覆盖", timeout=3000)
        events, times = page.evaluate("([l,f]) => [z.log.slice(l), z.frames.slice(f-1)]", mark)
        transitions = [e for e in events if "overview only=" in e["msg"]]
        covered = [e for e in events if "] covered=" in e["msg"]]
        sizes = [float(m[1]) for e in events if (m := re.search(r"zoom size=([\d.]+)", e["msg"]))]
        row = dict(cycle=i + 1, label=label.inner_text(), memory=memory(),
                   requests=len(report["requests"]), zoom=sizes,
                   **frames([b-a for a, b in zip(times, times[1:])]))
        report["cycles"].append(row)
        assert [e["msg"].split("only=")[1] for e in transitions] == ["True", "False"], row
        assert max(sizes) >= 104 and abs(sizes[-1] - 28) < 1, row
        assert len(covered) == 1 and "covered=True" in covered[0]["msg"], row
        row["covered_ms"] = covered[0]["ms"] - transitions[1]["ms"]
        row["covered_frames"] = covered[0]["frame"] - transitions[1]["frame"]
        assert row["covered_frames"] == 0 and 0 <= row["covered_ms"] < 150, row
        assert "等待 0 帧" in row["label"] and "新装 0 块" in row["label"], row
    events, times = page.evaluate("([l,f]) => [z.log.slice(l), z.frames.slice(f-1)]", start)
    report["summary"] = frames([b-a for a, b in zip(times, times[1:])])
    # A long interval can occur between gestures or away from the overview
    # exit. Retain only its neighbouring events, not a full animation trace.
    tasks = page.evaluate("""() => {
        z.taskObserver?.disconnect();
        return z.taskObserver ? z.longTasks : null;
    }""")
    report["long_tasks"] = tasks
    report["slow_frames"] = [
        dict(start_ms=a, end_ms=b, gap_ms=b-a,
             events=[e for e in events if a-17 <= e["ms"] <= b+17],
             long_tasks=[t for t in (tasks or []) if t["start"] < b and t["start"] + t["duration"] > a])
        for a, b in zip(times, times[1:]) if b-a > 33]
    report["summary"]["max_covered_ms"] = max(row["covered_ms"] for row in report["cycles"])
    for key in report["initial"]:
        samples = [report["initial"][key]] + [row["memory"][key] for row in report["cycles"]]
        report["summary"][key] = dict(first=samples[0], last=samples[-1], peak=max(samples),
                                      delta=samples[-1] - samples[0])
    report["tile_events"] = [e for e in events if re.search(r"] (load |unload |retry )", e["msg"])]
    page.screenshot(path=output / "return.png", scale="css")
    assert not report["tile_events"] and not report["requests"], report["tile_events"]
    assert not report["errors"], report["errors"]
    print(report["summary"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    assert (args.build / "index.html").is_file()
    args.output.mkdir(parents=True, exist_ok=False)
    report = dict(case="Z03", build=str(args.build), passed=False, cycles=[], requests=[], errors=[])
    handler = partial(FieldPackage, directory=str(args.build))
    with ThreadingHTTPServer(("127.0.0.1", 0), handler) as server, sync_playwright() as p:
        server.compressed = compressed_assets(args.build)
        Thread(target=server.serve_forever, daemon=True).start()
        browser = p.chromium.launch(channel="chrome", headless=True,
                                    args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"])
        context = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True,
                                      is_mobile=True, device_scale_factor=2,
                                      user_agent=p.devices["Pixel 5"]["user_agent"])
        page = context.new_page()
        page.add_init_script(PROBE + METRICS)
        page.on("pageerror", lambda e: report["errors"].append(str(e)))
        page.on("requestfailed", lambda r: report["errors"].append(f"{r.url} {r.failure}"))
        page.on("response", lambda r: report["errors"].append(f"{r.url} {r.status}") if r.status >= 400 else None)
        try:
            page.goto(f"http://127.0.0.1:{server.server_port}/?streaming=1", wait_until="domcontentloaded")
            exercise(page, args.output, report)
            report["passed"] = True
        except Exception as exc:
            report["failure"] = str(exc)
            if not page.is_closed():
                report["last_log"] = page.evaluate("z.log.slice(-25)")
                page.screenshot(path=args.output / "failure.png", scale="css")
            raise
        finally:
            (args.output / "repeat.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
            browser.close()
            server.shutdown()


if __name__ == "__main__":
    main()
