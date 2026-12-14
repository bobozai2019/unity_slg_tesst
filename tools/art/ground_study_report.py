"""Generate a portable G1 contact sheet and Rec.709 sampling log from two sibling capture folders."""

from pathlib import Path
import numpy as np
from PIL import Image
import sys


def measure(folder, name, boxes, output):
    for mode in ("V0", "V1", "V2", "off", "V3", "G1"):
        with Image.open(folder / f"{name}-43-{mode}-bare.png") as im:
            a = np.asarray(im)[:, :, :3].astype(float)
        luma = a @ [0.2126, 0.7152, 0.0722]
        spans = []
        for x, y, w, h in boxes:
            pixels = a[y : y + h, x : x + w]
            values = luma[y : y + h, x : x + w]
            rgb = np.median(pixels, axis=(0, 1)).astype(int)
            lo, hi = np.percentile(values, [10, 90])
            spans.append(hi - lo)
            print(
                name,
                mode,
                x,
                y,
                w,
                h,
                "#%02x%02x%02x" % tuple(rgb),
                round(np.median(values), 2),
                round(hi - lo, 2),
                sep=",",
                file=output,
            )
        print(
            name,
            mode,
            "median",
            "",
            "",
            "",
            "",
            "",
            round(np.median(spans[:4]), 2),
            sep=",",
            file=output,
        )


if __name__ == "__main__":
    sand, regions, report = map(Path, sys.argv[1:])
    if not sand.parent == regions.parent == report.parent:
        raise ValueError("Capture and report folders must be siblings.")
    report.mkdir(exist_ok=True)
    for place in ("sand", "creek", "snow", "rice", "edge", "join", "rock", "paddy"):
        for h in (28, 43, 60):
            modes = (
                ["V0", "V1", "V2", "off", "V3", "G1"]
                if h == 43 or place == "sand"
                else ["V0", "G1"]
            )
            for mode in modes:
                for view in ("bare", "game"):
                    p = (
                        sand if place == "sand" else regions
                    ) / f"{place}-{h}-{mode}-{view}.png"
                    with Image.open(p) as im:
                        if im.size != (540, 960):
                            raise ValueError(f"Wrong resolution {im.size} in {p}")
                        im.verify()
    with (report / "samples.csv").open("w", encoding="utf-8") as output:
        print("site,mode,x,y,width,height,rgb,median_luma,p90_minus_p10", file=output)
        measure(
            sand,
            "sand",
            [
                (156, 108, 64, 48),
                (105, 300, 64, 48),
                (278, 408, 64, 48),
                (208, 659, 64, 48),
                (432, 166, 19, 48),
            ],
            output,
        )
        measure(
            regions,
            "snow",
            [
                (435, 88, 64, 48),
                (383, 218, 64, 48),
                (218, 404, 64, 48),
                (199, 696, 64, 48),
                (326, 797, 10, 8),
                (242, 199, 22, 26),
            ],
            output,
        )
    html = """<!doctype html><html lang="zh"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>四境 · 地表材质实拍</title>
<style>body{background:#161b1c;color:#e9e1cf;font:15px system-ui;margin:18px auto;max-width:1100px;padding:0 10px}h1{font-size:22px}select,button{font:inherit;background:#283432;color:#f9e6c7;border:1px solid #556960;padding:6px;margin:3px 0;border-radius:5px}main{display:grid;grid-template-columns:1fr 1fr;gap:8px}img{display:block;width:100%;margin-top:8px}label{white-space:nowrap}p{color:#c2b9aa;line-height:1.6}a{color:#d8bb89}main.gray img{filter:grayscale(1)}.wide{grid-template-columns:540px 540px}</style>
<h1>四境 · 地表材质实拍</h1>
<select id="site"><option value="sand">赤岩沙路</option><option value="snow">山口雪路</option><option value="creek">溪岸</option><option value="rice">稻乡</option><option value="edge">雪沙交界</option><option value="join">四境交点</option><option value="rock">露岩</option><option value="paddy">西北田块</option></select>
<select id="lens"><option>43</option><option>28</option><option>60</option></select>
<select id="view"><option value="game">完整场景</option><option value="bare">裸地含烘焙影</option></select>
<label><input type="checkbox" id="gray">灰度</label>
<label><input type="checkbox" id="wide">原尺寸</label>
<main id="pair"><div><select id="left"></select><a><img alt="左图"></a></div><div><select id="right"></select><a><img alt="右图"></a></div></main>
<p>实拍 540 × 960 · 正北 45° · 选 H43 比较所有单项。点击原图可单独放大。<a href="samples.csv">取样数据</a></p>
<script>
const $=id=>document.getElementById(id);
const names={V0:'原版',V1:'只调色阶',V2:'只调明暗分层',off:'关闭公共笔触',V3:'分区笔触',G1:'组合'};
function refresh(){
 const site=$('site').value,h=$('lens').value,all=site==='sand'||h==='43';
 $('pair').className=($('gray').checked?'gray ':'')+($('wide').checked?'wide':'');
 for(const id of ['left','right']){
  const s=$(id),old=s.value,folder=site==='sand'?'SAND_DIR':'OTHER_DIR';
  s.replaceChildren();
  for(const key in names)if(all||['V0','G1'].includes(key))s.add(new Option(key+' · '+names[key],key));
  s.value=old&&(all||['V0','G1'].includes(old))?old:id==='left'?'V0':'G1';
  const a=s.nextElementSibling;
  a.href=a.firstElementChild.src='../'+folder+'/'+site+'-'+h+'-'+s.value+'-'+$('view').value+'.png';
 }
}
document.addEventListener('change',refresh);refresh();
</script></html>"""
    (report / "index.html").write_text(
        html.replace("SAND_DIR", sand.name).replace("OTHER_DIR", regions.name),
        encoding="utf-8",
    )
