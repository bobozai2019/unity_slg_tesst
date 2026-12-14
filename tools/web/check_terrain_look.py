"""TL01: compare the real terrain canvas across presets and saved adjustments."""
import argparse
import hashlib
import json
from datetime import datetime
from io import BytesIO
from pathlib import Path
from struct import iter_unpack

from PIL import Image
from playwright.sync_api import expect, sync_playwright


def check(page, url, report):
    page.on("pageerror", lambda e: report["errors"].append(str(e)))
    page.on("console", lambda m: report["errors"].append(m.text) if
            "Exception:" in m.text or "RuntimeError:" in m.text else None)
    assert page.goto(url, timeout=90000).ok
    canvas = page.locator("#map")
    label = page.locator("#label")
    zoom = page.locator("#zoom")

    def button(text):
        return page.get_by_role("button", name=text, exact=True)

    def capture(name):
        # A Unity update, camera pass and compositor frame must follow each input.
        page.evaluate("""() => new Promise(done => {
            let left = 5;
            const tick = () => --left ? requestAnimationFrame(tick) : done();
            requestAnimationFrame(tick);
        })""")
        image = Image.open(BytesIO(canvas.screenshot())).convert("RGB")
        # Exclude the heading above the map, otherwise a relabel alone would pass.
        body = image.tobytes()[image.width * 3 * 75:]
        report["canvas"][name] = hashlib.sha256(body).hexdigest()
        return body

    def shot(name):
        capture(name)
        return report["canvas"][name]

    def stable_counts():
        # Each adjustment restarts the sample window but leaves the previous
        # readings visible. Wait for two matching *new* publications.
        return page.locator("#calls").evaluate("""calls => new Promise((resolve, reject) => {
            let previous = '';
            const observer = new MutationObserver(() => {
                const triangles = Number(document.getElementById('tris').textContent.replaceAll(',', ''));
                const draws = Number(calls.textContent);
                const key = triangles + '/' + draws;
                if (triangles > 0 && draws > 0 && previous === key) {
                    observer.disconnect();
                    clearTimeout(deadline);
                    resolve({triangles, draws});
                }
                previous = key;
            });
            const deadline = setTimeout(() => {
                observer.disconnect();
                reject(new Error('No stable WebGL counts, last pair ' + previous));
            }, 30000);
            observer.observe(calls, {childList:true, characterData:true, subtree:true});
        })""")

    def check_gravel(region, balanced):
        gravel = page.locator("#gravel")
        readings = report["gravel"][region] = {}
        expect(gravel).to_have_value("75")
        for step, value in (("off", "0"), ("full", "100"), ("restored", "0")):
            gravel.fill(value)
            expect(gravel).to_have_value(value)
            expect(page.locator("#gravelValue")).to_have_text(value + "%")
            expect(zoom).to_have_value("36")
            readings[step] = stable_counts()
            pixels = capture(f"{region}-gravel-{step}")
            if step == "off":
                reference = pixels
            elif step == "full":
                assert len(pixels) == len(reference), region
                changed = sum(a != b for a, b in zip(iter_unpack("BBB", reference),
                                                      iter_unpack("BBB", pixels)))
                readings["changedPixels"] = changed
                readings["sampledPixels"] = len(reference) // 3
                assert changed > 0, f"{region}: gravel slider did not affect the map"
            else:
                assert pixels == reference, f"{region}: zero gravel did not restore the map"
        assert readings["off"] == readings["full"] == readings["restored"], (region, readings)
        button("均衡").click()
        expect(gravel).to_have_value("75")
        assert shot(f"{region}-balanced-again") == balanced, region

    expect(button("均衡")).to_be_enabled(timeout=90000)
    expect(page.locator("#loading")).to_be_hidden()
    expect(page.locator("#tris")).not_to_have_text("—", timeout=30000)
    modes = {}
    for mode in ("原版", "轻量", "精细", "均衡"):
        button(mode).click()
        expect(button(mode)).to_have_attribute("aria-pressed", "true")
        expect(label).to_contain_text(mode)
        expect(zoom).to_have_value("36")
        modes[mode] = shot(mode)
    assert len(set(modes.values())) == 4, modes
    button("按住看原版").hover()
    page.mouse.down()
    expect(label).to_contain_text("原版")
    assert shot("hold") == modes["原版"], "Held map differs from baseline"
    page.mouse.up()
    expect(label).to_contain_text("均衡")
    assert shot("release") == modes["均衡"], "Releasing changed the previous map"
    regions = {}
    report["gravel"] = {}
    for region in ("秋水稻乡", "雪地山口", "赤岩绿洲", "溪谷林地"):
        button(region).click()
        expect(label).to_contain_text(region)
        regions[region] = shot(region)
        check_gravel(region, regions[region])
    assert len(set(regions.values())) == 4, regions
    assert regions["溪谷林地"] == modes["均衡"]

    previous = modes["均衡"]
    # Check the shadow when its casting objects are still present.
    sliders = ("gravel", "shadow", "cliff", "trees", "bank", "grass", "paint")
    for field in sliders:
        control = page.locator("#" + field)
        control.fill("0")
        expect(label).to_contain_text("自定义")
        expect(control).to_have_value("0")
        current = shot(field)
        assert current != previous, f"Adjusting {field} did not change the map"
        previous = current
    canvas.hover()
    page.mouse.wheel(0, -120)
    expect(zoom).to_have_value("34")
    saved = shot("zoom")
    assert saved != previous
    button("保存自定义").click()
    expect(page.locator("#results")).to_contain_text("已保存")
    button("复位镜头").click()
    expect(zoom).to_have_value("36")
    assert shot("reset") == previous
    button("秋水稻乡").click()
    button("轻量").click()
    button("载入").click()
    expect(label).to_have_text("溪谷林地 · 自定义")
    expect(zoom).to_have_value("34")
    for field in sliders:
        expect(page.locator("#" + field)).to_have_value("0")
    assert shot("loaded") == saved, "Loaded settings did not restore the map"

    button("均衡").click()
    for width, height in ((360, 640), (720, 1280), (540, 960)):
        page.locator("#res").select_option(str(width))
        page.wait_for_function("([w,h]) => { const c = document.querySelector('#map'); "
                               "return c.width === w && c.height === h }", arg=[width, height])
        shot(f"canvas{width}")
        assert canvas.evaluate("c => [c.width,c.height]") == [width, height]
    assert len({report["canvas"][f"canvas{w}"] for w in (360, 540, 720)}) == 3
    page.set_viewport_size({"width": 390, "height": 844})
    expect(button("载入")).to_be_visible()
    report["narrow"] = page.evaluate("""() => [innerWidth,document.documentElement.scrollWidth]""")
    assert report["narrow"] == [390, 390], report["narrow"]
    assert not report["errors"], report["errors"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-terrain-controls"))
    args = parser.parse_args()
    args.output.mkdir(parents=True)
    print(args.output.resolve(), flush=True)
    report = dict(case="TL01", url=args.url, canvas={}, errors=[], passed=False)
    with sync_playwright() as p:
        browser = p.chromium.launch(headless=True, args=["--enable-webgl", "--enable-unsafe-swiftshader"])
        page = browser.new_page(viewport={"width": 1280, "height": 996}, device_scale_factor=1)
        try:
            check(page, args.url, report)
            report["passed"] = True
        except Exception as exc:
            report["failure"] = repr(exc)
            if not page.is_closed():
                page.screenshot(path=args.output / "failure.png", full_page=True)
            raise
        finally:
            (args.output / "report.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
            browser.close()
    print("TL01 PASS")


if __name__ == "__main__":
    main()
