import argparse
import json
from io import BytesIO
from pathlib import Path
from time import perf_counter

from PIL import Image, ImageStat, ImageChops
from playwright.sync_api import sync_playwright

parser = argparse.ArgumentParser(description="Measure cold startup and the first verified drag in desktop Chrome.")
parser.add_argument("url", help="Base URL of the FourBiomesWorld preview")
parser.add_argument("output", type=Path, help="New JSON file for the run")
args = parser.parse_args()

result=[]
with sync_playwright() as p:
    browser=p.chromium.launch(channel="chrome",headless=True,args=["--no-proxy-server","--enable-webgl"])
    for network in ("lan","20Mbps-40ms"):
        context=browser.new_context(viewport={"width":390,"height":844})
        page=context.new_page()
        cdp=context.new_cdp_session(page)
        cdp.send("Network.enable")
        cdp.send("Network.setCacheDisabled",{"cacheDisabled":True})
        if network!="lan":
            cdp.send("Network.emulateNetworkConditions",{"offline":False,"latency":40,"downloadThroughput":2500000,"uploadThroughput":1000000})
        events=[]
        page.on("console",lambda m:events.append((round((perf_counter()-started)*1000),m.text.strip())) if "[BiomeWorld]" in m.text else None)
        started=perf_counter()
        page.goto(f"{args.url.rstrip('/')}/?streaming=1",wait_until="domcontentloaded")
        page.wait_for_function("document.querySelector('#unity-loading-bar').style.display==='none'",timeout=120000)
        engine=round((perf_counter()-started)*1000)
        canvas=page.locator("#unity-canvas")
        def frame(): return Image.open(BytesIO(canvas.screenshot())).convert("RGB").resize((90,160))
        for _ in range(100):
            first=frame()
            stats=ImageStat.Stat(first)
            if stats.mean[0]>110 and stats.stddev[0]>12: break
            page.wait_for_timeout(70)
        else: raise AssertionError("No map frame")
        first_ms=round((perf_counter()-started)*1000)
        box=canvas.bounding_box()
        x,y=box["x"]+box["width"]*.50,box["y"]+box["height"]*.50
        for _ in range(20):
            before=frame()
            page.mouse.move(x,y); page.mouse.down(); page.wait_for_timeout(35)
            page.mouse.move(x+42,y+30,steps=5); page.wait_for_timeout(50); page.mouse.up()
            after=frame()
            if max(ImageStat.Stat(ImageChops.difference(before,after)).mean)>2: break
            page.wait_for_timeout(90)
        else: raise AssertionError("Map did not pan")
        pan_ms=round((perf_counter()-started)*1000)
        perf=page.evaluate("performance.getEntriesByType('resource').map(r=>[r.name,r.responseEnd,r.encodedBodySize])")
        row={"network":network,"engine_ready_ms":engine,"first_map_ms":first_ms,"pan_verified_ms":pan_ms,"events":events,"resources":perf}
        result.append(row)
        print({k:v for k,v in row.items() if k not in ("events","resources")},flush=True)
        context.close()
    browser.close()
args.output.parent.mkdir(parents=True, exist_ok=True)
with args.output.open("x", encoding="utf-8") as stream:
    json.dump(result, stream, indent=2)

