"""LB02. Measure a JSON array of LocalBattleConfig objects on an isolated localhost server.

Example: python measure_capacity.py --build BUILD_DIR --cases cases.json --output RESULTS
Omitting --cases runs one 720-soldier held-strength trial. Use --cases - for stdin.
Headless samples verify counters only. Foreground runs require Windows and Chrome.
"""
import argparse
import ctypes
import json
import os
import statistics
import sys
import time
from datetime import datetime
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Event, Thread
from urllib.parse import quote, urlencode

from playwright.sync_api import sync_playwright

DEFAULTS = dict(load=3, redSquads=10, blueSquads=10, holdStrength=True, size=80,
                warmup=15, duration=60, lod=False, route=0)
MODES = ("Map", "Render", "Sim", "Full")
ROUTES = ("Contact", "March", "Pan")


class Handler(SimpleHTTPRequestHandler):
    def log_message(self, *_):
        pass


# Keep a compact record of the GL commands actually submitted. Do not force a GPU
# readback or take screenshots inside the timing interval.
HOOK = """(() => {
    const proto = WebGL2RenderingContext.prototype;
    const samples = [], losses = [];
    let calls = 0, triangles = 0, quads = 0;
    for (const name of ['drawArrays','drawElements','drawArraysInstanced','drawElementsInstanced']) {
        const original = proto[name];
        const indexed = name.includes('Elements'), instanced = name.endsWith('Instanced');
        proto[name] = function() {
            calls++;
            const n = arguments[indexed ? 1 : 2];
            const instances = instanced ? arguments[indexed ? 4 : 3] : 1;
            if (arguments[0] === this.TRIANGLES) {
                triangles += Math.floor(n/3) * instances;
                if (n === 6 && instanced) quads += instances;
            } else if (arguments[0] === this.TRIANGLE_STRIP || arguments[0] === this.TRIANGLE_FAN) {
                triangles += Math.max(0, n-2) * instances;
            }
            return original.apply(this, arguments);
        };
    }
    function focus() {
        if (document.visibilityState !== 'visible' || !document.hasFocus()) losses.push(performance.now());
    }
    document.addEventListener('visibilitychange', focus);
    window.addEventListener('blur', () => losses.push(performance.now()));
    function collect() {
        focus();
        if (calls) samples.push([performance.now(), calls, triangles, quads]);
        calls = triangles = quads = 0;
        requestAnimationFrame(collect);
    }
    requestAnimationFrame(collect);
    window.lb02 = seconds => {
        const end = performance.now(), from = end - seconds*1000;
        focus();
        return {focusLosses: losses.filter(t => t >= from).length,
                firstQuadMs: samples.find(row => row[3] > 0)?.[0] ?? null,
                samples: samples.filter(row => row[0] >= from)};
    };
})();"""


def watch_window(stop, history):
    api = ctypes.WinDLL("user32")
    api.GetForegroundWindow.restype = ctypes.c_void_p
    api.GetWindowThreadProcessId.argtypes = (ctypes.c_void_p, ctypes.POINTER(ctypes.c_ulong))
    while not stop.is_set():
        pid = ctypes.c_ulong()
        api.GetWindowThreadProcessId(api.GetForegroundWindow(), ctypes.byref(pid))
        history.append((time.monotonic(), pid.value))
        stop.wait(.1)


def check_config(c):
    if not isinstance(c, dict):
        raise ValueError("Each case must be a configuration object")
    config = {**DEFAULTS, **c}
    if config["load"] not in range(4) or config["route"] not in range(3):
        raise ValueError("Unknown load or route")
    if not 0 < config["duration"] <= 600 or not 0 <= config["warmup"] <= 300:
        raise ValueError("Invalid duration or warmup")
    return config


def measure(page, url, report, pid, history, extra):
    config = report["config"]
    page.add_init_script(HOOK)
    page.on("pageerror", lambda error: report["errors"].append(str(error)))
    page.on("response", lambda r: report["errors"].append(f"{r.status} {r.url}") if r.status >= 400 else None)
    query = urlencode(dict(benchmark=1, hud=0, config=json.dumps(config, separators=(",", ":"))), quote_via=quote)
    page.bring_to_front()
    duration = config["duration"]
    timeout = int(1000 * (extra + config["warmup"] + duration))
    with page.expect_console_message(predicate=lambda m: "[LocalBattle] " in m.text, timeout=timeout) as result:
        page.goto(url + "?" + query, wait_until="domcontentloaded", timeout=extra * 1000)
        page.add_style_tag(content="""
            #unity-container {position:fixed!important;inset:0!important;transform:none!important}
            #unity-canvas {width:720px!important;height:1280px!important}
            #unity-footer {display:none}
        """)
        page.locator("#unity-canvas").wait_for(state="visible")
    message = result.value.text.split("[LocalBattle] ", 1)[1]
    if not message.startswith("{"):
        raise RuntimeError(message)
    end = time.monotonic()
    sample = report["sample"] = json.JSONDecoder().raw_decode(message)[0]
    gl = page.evaluate("t => window.lb02(t)", duration)
    pids = [p for stamp, p in history if end-duration <= stamp <= end]
    report["focus"] = dict(browserPid=pid, checks=len(pids), otherPids=sorted(set(pids) - {pid}),
                           browserLosses=gl["focusLosses"], unity=sample["focused"])
    report["foreground"] = bool(not report["headless"] and pids and all(p == pid for p in pids)
                                and not gl["focusLosses"] and sample["focused"])
    rows = gl["samples"]
    if not rows:
        raise RuntimeError("No WebGL draw samples")
    report["gl"] = {"frames": len(rows)}
    report["gl"]["firstQuadMs"] = gl["firstQuadMs"]
    if not config["holdStrength"]:
        # Instanced quads include fading corpses. Keep these separate from Unity's live counts.
        bins = {}
        for a, b in zip(rows, rows[1:]):
            bucket = (b[3] + 35) // 36
            bins.setdefault(bucket, []).append(b[0] - a[0])
        report["gl"]["casualtyBins"] = {
            k: dict(frames=len(gaps), p95=round(sorted(gaps)[(95 * len(gaps) - 1) // 100], 2),
                    maxMs=round(max(gaps), 2)) for k, gaps in bins.items()
        }
    if config["route"] == 2:
        # Post-process requestAnimationFrame timestamps after Unity has exported.
        # A recovery ends after three consecutive intervals within the 30 FPS budget.
        gaps = [b[0] - a[0] for a, b in zip(rows, rows[1:])]
        spikes = []
        for i, gap in enumerate(gaps):
            if gap <= 50:
                continue
            end_index = next((j + 3 for j in range(i + 1, len(gaps) - 2)
                              if max(gaps[j:j + 3]) <= 33.3), None)
            spikes.append(dict(gapMs=round(gap, 2), quads=rows[i + 1][3],
                               recoveryMs=round(rows[end_index][0] - rows[i + 1][0], 2)
                               if end_index is not None else None))
        report["gl"]["panSpikes"] = spikes
    for name, column in zip(("calls", "triangles", "instancedQuads"), range(1, 4)):
        values = [row[column] for row in rows]
        report["gl"][name] = dict(min=min(values), median=statistics.median(values), max=max(values))
    if (sample["width"], sample["height"]) != (720, 1280):
        report["errors"].append("Unexpected internal render resolution")
    if sample["mode"] != MODES[config["load"]] or sample["holdStrength"] != config["holdStrength"] or sample["lod"] != config["lod"]:
        report["errors"].append("Configuration mismatch")
    # The first battle web build serialized an unset route as "". It only supported
    # contact. Never count it as a march or camera-pan validation.
    legacy = not sample.get("route") and "stateHash" not in sample
    report["legacyContact"] = legacy
    if ("Contact" if legacy else sample.get("route")) != ROUTES[config["route"]]:
        report["errors"].append("Route unsupported or mismatched")
    n = (config["redSquads"] + config["blueSquads"]) * 36 if config["load"] else 0
    report["target"] = n
    if sample["squads"] * 36 != n:
        report["errors"].append("Squad count mismatch")
    all_visible = not config["lod"] and config["route"] != 2 and config["load"] in (1, 3)
    if all_visible and config["holdStrength"]:
        if sample["minDrawn"] != n or sample["maxDrawn"] != n or sample["alive"] != n:
            report["errors"].append("Full visible load not sustained")
        if sample["renderer"] == "instanced" and report["gl"]["instancedQuads"]["median"] < n:
            report["errors"].append("WebGL instanced quad count too low")
    if not report["headless"] and not report["foreground"]:
        report["errors"].append("Foreground not verified")
    report["valid"] = not report["errors"]
    report["timingPass"] = (sample["p95"] <= 33.3 and sample["p99"] <= 50 and sample["over100"] == 0
                            and sample.get("maxLag", 0) < .05) if report["foreground"] and report["valid"] else None


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--build", type=Path, required=True)
    p.add_argument("--cases", help="JSON array file, or - for stdin")
    p.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                   datetime.now().strftime("%Y%m%d-%H%M%S-battle-capacity"))
    p.add_argument("--headless", action="store_true")
    p.add_argument("--timeout-extra", type=int, default=90)
    args = p.parse_args()
    if not (args.build / "index.html").is_file():
        p.error("Missing index.html")
    cases = [{}] if not args.cases else json.loads(sys.stdin.read() if args.cases == "-" else
                                                   Path(args.cases).read_text(encoding="utf-8-sig"))
    if not isinstance(cases, list) or not cases:
        p.error("--cases requires a nonempty array")
    configs = [check_config(c) for c in cases]
    if not args.headless and os.name != "nt":
        p.error("Foreground process check requires Windows")
    args.output.mkdir(parents=True, exist_ok=True)
    dest = args.output / "summary.jsonl"
    print(args.output.resolve(), flush=True)
    failures = 0
    with dest.open("x", encoding="utf-8") as stream, ThreadingHTTPServer(
            ("127.0.0.1", 0), partial(Handler, directory=str(args.build))) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            with sync_playwright() as pw:
                browser = pw.chromium.launch(channel="chrome", headless=args.headless,
                                             args=["--no-proxy-server", "--enable-webgl"])
                cdp = browser.new_browser_cdp_session()
                pid = next(i["id"] for i in cdp.send("SystemInfo.getProcessInfo")["processInfo"] if i["type"] == "browser")
                for number, config in enumerate(configs, 1):
                    report = dict(case="LB02", number=number, started=datetime.now().astimezone().isoformat(),
                                  config=config, headless=args.headless, valid=False, build=str(args.build.resolve()), errors=[])
                    stop, history = Event(), []
                    page = browser.new_page(viewport={"width": 720, "height": 1280}, device_scale_factor=1)
                    if not args.headless:
                        Thread(target=watch_window, args=(stop, history), daemon=True).start()
                    try:
                        measure(page, f"http://127.0.0.1:{server.server_port}/", report, pid, history, args.timeout_extra)
                    except Exception as exc:
                        report["errors"].append(repr(exc))
                    finally:
                        stop.set()
                        failures += not report["valid"]
                        stream.write(json.dumps(report, ensure_ascii=False) + "\n")
                        stream.flush()
                        print(number, report.get("target"), "valid", report["valid"], "P95",
                              report.get("sample", {}).get("p95"), report["errors"], flush=True)
                        page.close()
                browser.close()
        finally:
            server.shutdown()
    return int(failures != 0)


if __name__ == "__main__":
    sys.exit(main())
