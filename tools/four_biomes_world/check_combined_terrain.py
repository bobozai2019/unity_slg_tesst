import argparse
import bisect
import json
import re
import struct
from pathlib import Path

parser = argparse.ArgumentParser(description="Check height and Splat continuity across the four-region terrain.")
parser.add_argument("output", type=Path, help="New JSON file for the audit")
args = parser.parse_args()

GAME = Path(__file__).resolve().parents[2] / "sanguo/Assets/Game"
ROOT=GAME/"Content/Biomes"
MERGED=ROOT/"FourBiomesWorld"
NAMES=("BambooCreekValley","RedMesaOasis","AutumnRiceWaterways","SnowboundMountainPass")


def seam(x,z):
    return x in (3,4) or z in (4,5)


def grid(file):
    data=file.read_text(encoding="utf8")
    count=int(re.search(r"^    m_VertexCount: (\d+)$",data,re.M)[1])
    raw=bytes.fromhex(re.search(r"^    _typelessdata: ([\da-f]+)$",data,re.M)[1])
    stride=len(raw)//count
    assert stride>=32 and len(raw)==stride*count,(file,stride)
    return [struct.unpack_from("<fff",raw,i*stride) for i in range(count)]


def texture(file):
    data=file.read_text(encoding="utf8")
    width = int(re.search(r"^  m_Width: (\d+)",data,re.M)[1])
    height = int(re.search(r"^  m_Height: (\d+)",data,re.M)[1])
    assert re.search(r"^  m_IsReadable: 0\b",data,re.M),file
    raw=bytes.fromhex(re.search(r"^  _typelessdata: ([\da-f]+)",data,re.M)[1])
    assert len(raw)==width*height*4,(file,len(raw))
    return width,height,raw


def edges(verts):
    xs,_,zs=zip(*verts)
    sides=[]
    for axis,value in ((0,min(xs)),(0,max(xs)),(2,min(zs)),(2,max(zs))):
        sides.append(sorted((p[2-axis],p[1]) for p in verts if abs(p[axis]-value)<.00075))
    return sides


def diff(a,b):
    indices=[p[0] for p in b]
    delta=0
    assert abs(a[0][0]-b[0][0])<.001 and abs(a[-1][0]-b[-1][0])<.001
    for position,y in a:
        i=min(len(b)-1,max(1,bisect.bisect_left(indices,position)))
        x0,y0=b[i-1]
        x1,y1=b[i]
        slope=(position-x0)/(x1-x0)
        delta=max(delta,abs(y-(y0+(y1-y0)*slope)))
    return delta


def tex_edge(texture,index):
    w,h,raw=texture
    if index in (2,3):
        start=0 if index==2 else (h-1)*w*4
        return raw[start:start+w*4]
    column=0 if index==0 else (w-1)*4
    return bytes(channel for r in range(h) for channel in raw[r*w*4+column:r*w*4+column+4])


border={}
splats={}
bytes_per_tile={}
for z in range(10):
    for x in range(8):
        folder=MERGED/f"tile-{x}-{z}"
        source=ROOT/NAMES[x//4+2*(z//5)]
        localx,localz=x%4,z%5
        if seam(x,z): mesh=folder/"Terrain.asset"
        elif (localx,localz)==(1,2): mesh=source/"Foothills.asset"
        else: mesh=source/"World"/f"tile-{localx}-{localz}"/"Terrain.asset"
        verts=[(u+528*(x//4),y,v+960*(z//5)) for u,y,v in grid(mesh)]
        xs,ys,zs=zip(*verts)
        expected=(-198+132*x,-198+132*(x+1),-480+192*z,-480+192*(z+1))
        actual=(min(xs),max(xs),min(zs),max(zs))
        assert max(abs(a-b) for a,b in zip(expected,actual))<.002,(x,z,actual)
        border[x,z]=edges(verts)
        pair=[texture(folder/name) for name in ("Weights.asset","Dressing.asset")]
        splats[x,z]=[[tex_edge(tex,i) for i in range(4)] for tex in pair]
        bytes_per_tile[f"tile-{x}-{z}"]=sum(len(pixel_bytes) for _,_,pixel_bytes in pair)

geometry={}
transition_masks={}
for (x,z),a in border.items():
    for dx,dz,side,other in ((1,0,1,0),(0,1,3,2)):
        neighbor=(x+dx,z+dz)
        if neighbor not in border: continue
        key=f"{x},{z}:{neighbor[0]},{neighbor[1]}"
        b=border[neighbor]
        geometry[key]=max(diff(a[side],b[other]),diff(b[other],a[side]))
        if (dx and x==3) or (dz and z==4):
            rows=[(a[side],b[other]) for a,b in zip(splats[x,z],splats[neighbor])]
            transition_masks[key]=max(abs(first-second) for a,b in rows for first,second in zip(a,b,strict=True))
assert len(geometry)==142,(len(geometry))
assert len(transition_masks)==18,len(transition_masks)
assert max(geometry.values())<.002,sorted(geometry.items(),key=lambda pair:-pair[1])[:15]
assert max(transition_masks.values())==0,transition_masks

scene=(GAME/"Scenes/FourBiomesWorld.unity").read_text(encoding="utf8")
assert len(re.findall(r"^    prefabPath:",scene,re.M))==80
shader=(ROOT/"AutumnFoothills"/"AutumnGround.shader").read_text(encoding="utf8")
sample_count=shader.count("SAMPLE_TEXTURE2D(")
assert sample_count==4
result={"world_size":[1056,1920],"area":2027520,"tiles":80,"transition_tiles":sum(seam(x,z) for x,z in border),
        "all_edges":len(geometry),"max_height_delta":max(geometry.values()),"regional_edges":len(transition_masks),
        "max_splat_channel_delta":max(transition_masks.values()),"splat_bytes":sum(bytes_per_tile.values()),
        "runtime_texture_reads":sample_count,"tile_bytes":bytes_per_tile,"edge_deltas":geometry,"splat_deltas":transition_masks}
args.output.parent.mkdir(parents=True, exist_ok=True)
with args.output.open("x", encoding="utf-8") as stream:
    json.dump(result, stream, indent=2)
print({k:v for k,v in result.items() if k not in ("tile_bytes","edge_deltas","splat_deltas")},flush=True)

