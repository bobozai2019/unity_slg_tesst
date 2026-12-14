import argparse
import json
import re
import statistics
from io import BytesIO
from pathlib import Path

from PIL import Image, ImageChops, ImageStat
from playwright.sync_api import sync_playwright

HOOK="""(() => {
    const proto=WebGL2RenderingContext.prototype;
    const names=['drawArrays','drawElements','drawArraysInstanced','drawElementsInstanced'];
    window.worldDraws = async function () {
        const original=names.map(name=>proto[name]);
        let frame;
        const frames=[];
        names.forEach((name,i)=>proto[name]=function(...args){
            if(frame && args[0]===this.TRIANGLES) {
                const indexed=name.includes('Elements');
                frame.calls++;
                frame.triangles+=args[indexed?1:2]/3*(name.endsWith('Instanced')?args[indexed?4:3]:1);
            }
            return original[i].apply(this,args);
        });
        try {
            for(let i=0;i<22;i++){
                await new Promise(requestAnimationFrame);
                if(frame && frame.triangles>0)frames.push(frame);
                frame={calls:0,triangles:0};
            }
            return frames;
        } finally { names.forEach((name,i)=>proto[name]=original[i]); }
    };
})();"""
ZOOM=re.compile(r"\[BiomeWorld\] zoom size=(\d+\.\d+) fit=(\d+\.\d+) whole=(True|False)")
EVENT=re.compile(r"\[BiomeWorld\] (load|unload) (tile-\d-\d)")


def run(page, url, output, expected_version):
    console,errors,requests=[],[],[]
    delayed=[]
    hold=True
    def tile_request(route):
        if hold: delayed.append(route)
        else: route.continue_()
    page.route(re.compile(r"/tile-\d-\d\.bundle\?"),tile_request)
    page.add_init_script(HOOK)
    page.on('console',lambda msg:console.append(msg.text.strip()))
    page.on('pageerror',lambda error:errors.append(str(error)))
    page.on('request',lambda r:requests.append(r.url) if '.bundle' in r.url else None)
    html=page.goto(url,wait_until='domcontentloaded')
    assert html.ok and (expected_version is None or expected_version in html.text())
    canvas=page.locator('#unity-canvas')

    def until(test,detail,ms=15000):
        for _ in range(ms//75):
            if test(): return
            page.wait_for_timeout(75)
        raise AssertionError((detail,console[-20:],errors))

    def snapshot(name):
        return Image.open(BytesIO(canvas.screenshot(path=output/f'{name}.png'))).convert('RGB')

    def zoom():
        arr=[(float(m[1]),float(m[2]),m[3]) for line in console if (m:=ZOOM.search(line))]
        return arr[-1] if arr else (0,0,'False')

    def resident():
        live=set()
        for line in console:
            if m:=EVENT.search(line):
                if m[1]=='load': live.add(m[2])
                else: live.discard(m[2])
        return live

    until(lambda:any('overview surface ready' in line for line in console),'surface',90000)
    page.wait_for_timeout(300)
    assert not resident()
    area=canvas.bounding_box()
    x,y=area['x']+area['width']/2,area['y']+area['height']/2
    first=snapshot('first-map-overview')
    page.mouse.move(x,y); page.mouse.down(); page.wait_for_timeout(55)
    page.mouse.move(x+24,y+16,steps=4); page.wait_for_timeout(65); page.mouse.up()
    moved=snapshot('first-map-panned')
    first_delta=max(ImageStat.Stat(ImageChops.difference(first,moved)).mean)
    assert first_delta>=3 and not resident(),(first_delta,resident())
    hold=False
    for route in delayed: route.continue_()
    until(lambda:'tile-3-4' in resident() and len(resident())>=3,'initial detail')
    snapshot('near-before')
    box=canvas.bounding_box()
    center=(box['x']+box['width']/2,box['y']+box['height']/2)
    page.mouse.move(*center)
    steps=0
    for _ in range(24):
        if zoom()[2]=='True': break
        page.mouse.wheel(0,120)
        steps+=1
        page.wait_for_timeout(115)
    else: raise AssertionError((steps,zoom(),console[-20:]))
    assert steps<=14,(steps,zoom())
    assert zoom()[0]>=940 and abs(zoom()[0]-zoom()[1])<.02,zoom()
    until(lambda:not resident(),'unload detailed tiles')
    count=len(requests)
    page.wait_for_timeout(940)
    assert count==len(requests),requests[count:]
    overview_requests = len(requests)-count
    whole=snapshot('full-world')
    w,h=whole.size
    colors=[]
    for x,y in ((.12,.12),(.88,.12),(.12,.88),(.88,.88)):
        patch=whole.crop((int(w*x)-6,int(h*y)-6,int(w*x)+6,int(h*y)+6))
        colors.append(ImageStat.Stat(patch).mean)
    assert colors[1][0]>180 and colors[1][2]>145 and colors[1][2]-colors[3][2]>60,colors
    assert colors[3][2] < 130, colors
    bucket=page.evaluate('()=>worldDraws()')
    assert bucket,bucket
    full_draws={key:statistics.median(row[key] for row in bucket) for key in ('calls','triangles')}
    assert full_draws['triangles']<=8,full_draws
    page.mouse.move(box['x']+box['width']*.78,box['y']+box['height']*.24)
    for _ in range(32):
        if zoom()[0]<=16.05: break
        page.mouse.wheel(0,-120)
        page.wait_for_timeout(145)
    else: raise AssertionError(zoom())
    until(lambda: len(resident())>=1,'detail restored after zoom')
    until(lambda: any('lod=0' in line for line in console),'near LOD')
    until(lambda:any('overview only=False' in line for line in console),'overview exit')
    page.wait_for_timeout(1000)
    near=snapshot('snow-region-after-zoom')
    assert max(ImageStat.Stat(ImageChops.difference(whole,near)).mean)>15
    assert not errors,errors
    assert all(int(re.search(r'failures=(\d+)',line)[1])==0 for line in console if 'failures=' in line)
    return {"fallback_pan_rgb_change_while_tiles_blocked":first_delta,
            "wheel_steps_to_full":steps,"fit":max(float(m[2]) for line in console if (m:=ZOOM.search(line))),
            "full_overview_draws":full_draws,"full_resident_detail_tiles":0,"requests_during_overview":overview_requests,
            "near_restored_size":zoom()[0],"near_restored_tiles":sorted(resident()),
            "corner_rgb":colors,"events":console,"bundle_requests":requests}


def main():
    parser = argparse.ArgumentParser(description="Check early panning, full-world LOD and detail restoration.")
    parser.add_argument("url", help="Base URL of the FourBiomesWorld preview")
    parser.add_argument("output", type=Path, help="New directory for JSON and screenshots")
    parser.add_argument("--expect-version", help="Required build version in the HTML")
    args = parser.parse_args()
    args.output.mkdir(parents=True)

    with sync_playwright() as p:
        browser = p.chromium.launch(channel="chrome", headless=True, args=["--no-proxy-server", "--enable-webgl"])
        page = browser.new_page(viewport={"width": 390, "height": 844}, device_scale_factor=2)
        result = run(page, f"{args.url.rstrip('/')}/?streaming=1", args.output, args.expect_version)
        browser.close()
    (args.output / "overview-check.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print({key: value for key, value in result.items() if key not in ("events", "bundle_requests")}, flush=True)


if __name__ == "__main__":
    main()

