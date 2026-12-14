"""Validate, measure and index FourBiomesWorld landscape review pairs."""

import csv
import hashlib
from pathlib import Path
import sys

import numpy as np
from PIL import Image

SITES = {
    "sand": "赤岩沙路", "snow": "山口雪路", "creek": "溪谷与木桥", "rice": "稻乡与石桥",
    "edge": "雪沙路口", "join": "四境交点", "rock": "露岩", "paddy": "西北田块",
    "wall": "青篁北墙", "gate": "赤砂城门", "slope": "赤砂坡路", "oasis": "绿洲",
    "timber": "稻乡木桥", "dock": "码头",
}
LENSES = [28,43,60,130,28,48,50,60,50,48]

def read(path):
    with Image.open(path) as image:
        if image.size != (540,960):
            raise ValueError(path)
        return np.array(image.convert("RGB"),dtype=np.int16)

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def density_map(output):
    with (output/"density.csv").open(encoding="utf-8-sig") as f:
        rows = {r["tile"]:r for r in csv.DictReader(f)}
    if len(rows)!=80 or any(int(row["blockedRoots"]) for row in rows.values()):
        raise ValueError("Missing tiles or plants in excluded areas")
    chart = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 920 756">',
             '<rect width="920" height="756" fill="#152322"/>',
             '<g font-family="sans-serif" text-anchor="middle" fill="#eeead5">',
             '<text x="460" y="39" font-size="24">四境植被密度 · 北 ↑</text>']
    for i,(field,title,color) in enumerate([("trees","木本点位","#76cab2"),("groundQuads","地被面片","#e5b75f")]):
        values = {k:int(v[field]) for k,v in rows.items()}
        origin = 46 + 450*i
        chart.append(f'<text x="{origin+196}" y="82" font-size="19">{title} · 共 {sum(values.values()):,}</text>')
        for x in range(8):
            chart.append(f'<text x="{origin+49*x+24}" y="110">{x}</text>')
            for z in range(10):
                left,top = origin + 49*x, 120 + (9-z)*57
                n = values[f"tile-{x}-{z}"]
                if x==0:
                    chart.append(f'<text x="{origin-16}" y="{top+33}">{z}</text>')
                chart.append(f'<rect x="{left}" y="{top}" width="47" height="55" fill="{color}" fill-opacity="{n/max(values.values()):.3f}"/>')
                ink = "#091917" if n/max(values.values())>.48 else "#fffbe7"
                chart.append(f'<text x="{left+24}" y="{top+33}" font-size="15" fill="{ink}">{n}</text>')
    chart.append('<text x="460" y="731">横轴 X，纵轴 Z，对应 tile-X-Z。数字为每块实数，亮度按各表最大值归一。</text></g></svg>')
    (output/"density.svg").write_text("".join(chart),encoding="utf-8")

def report(original, release, output):
    if original.parent!=output.parent or release.parent!=output.parent:
        raise ValueError("Create report and capture folders under the same parent.")
    output.mkdir(exist_ok=True)
    density_map(output)
    with (output/"pairs.csv").open("w",encoding="utf-8",newline="") as f:
        writer=csv.writer(f)
        writer.writerow(("file","sourceHash","releaseHash","meanAbsRGB","changedPixels"))
        for name in SITES:
            for i,h in enumerate(LENSES if name in list(SITES)[:4] else LENSES[:3]):
                for kind in (["game","bare"] if i<3 else ["game"]):
                    image=f"{name}-{i}-{h}-{kind}.png"
                    a,b=original/image,release/image
                    delta=np.abs(read(a)-read(b))
                    writer.writerow((image,digest(a),digest(b),round(delta.mean(),4),np.any(delta,axis=2).sum()))
    with (output/"shadow.csv").open("w",encoding="utf-8",newline="") as f:
        writer=csv.writer(f)
        writer.writerow(("version","x","y","withTree","withoutTree","withoutContact"))
        for folder in [original,release]:
            shots=[read(folder/(key+".png")) for key in ("wall-0-28-bare","no-tree","no-contact")]
            for x,y in [(168,430),(168,435),(168,440),(270,477)]:
                writer.writerow([folder.name,x,y]+["#%02x%02x%02x"%tuple(s[y,x]) for s in shots])
    options="".join(f'<option value="{k}">{v}</option>' for k,v in SITES.items())
    html="""<!doctype html><html lang="zh"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>四境地表 · 正式版对照</title>
<style>body{background:#172021;color:#efdfc9;font:16px system-ui;margin:auto;max-width:1100px;padding:16px}
h1{font-size:22px}select{font:inherit;padding:6px;background:#283b3b;color:inherit;border:1px solid #7d8e81;border-radius:5px;margin:4px 0}main{display:grid;grid-template-columns:1fr 1fr;gap:8px}a{color:#f6c990}img{width:100%;display:block;margin-top:6px}p{line-height:1.6}</style>
<h1>四境地表 · 正式版对照</h1>
<select id="site">__OPTIONS__</select>
<select id="lens"></select>
<select id="layer"><option value="game">完整场景</option><option value="bare">裸地</option><option value="no-tree">关闭树影</option><option value="no-contact">再关闭接触影</option></select>
<main><a>整改前<img alt="整改前"></a><a>正式版<img alt="正式版"></a></main>
<p>点图可查看原尺寸。四境主镜头可依次复查概览回访和双向缩放。青篁北墙 H28 可切换投影层。<a href="pairs.csv">实拍差异</a> · <a href="shadow.csv">投影取样</a> · <a href="density.svg">植被密度</a></p>
<script>
const s=document.querySelector('#site'),l=document.querySelector('#lens'),t=document.querySelector('#layer');
function fill(){
 const i=l.selectedIndex;
 l.replaceChildren();
 const levels=s.selectedIndex<4?[28,43,60,130,28,48,50,60,50,48]:[28,43,60];
 levels.forEach((h,j)=>l.add(new Option((j+1)+' · H'+h,j+'-'+h)));
 l.selectedIndex=i<0?1:i<levels.length?i:0;
 refresh();
}
function refresh(){
 t.options[1].disabled=l.selectedIndex>=3;
 t.options[2].disabled=t.options[3].disabled=s.value!=='wall'||l.selectedIndex!==0;
 if(t.selectedOptions[0].disabled)t.selectedIndex=0;
 const path=(t.selectedIndex<2?s.value+'-'+l.value+'-':'')+t.value+'.png';
 document.querySelectorAll('main a').forEach((a,i)=>a.href=a.firstElementChild.src='../'+(i?'__RELEASE__':'__ORIGINAL__')+'/'+path);
}
s.onchange=fill;l.onchange=t.onchange=refresh;fill();
</script></html>"""
    (output/"index.html").write_text(html.replace("__OPTIONS__",options).replace("__RELEASE__",release.name).replace("__ORIGINAL__",original.name),encoding="utf-8")
if __name__=="__main__":
    report(*map(Path,sys.argv[1:]))

