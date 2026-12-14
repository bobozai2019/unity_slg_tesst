"""TL02 · 在独立的无头 Chromium 中核对四境同机位采样及还原。"""
import argparse
from datetime import datetime
import json
from pathlib import Path
import re

from playwright.sync_api import expect, sync_playwright


REGIONS = ("溪谷林地", "秋水稻乡", "雪地山口", "赤岩绿洲")
PRESETS = ("原版", "轻量", "均衡", "精细")

# A loader may dispose its throwaway capability probe. Distinguish that from
# losing the actual map, including events fired before the first rendered frame.
TRACE_CONTEXTS = """
(() => {
  const events = window.terrainContexts = [];
  const ids = new WeakMap(), extensions = new WeakSet();
  let sequence = 0;
  function record(canvas, kind) {
    if (!ids.has(canvas)) ids.set(canvas, ++sequence);
    events.push({ms:Math.round(performance.now()), id:canvas.id || '',
                 connected:canvas.isConnected, canvas:ids.get(canvas), kind});
  }
  const proto = HTMLCanvasElement.prototype;
  const getContext = proto.getContext;
  proto.getContext = function(type, ...options) {
    const gl = getContext.call(this, type, ...options);
    if (gl && /webgl/.test(type) && !ids.has(this)) {
      record(this, type);
      this.addEventListener('webglcontextlost', () => record(this, 'lost'));
      this.addEventListener('webglcontextrestored', () => record(this, 'restored'));
      const getExtension = gl.getExtension;
      gl.getExtension = function(name) {
        const extension = getExtension.call(this, name);
        if (name === 'WEBGL_lose_context' && extension && !extensions.has(extension)) {
          extensions.add(extension);
          const lose = extension.loseContext;
          extension.loseContext = function() {
            record(gl.canvas, 'loseContext()');
            return lose.call(this);
          };
        }
        return extension;
      };
    }
    return gl;
  };
})();
"""


def screen_state(page):
    return page.evaluate("""() => {
        const canvas = document.querySelector('#map');
        const gl = canvas.getContext('webgl2');
        return {
            label: document.querySelector('#label').textContent,
            zoom: Number(document.querySelector('#zoom').value),
            dimensions: [gl.drawingBufferWidth, gl.drawingBufferHeight],
            lost: gl.isContextLost(),
            values: Array.from(document.querySelectorAll('input[type=range]'), el=>el.value),
            enabled: !document.querySelector('#reset').disabled
        };
    }""")


def sample(page, url, report, out):
    errors = report["错误"]
    page.add_init_script(TRACE_CONTEXTS)
    page.on("pageerror", lambda err: errors.append(str(err)))
    page.on("console", lambda msg: report["上下文警告"].append(msg.text[:500])
            if re.search(r"context[_ ]lost", msg.text, re.I) else None)
    page.on("console", lambda msg: errors.append(msg.text[:500])
            if re.search(r"\w+Exception:|RuntimeError:", msg.text, re.I) else None)
    response = page.goto(url, timeout=90000)
    assert response.ok, response.status
    start = page.get_by_role("button", name="四档同机位采样", exact=True)
    expect(start).to_be_enabled(timeout=90000)
    expect(page.locator("#fps")).to_have_text(re.compile(r"^\d+\.\d+$"), timeout=30000)
    report["构建"] = page.evaluate("window.buildName")
    report["渲染器"] = page.locator("#map").evaluate("""canvas => {
        const gl = canvas.getContext('webgl2');
        const ext = gl.getExtension('WEBGL_debug_renderer_info');
        return gl.getParameter(ext ? ext.UNMASKED_RENDERER_WEBGL : gl.RENDERER);
    }""")
    result = page.locator("#results")
    # Check that an interrupted run cannot leave a stale report.
    initial = screen_state(page)
    assert not initial["lost"], initial
    start.click()
    page.get_by_role("button", name="停止采样", exact=True).click()
    expect(result).to_contain_text("中止")
    expect(result.get_by_role("table")).to_have_count(0)
    assert screen_state(page) == initial
    report["中止后还原"] = True
    for region in REGIONS:
        page.get_by_role("button", name=region, exact=True).click()
        before = screen_state(page)
        assert before["label"] == region + " · 均衡" and before["enabled"], before
        assert not before["lost"], before
        assert before["zoom"] == 36 and before["dimensions"] == [540, 960], before
        start.click()
        expect(page.get_by_role("button", name="复位镜头")).to_be_disabled()
        expect(start).to_be_visible(timeout=135000)
        text = result.inner_text()
        assert region in text and "每档 120 帧" in text and "540 × 960" in text, text
        rows = result.locator("tr").evaluate_all(
            "rs=>rs.slice(1).map(r=>Array.from(r.cells, c=>c.textContent))")
        assert [r[0] for r in rows] == list(PRESETS), rows
        readings = {}
        for mode, fps, p95, triangles, calls in rows:
            readings[mode] = {
                "FPS": float(fps), "P95毫秒": float(p95),
                "提交三角形": int(triangles.replace(",", "")), "绘制调用": float(calls)
            }
            assert all(value > 0 for value in readings[mode].values()), readings
        # Different tiers should produce different geometry, independent of vsync.
        counts = [readings[name]["提交三角形"] for name in PRESETS[1:]]
        assert counts[0] < counts[1] < counts[2], counts
        after = screen_state(page)
        assert not after["lost"], after
        assert after == before, "未还原 " + region
        report["地貌"][region] = {"恢复状态": before["label"], "参数": before["values"],
                                  "采样前后上下文丢失": [before["lost"], after["lost"]], "采样": readings}
        print(region, readings, flush=True)
        if region == REGIONS[0]:
            expect(page.locator("#tris")).to_have_text(
                f'{readings["均衡"]["提交三角形"]:,}', timeout=15000)
            page.screenshot(path=out / "sample.png", full_page=True)
    trace = report["上下文记录"] = page.evaluate("window.terrainContexts")
    maps = {e["canvas"] for e in trace if e["id"] == "map"}
    assert len(maps) == 1, trace
    assert not any(e["canvas"] in maps and e["kind"] in ("lost", "loseContext()")
                   for e in trace), trace
    other_losses = {e["canvas"] for e in trace
                    if e["kind"] in ("lost", "loseContext()") and e["canvas"] not in maps}
    assert len(report["上下文警告"]) <= len(other_losses), trace
    assert not errors, errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("url")
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-terrain-sample"))
    args = parser.parse_args()
    args.output.mkdir(parents=True)
    print(args.output.resolve(), flush=True)
    report = {"用例": "TL02", "地址": args.url, "环境": "桌面无头 Chromium",
              "半高": 36, "绘图缓冲": [540, 960], "每档帧数": 120, "地貌": {},
              "错误": [], "上下文警告": [], "通过": False}
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(headless=True, args=["--enable-webgl", "--no-proxy-server"])
        report["版本"] = browser.version
        page = browser.new_page(viewport={"width": 1220, "height": 1000}, device_scale_factor=1)
        try:
            sample(page, args.url, report, args.output)
            report["通过"] = True
        except Exception as exc:
            report["失败说明"] = repr(exc)
            if not page.is_closed():
                report["上下文记录"] = page.evaluate("window.terrainContexts")
            raise
        finally:
            (args.output / "report.json").write_text(
                json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
            browser.close()


if __name__ == "__main__":
    main()
