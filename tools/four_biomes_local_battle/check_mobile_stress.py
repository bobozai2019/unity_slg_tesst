"""MS01: ranged 2 -> 3600 -> 7200 -> 14800 -> 2 -> melee 2 on one mobile page."""
import argparse
import json
import re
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


# The ordinary hook sums six-index instanced quads across both soldier atlases.
# A squad submits connected segments for each arrow, then a disconnected
# impact quad. Check the first and last squad including their vertex offsets.
# Neither counts alone nor the previous ribbon/tip topology identify this mesh.
VOLLEY_HOOK = """(() => {
    const proto = WebGL2RenderingContext.prototype;
    const original = proto.drawElements;
    const layouts = new Map();
    for (const [squads, perSquad, segments] of
        [[2,1,5], [2,12,5], [50,12,5], [50,12,2], [100,12,2], [200,12,2]]) {
        const stride = (segments * perSquad + 1) * 6;
        const vertices = 2 * (segments + 1) * perSquad + 4;
        const count = squads * stride;
        layouts.set(count, {squads, perSquad, segments, stride, vertices, count,
                            arrows: squads * perSquad});
    }
    const indices16 = new Uint16Array(366), indices32 = new Uint32Array(366);
    const v = window.volleyProbe = {
        pulses: 0, start: -1, last: -1000, matched: 0, unrelated: 0, arrows: 0, frames: {}
    };
    const quad = [0,1,2,2,1,3];
    function squad(index, layout, base) {
        let n = 0;
        for (let arrow=0; arrow<=layout.perSquad; arrow++) {
            const length = arrow === layout.perSquad ? 1 : layout.segments;
            for (let q=0; q<length; q++)
                for (const offset of quad)
                    if (index[n++] !== base + 2*q + offset) return false;
            base += 2 * (length + 1);
        }
        return true;
    }
    proto.drawElements = function(...args) {
        const layout = layouts.get(args[1]);
        if (args[0] === this.TRIANGLES && layout &&
            (args[2] === this.UNSIGNED_SHORT || args[2] === this.UNSIGNED_INT)) {
            const indices = args[2] === this.UNSIGNED_SHORT ? indices16 : indices32;
            const check = i => {
                this.getBufferSubData(this.ELEMENT_ARRAY_BUFFER,
                    args[3] + indices.BYTES_PER_ELEMENT * i * layout.stride, indices, 0, layout.stride);
                return squad(indices, layout, i * layout.vertices);
            };
            if (check(0) && check(layout.squads - 1)) {
                const now = performance.now();
                if (now - v.last > 135 || v.count !== layout.count) {
                    v.pulses++;
                    v.start = now;
                }
                v.last = now;
                v.matched++;
                Object.assign(v, layout);
                v.frames[v.count] = (v.frames[v.count] || 0) + 1;
            } else {
                v.unrelated++;
            }
        }
        return original.apply(this, args);
    };
})();"""


def check(page, url, output, report):
    page.add_init_script(HOOK)
    page.add_init_script(VOLLEY_HOOK)
    page.add_init_script("""(() => {
        window.touchLog = [];
        for (const name of ["touchstart","touchend","touchcancel"]) {
            window.addEventListener(name, e => window.touchLog.push({
                type:e.type, id:e.target.id, trusted:e.isTrusted
            }), true);
        }
    })()""")
    page.on("pageerror", lambda error: report["errors"].append(str(error)))
    page.on("console", lambda msg: report["console"].append(msg.text))
    canvas = page.locator("#unity-canvas")
    response = page.goto(url)
    assert response.ok and page.url == url
    canvas.wait_for(state="visible")
    cdp = page.context.new_cdp_session(page)

    def save(name):
        data = page.screenshot(path=output / (name + ".png"))
        image = Image.open(BytesIO(data)).convert("RGB")
        assert image.size == (390, 844)
        return image

    def observed(key, target, timeout=45000):
        # A changed camera briefly culls some members. Require repeated actual
        # draws at the requested strength, not just a changed text label.
        page.wait_for_function(
            """n => quadFrames.slice(-16).filter(q => q === n).length >= 12""",
            arg=target, timeout=timeout)
        recent = page.evaluate("quadFrames.slice(-16)")
        report[key] = recent
        assert recent.count(target) >= 12, recent

    def wait_draws(n):
        page.wait_for_function("start => quadFrames.length >= start",
                               arg=page.evaluate("quadFrames.length") + n, timeout=20000)

    def combat_sample(name, people, archers, arrows):
        msg = page.wait_for_event("console", predicate=lambda m: "[LocalBattle] {" in m.text,
                                  timeout=105000)
        sample = json.JSONDecoder().raw_decode(msg.text.split("[LocalBattle] ", 1)[1])[0]
        report[name] = sample
        assert sample["mode"] == "Full" and sample["holdStrength"]
        assert sample["alive"] == sample["minDrawn"] == sample["maxDrawn"] == people
        assert sample["archerSquads"] == archers and sample["maxAttacking"] >= 2
        assert sample["settings"]["arrowsPerVolley"] == 12
        assert sample["settings"]["archersPerArrow"] == 3
        assert sample["lastVolleyArrows"] == arrows
        for key in ("redArcherPercent", "blueArcherPercent"):
            assert sample["settings"][key] == (50 if archers else 0)
        if archers:
            assert sample["volleys"] >= 4
        else:
            assert sample["volleys"] == 0
        print(f'{name}: archers={archers}, volleys={sample["volleys"]}, last={arrows}', flush=True)

    def touch(label, x, y, hold_ms=0):
        # LocalBattlePanel.StressPanel uses safe-area coordinates scaled to a
        # 360-unit width with y=0 at a baseline 14 units above the lower edge.
        box = canvas.bounding_box()
        w, h = canvas.evaluate("c => [c.width, c.height]")
        scale = min(w / 360, h / 555)
        px = box["x"] + (.5 + (x - 180) * scale / w) * box["width"]
        py = box["y"] + (1 + (y - 14) * scale / h) * box["height"]
        assert 0 <= px < 390 and 0 <= py < 844, box
        report["actions"].append(dict(button=label, x=px, y=py))
        # Do not let a fast synthetic tap complete between Unity input frames.
        cdp.send("Input.dispatchTouchEvent", {"type": "touchStart", "touchPoints": [
            {"x": px, "y": py, "id": 1, "radiusX": 3, "radiusY": 3, "force": .8}]})
        try:
            wait_draws(3)
            if hold_ms:
                # Exercise the panel's real long-press auto-repeat control.
                page.evaluate("ms => new Promise(resolve => setTimeout(resolve, ms))", hold_ms)
        finally:
            cdp.send("Input.dispatchTouchEvent", {"type": "touchEnd", "touchPoints": []})
        wait_draws(4)

    def short_sample():
        # Keep the default warmup to avoid measuring the first camera animation.
        touch("sampleTab", 208, -364)
        touch("durationMinus", 167, -80, hold_ms=6100)

    observed("initial", 2, timeout=90000)
    report["canvas"] = canvas.bounding_box()
    report["buffer"] = canvas.evaluate("c => [c.width, c.height]")
    report["viewport"] = page.evaluate("() => [innerWidth, innerHeight, navigator.maxTouchPoints]")
    assert report["viewport"][:2] == [390, 844] and report["viewport"][2] > 0
    # Let the camera settle and verify that the minimum survives contact.
    wait_draws(150)
    observed("minimum", 2)
    minimum = save("minimum")

    def capture_flight(name, expected, segments=2, impact=False):
        pulse = page.evaluate("volleyProbe.pulses")
        page.wait_for_function("""([n, detail, previous]) => {
            const v = volleyProbe;
            return v.pulses > previous && v.arrows === n && v.segments === detail &&
                v.frames[v.count] >= 5 && v.last - v.start >= 195 && v.last - v.start < 295 &&
                performance.now() - v.last < 65;
        }""", arg=[expected, segments, pulse], timeout=15000)
        probe = report[name + "Probe"] = page.evaluate("volleyProbe")
        assert probe["count"] == 6 * (expected * segments + probe["squads"])
        image = save(name)
        if impact:
            page.wait_for_function("""start => volleyProbe.last - start >= 555""", arg=probe["start"])
            hit = report[name + "ImpactProbe"] = page.evaluate("volleyProbe")
            assert hit["pulses"] == probe["pulses"]
            hit_image = save(name + "-impact")
            report["impactDelta"] = delta(image, hit_image, (10, 215, 380, 615))
            assert report["impactDelta"] > 0
        return image

    flight = capture_flight("flight", 2, 5)
    touch("parameters", 271, -23)
    touch("effectsTab", 320, -364)
    save("effects")
    short_sample()
    touch("apply", 273, -23)
    combat_sample("rangedSample", 2, 2, 2)
    # On the second preset row the four choices are 1800, 3600, 7200 and 14800.
    previous = 2
    for target, x, archers, arrows in [(3600, 138, 50, 600), (7200, 222, 100, 1200),
                                       (14800, 306, 200, 2400)]:
        touch("parameters", 271, -23)
        touch(str(target), x, -265)
        if target == 3600:
            panel = save("panel")
            report["panelDelta"] = delta(minimum, panel, (30, 400, 360, 705))
            assert report["panelDelta"] > 10, "Parameter panel did not open"
        wait_draws(16)
        observed(f"draft{target}", previous)
        touch("apply", 273, -23)
        observed(f"applied{target}", target)
        wait_draws(40)
        observed(f"stable{target}", target)
        high = capture_flight(str(target), arrows)
        report[f"sceneDelta{target}"] = delta(minimum, high, (10, 245, 380, 610))
        assert report[f"sceneDelta{target}"] > 3, f"No visible formation change for {target}"
        combat_sample(f"sample{target}", target, archers, arrows)
        previous = target
    touch("parameters", 271, -23)
    touch("restoreMinimum", 145, -23)
    wait_draws(16)
    observed("restoreNotApplied", previous)
    touch("apply", 273, -23)
    observed("restored", 2)
    wait_draws(150)
    observed("restoredStable", 2)
    save("restored")
    touch("parameters", 271, -23)
    touch("rangedTab", 264, -364)
    for team, y in [("red", -312), ("blue", -265)]:
        for _ in range(5):
            touch(team + "ArcherMinus", 167, y)
    save("zero-archers")
    short_sample()
    touch("apply", 273, -23)
    wait_draws(150)
    observed("meleeDraws", 2)
    save("melee")
    before = page.evaluate("volleyProbe")
    combat_sample("meleeSample", 2, 0, 0)
    after = page.evaluate("volleyProbe")
    report["meleePulses"] = after["pulses"] - before["pulses"]
    report["unrelatedIndexMatches"] = after["unrelated"] - before["unrelated"]
    assert after["matched"] == before["matched"], "Arrow topology present in melee mode"
    assert report["meleePulses"] == 0, "Volley rendering still active in melee mode"
    report["touches"] = page.evaluate("touchLog")
    assert [t["type"] for t in report["touches"]] == ["touchstart", "touchend"] * 32
    assert all(t["trusted"] and t["id"] == "unity-canvas" for t in report["touches"])

    # Keep the entire touch sequence above on the default page. Use the public
    # benchmark query for controlled camera and orientation comparisons.
    assert report["rangedSample"]["settings"]["duelAngle"] == 0
    for name, angle, height, people, arrows in (
        ("flight-45", 45, 8, 2, 2),
        ("flight-90", 90, 8, 2, 2),
        ("flight-90-72-H12", 90, 12, 72, 24),
        ("3600-H14", 0, 14, 3600, 600),
    ):
        config = dict(duelAngle=angle, size=height, warmup=2, duration=4)
        if people == 72:
            config.update(redSquads=1, blueSquads=1, members=36,
                          redArcherPercent=100, blueArcherPercent=100)
        elif people == 3600:
            config.update(redSquads=50, blueSquads=50, members=36)
        query = urlencode(dict(benchmark=1, config=json.dumps(config, separators=(",", ":"))),
                          quote_via=quote)
        start = len(report["console"])
        response = page.goto(url + "?" + query)
        assert response.ok
        canvas.wait_for(state="visible")
        page.wait_for_function("window.quadFrames.length >= 90", timeout=90000)
        if people != 3600:
            observed(name + "Draws", people)
        frame = capture_flight(name, arrows, 5, impact=people == 3600)
        if people == 2:
            report[name + "Delta"] = delta(frame, flight, (10, 210, 380, 620))
            assert report[name + "Delta"] > 0
        sample_line = next((m for m in report["console"][start:] if "[LocalBattle] {" in m), None)
        if not sample_line:
            sample_line = page.wait_for_event("console", predicate=lambda m: "[LocalBattle] {" in m.text,
                                              timeout=30000).text
        sample = json.JSONDecoder().raw_decode(sample_line.split("[LocalBattle] ", 1)[1])[0]
        report[name + "Sample"] = sample
        assert sample["alive"] == people
        assert sample["archerSquads"] == (50 if people == 3600 else 2)
        assert sample["lastVolleyArrows"] == arrows
        assert all(sample["settings"][key] == value for key, value in config.items())
        print(f"{name} captured", flush=True)
    assert not report["errors"], report["errors"]
    failures = [m for m in report["console"] if re.search(
        r"\w+Exception:|RuntimeError:|\[LocalBattle\] (?:InvalidConfig|ArenaStale|ArtMissing|SpawnBlocked)", m)]
    assert not failures, failures


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    args = parser.parse_args()
    build = args.build.resolve()
    assert (build / "index.html").is_file(), build
    output = Path("artifacts/tests") / datetime.now().strftime("%Y%m%d-%H%M%S-mobile-stress")
    output.mkdir(parents=True)
    print(output.resolve(), flush=True)
    report = dict(case="MS01", build=str(build), passed=False, console=[], errors=[], actions=[])
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=str(build))) as server:
        Thread(target=server.serve_forever, daemon=True).start()
        with sync_playwright() as p:
            browser = p.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server", "--enable-webgl"])
            page = browser.new_page(viewport={"width": 390, "height": 844}, device_scale_factor=1,
                                    is_mobile=True, has_touch=True, user_agent=p.devices["Pixel 7"]["user_agent"])
            try:
                check(page, f"http://127.0.0.1:{server.server_port}/", output, report)
                report["passed"] = True
            except Exception as exc:
                report["failure"] = repr(exc)
                report["lastVolleyProbe"] = page.evaluate("window.volleyProbe")
                report["lastFrames"] = page.evaluate("window.quadFrames?.slice(-40)")
                report["touches"] = page.evaluate("window.touchLog")
                page.screenshot(path=output / "failure.png")
                raise
            finally:
                (output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
                browser.close()
                server.shutdown()
    print("MS01 PASS")


if __name__ == "__main__":
    main()
